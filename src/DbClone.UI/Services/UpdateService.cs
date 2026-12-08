using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;

using AutoUpdaterDotNET;

using DbClone.UI.Threading;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace DbClone.UI.Services;

/// <summary>Result of an update check.</summary>
public sealed record UpdateCheckResult(
    bool IsUpdateAvailable,
    Version? Version,
    string? DownloadUrl,
    string? ChangelogUrl)
{
    /// <summary>Why the check could not complete, or null when it did.</summary>
    public string? ErrorMessage { get; init; }
}

/// <summary>Event args raised when an update check completes.</summary>
public sealed class UpdateCheckCompletedEventArgs : EventArgs
{
    public UpdateCheckCompletedEventArgs(UpdateCheckResult result, bool reportErrors, bool isError = false)
    {
        Result = result;
        ReportErrors = reportErrors;
        IsError = isError;
    }

    public UpdateCheckResult Result { get; }

    /// <summary>True when the check was triggered by an explicit user action.</summary>
    public bool ReportErrors { get; }

    /// <summary>True when the check failed (network error, parse failure, etc.).</summary>
    public bool IsError { get; }
}

/// <summary>
/// Provides application auto-update via GitHub Releases using AutoUpdater.NET.
/// </summary>
public interface IUpdateService
{
    /// <summary>Latest completed check result, or null if no check has run yet.</summary>
    UpdateCheckResult? LastCheck { get; }

    /// <summary>Raised on the UI thread whenever a check completes (available or not).</summary>
    event EventHandler<UpdateCheckCompletedEventArgs>? UpdateCheckCompleted;

    /// <summary>
    /// Checks for updates without showing the built-in modal dialog. Results are
    /// surfaced through <see cref="UpdateCheckCompleted"/>. If
    /// <paramref name="reportErrors"/> is true (manual check), failures are reported.
    /// </summary>
    void CheckForUpdates(bool reportErrors = false);

    /// <summary>Downloads and installs the available update.</summary>
    void InstallUpdate();

    /// <summary>Raised to report download/install progress and errors.</summary>
    event EventHandler<InstallProgressEventArgs>? InstallProgressChanged;
}

public sealed class UpdateService : IUpdateService
{
    private const string DefaultUrl =
        "https://api.github.com/repos/AlexNek/DbClone/releases/latest";

    /// <summary>
    /// Silent switches for the WiX Burn bundle installer (replaces the legacy
    /// Inno Setup /VERYSILENT /SUPPRESSMSGBOXES /NORESTART flags).
    /// </summary>
    private const string InstallerArguments = "/passive /norestart /relaunch";

    private readonly ILogger<UpdateService> _logger;

    private readonly string _updateUrl;

    private PendingInstall? _pendingInstall;

    /// <summary>
    /// The update info object produced by the last parse together with the digest that same feed
    /// stated for its installer. Paired by reference rather than kept in a shared digest field, so
    /// a check started between a parse and its completion can neither clear nor replace the pair
    /// belonging to the update that check is completing.
    /// </summary>
    private ParsedFeed? _parsedFeed;

    private bool _reportErrors;
    private int _installInProgress;

    /// <summary>
    /// The update selected by the last completed check together with the SHA-256 its
    /// feed stated for the installer, or null when the release publishes only a
    /// `.sha256` file beside it. Held as one value so a later check cannot pair one
    /// update's URL with another feed's digest.
    /// </summary>
    private sealed record PendingInstall(UpdateInfoEventArgs Args, string? ExpectedSha256);

    /// <summary>
    /// What one parse produced: the update info handed back to AutoUpdater.NET and the digest the
    /// same feed stated for its installer, or null when the feed states none (an XML feed, or a
    /// release whose asset carries no digest), leaving the sibling <c>.sha256</c> file as the only
    /// source of verification.
    /// </summary>
    private sealed record ParsedFeed(UpdateInfoEventArgs Info, string? Sha256);

    public UpdateService(ILogger<UpdateService> logger, IConfiguration configuration)
    {
        _logger = logger;
        _updateUrl = configuration["Update:Url"] ?? DefaultUrl;

        // Subscribe once for the service lifetime. AutoUpdater.Start() runs the
        // check on a background thread, so unsubscribing right after Start()
        // would drop the handler before the feed is parsed (falling back to the
        // default XML parser which cannot handle GitHub's JSON release feeds).
        AutoUpdater.ParseUpdateInfoEvent += OnParseUpdateInfo;

        // Handle the result ourselves instead of letting AutoUpdater.NET show its
        // built-in modal dialog — we surface a non-blocking banner instead.
        AutoUpdater.CheckForUpdateEvent += OnCheckForUpdate;
    }

    public UpdateCheckResult? LastCheck { get; private set; }

    public event EventHandler<UpdateCheckCompletedEventArgs>? UpdateCheckCompleted;

    public event EventHandler<InstallProgressEventArgs>? InstallProgressChanged;

    public void CheckForUpdates(bool reportErrors = false)
    {
        _logger.LogInformation(
            "Checking for updates (reportErrors={ReportErrors}, url={Url})",
            reportErrors,
            _updateUrl);

        _reportErrors = reportErrors;

        AutoUpdater.InstalledVersion = GetInstalledVersion();
        AutoUpdater.HttpUserAgent = "DbClone-AutoUpdater";
        AutoUpdater.ReportErrors = reportErrors;
        AutoUpdater.ShowSkipButton = false;
        AutoUpdater.ShowRemindLaterButton = false;
        AutoUpdater.RunUpdateAsAdmin = false;

        try
        {
            AutoUpdater.Start(_updateUrl);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Update check failed");
        }
    }

    public void InstallUpdate()
    {
        var pending = _pendingInstall;
        if (pending is null)
        {
            _logger.LogWarning("InstallUpdate called but no update is available");
            return;
        }

        // Capture the update and its digest now so the background task uses the pair
        // selected by this check, not a later OnCheckForUpdate reassignment.
        _ = InstallUpdate(() => InstallUpdateAsync(pending));
    }

    internal Task InstallUpdate(Func<Task> operation)
    {
        if (Interlocked.CompareExchange(ref _installInProgress, 1, 0) != 0)
        {
            _logger.LogInformation("InstallUpdate ignored because an update attempt is already running");
            return Task.CompletedTask;
        }

        try
        {
            InstallProgressChanged?.Invoke(
                this,
                new InstallProgressEventArgs(InstallProgressState.Downloading));

            // Run on a thread-pool thread so the UI thread stays responsive.
            return Task.Run(async () =>
            {
                try
                {
                    await operation().ConfigureAwait(false);
                }
                finally
                {
                    Interlocked.Exchange(ref _installInProgress, 0);
                }
            });
        }
        catch
        {
            Interlocked.Exchange(ref _installInProgress, 0);
            throw;
        }
    }

    private async Task InstallUpdateAsync(PendingInstall pending)
    {
        UpdateInstallerTarget? target = null;
        var phase = EUpdatePhase.SavingInstaller;
        try
        {
            target = UpdateInstallerTarget.Create(Path.GetTempPath(), pending.Args.CurrentVersion);
            // Download ourselves instead of AutoUpdater.DownloadUpdate, which
            // launches .exe installers without arguments (interactive setup).
            var installerPath = await DownloadInstallerAsync(
                pending.Args.DownloadURL,
                target,
                pending.ExpectedSha256).ConfigureAwait(false);

            phase = EUpdatePhase.LaunchingInstaller;
            await LaunchInstallerAsync(
                installerPath,
                startInfo => Process.Start(startInfo),
                () => UiDispatcher.InvokeAsync(() => System.Windows.Application.Current.Shutdown())).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Update install failed");

            var userMessage = UpdateFailureDescription.Describe(ex, target?.Folder, phase);

            InstallProgressChanged?.Invoke(
                this,
                new InstallProgressEventArgs(InstallProgressState.Failed, userMessage));
        }
    }

    internal async Task LaunchInstallerAsync(
        string installerPath, Action<ProcessStartInfo> launch, Func<Task> shutdown)
    {
        try
        {
            InstallProgressChanged?.Invoke(
                this,
                new InstallProgressEventArgs(InstallProgressState.Launching));

            _logger.LogInformation(
                "Launching installer {InstallerPath} with arguments '{Arguments}'",
                installerPath,
                InstallerArguments);

            launch(new ProcessStartInfo
            {
                FileName = installerPath,
                Arguments = InstallerArguments,
                UseShellExecute = true
            });
        }
        catch
        {
            TryDeleteInstaller(installerPath);
            throw;
        }

        // The installer has started — close the app so files can be replaced.
        await shutdown().ConfigureAwait(false);
    }

    private async Task<string> DownloadInstallerAsync(
        string url, UpdateInstallerTarget target, string? expectedSha256)
    {
        using var http = new HttpClient();
        http.DefaultRequestHeaders.UserAgent.ParseAdd("DbClone-AutoUpdater");
        return await DownloadInstallerAsync(url, target, http, expectedSha256).ConfigureAwait(false);
    }

    internal async Task<string> DownloadInstallerAsync(
        string url, UpdateInstallerTarget target, HttpClient http, string? expectedSha256)
    {
        try
        {
            Directory.CreateDirectory(target.Folder);
            SweepUpdateFolder(target.Folder, DateTime.UtcNow.AddDays(-7));
            await DownloadToFileAsync(http, url, target.FilePath).ConfigureAwait(false);

            // Prefer the digest the feed stated for this asset: GitHub records one for
            // every upload, while a release carries a `.sha256` file only from the
            // version whose workflow started writing it.
            var expected = expectedSha256
                           ?? await DownloadExpectedChecksumAsync(http, url).ConfigureAwait(false);
            await VerifyInstallerAsync(target.FilePath, expected).ConfigureAwait(false);
            return target.FilePath;
        }
        catch
        {
            TryDeleteInstaller(target.FilePath);
            throw;
        }
    }

    /// <summary>
    /// How long one download read may deliver nothing before the attempt is abandoned. It bounds a
    /// stalled connection without limiting the total time a slow but progressing download needs, and
    /// it ends the attempt instead of letting it hold the single-flight guard.
    /// </summary>
    private static readonly TimeSpan DownloadStallTimeout = TimeSpan.FromSeconds(60);

    private async Task DownloadToFileAsync(HttpClient http, string url, string target)
    {
        using var stall = new CancellationTokenSource();
        var token = stall.Token;
        stall.CancelAfter(DownloadStallTimeout);

        try
        {
            using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            var totalBytes = response.Content.Headers.ContentLength;
            await using var contentStream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            await using var file = File.Create(target);

            var buffer = new byte[81920];
            long bytesRead = 0;
            int lastReportedPercent = -1;
            int read;

            while ((read = await contentStream.ReadAsync(buffer.AsMemory(), token).ConfigureAwait(false)) > 0)
            {
                // Every delivered byte restarts the window: the bound is on a connection that
                // stopped delivering, not on how long the installer itself takes.
                stall.CancelAfter(DownloadStallTimeout);
                await file.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
                bytesRead += read;

                if (totalBytes > 0)
                {
                    var percent = (int)(bytesRead * 100 / totalBytes.Value);
                    if (percent != lastReportedPercent)
                    {
                        lastReportedPercent = percent;
                        InstallProgressChanged?.Invoke(
                            this,
                            new InstallProgressEventArgs(InstallProgressState.DownloadProgress, progressPercent: percent));
                    }
                }
            }

            await file.FlushAsync(token).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex) when (stall.IsCancellationRequested)
        {
            // Cancellation must stop the read itself and let the existing cleanup, failure report
            // and guard release run, so it surfaces as a download failure rather than as a hang.
            throw new HttpRequestException(
                "The installer download stopped making progress and was abandoned.",
                ex);
        }
    }

    private static async Task VerifyInstallerAsync(string target, string expected)
    {
        await using var downloaded = File.OpenRead(target);
        var actual = Convert.ToHexStringLower(await SHA256.HashDataAsync(downloaded).ConfigureAwait(false));
        if (!CryptographicOperations.FixedTimeEquals(
                Convert.FromHexString(expected),
                Convert.FromHexString(actual)))
        {
            throw new CryptographicException("The downloaded installer checksum does not match the release metadata.");
        }
    }

    internal static int SweepUpdateFolder(string folder, DateTime olderThanUtc)
    {
        var removed = 0;
        try
        {
            if (!Directory.Exists(folder))
                return 0;

            foreach (var path in Directory.EnumerateFiles(folder, "*", SearchOption.TopDirectoryOnly))
            {
                try
                {
                    if (File.GetLastWriteTimeUtc(path) < olderThanUtc && TryDeleteInstaller(path))
                        removed++;
                }
                catch (Exception)
                {
                    // A stale file must not prevent a new attempt.
                }
            }
        }
        catch (Exception)
        {
            // An absent, inaccessible or concurrently removed folder is best effort.
        }

        return removed;
    }

    private static bool TryDeleteInstaller(string path)
    {
        try
        {
            File.Delete(path);
            return true;
        }
        catch (Exception)
        {
            // Cleanup must never hide the original download or verification failure.
            return false;
        }
    }

    private static async Task<string> DownloadExpectedChecksumAsync(HttpClient http, string url)
    {
        string text;
        try
        {
            text = await http.GetStringAsync(url + ".sha256").ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            throw new CryptographicException(
                "The release publishes no installer checksum, so the download cannot be verified.",
                ex);
        }

        var expected = text
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault(token => token.Length == 64 && token.All(Uri.IsHexDigit));
        if (expected is null)
            throw new CryptographicException("The release did not provide a valid installer SHA-256 checksum.");

        return expected;
    }

    private void OnCheckForUpdate(UpdateInfoEventArgs args)
    {
        if (args.Error is not null)
        {
            _logger.LogWarning(args.Error, "Update check failed");
            LastCheck = new UpdateCheckResult(false, null, null, null)
                            {
                                ErrorMessage = args.Error.Message
                            };
            UpdateCheckCompleted?.Invoke(
                this,
                new UpdateCheckCompletedEventArgs(LastCheck, _reportErrors, isError: true));
            return;
        }

        if (args.IsUpdateAvailable)
        {
            _pendingInstall = new PendingInstall(args, DigestStatedByFeed(args));
            var version = Version.TryParse(args.CurrentVersion, out var v) ? v : null;
            LastCheck = new UpdateCheckResult(true, version, args.DownloadURL, args.ChangelogURL);
        }
        else
        {
            _pendingInstall = null;
            LastCheck = new UpdateCheckResult(false, null, null, null);
        }

        _logger.LogInformation(
            "Update check completed. Update available: {Available}",
            LastCheck.IsUpdateAvailable);

        UpdateCheckCompleted?.Invoke(
            this,
            new UpdateCheckCompletedEventArgs(LastCheck, _reportErrors));
    }

    /// <summary>
    /// The installer digest the feed that produced <paramref name="args"/> stated for it, or null
    /// when that feed stated none or the captured pair belongs to a different update.
    /// </summary>
    private string? DigestStatedByFeed(UpdateInfoEventArgs args) =>
        _parsedFeed is { } parsed && ReferenceEquals(parsed.Info, args) ? parsed.Sha256 : null;

    /// <summary>
    /// Gets the installed version from GitVersion information.
    /// Falls back to assembly version if GitVersion data is unavailable.
    /// </summary>
    private static Version GetInstalledVersion()
    {
        var assembly = Assembly.GetExecutingAssembly();
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        var gvType = assembly.GetType("GitVersionInformation");
        var majorMinorPatch = gvType?.GetField("MajorMinorPatch")?.GetValue(null) as string;

        return InstalledVersionFrom(informational, majorMinorPatch)
               ?? assembly.GetName().Version ?? new Version(1, 0, 0);
    }

    internal static Version? InstalledVersionFrom(string? informational, string? gitVersionMajorMinorPatch)
    {
        var versionText = informational?.Split('+', 2)[0];
        if (Version.TryParse(versionText, out var version))
            return version;

        return Version.TryParse(gitVersionMajorMinorPatch, out version) ? version : null;
    }

    private void OnParseUpdateInfo(ParseUpdateInfoEventArgs args)
    {
        try
        {
            var data = args.RemoteData;
            if (string.IsNullOrWhiteSpace(data))
            {
                _logger.LogWarning("Update feed is empty");
                return;
            }

            if (data.TrimStart().StartsWith("<", StringComparison.Ordinal))
                ParseXmlUpdateInfo(args, data);
            else
                ParseJsonUpdateInfo(args, data);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to parse update feed");
        }
    }

    /// <summary>
    /// Parses an AutoUpdater.NET-style XML feed (version/url/changelog).
    /// </summary>
    private void ParseXmlUpdateInfo(ParseUpdateInfoEventArgs args, string data)
    {
        var doc = new XmlDocument();
        doc.LoadXml(data);

        var versionText = doc.SelectSingleNode("//version")?.InnerText ?? "";
        var downloadUrl = doc.SelectSingleNode("//url")?.InnerText ?? "";
        var changelogUrl = doc.SelectSingleNode("//changelog")?.InnerText;

        var version = ParseVersion(versionText);
        if (version is null)
        {
            _logger.LogWarning("Could not parse version from XML feed '{Version}'", versionText);
            return;
        }

        if (string.IsNullOrEmpty(downloadUrl))
        {
            _logger.LogWarning("No download URL in XML update feed");
            return;
        }

        var info = new UpdateInfoEventArgs
                       {
                           CurrentVersion = version.ToString(),
                           DownloadURL = downloadUrl,
                           ChangelogURL = changelogUrl
                       };

        // An XML feed states no checksum; the sibling `.sha256` file is used instead.
        _parsedFeed = new ParsedFeed(info, null);
        args.UpdateInfo = info;

        _logger.LogInformation(
            "Update info parsed (XML): version={Version}, url={Url}",
            version,
            downloadUrl);
    }

    /// <summary>
    /// Parses a GitHub Releases API JSON feed (tag_name/assets/html_url).
    /// </summary>
    private void ParseJsonUpdateInfo(ParseUpdateInfoEventArgs args, string data)
    {
        using var doc = JsonDocument.Parse(data);
        var root = doc.RootElement;

        var tagName = root.GetProperty("tag_name").GetString() ?? "";
        var version = ParseVersion(tagName);
        if (version is null)
        {
            _logger.LogWarning("Could not parse version from tag '{Tag}'", tagName);
            return;
        }

        // Find the installer asset (.exe) from the release. Releases may carry
        // one installer per platform (same source, different RID); prefer the
        // asset matching this process architecture. The default win-x64 build
        // keeps the unsuffixed name, so a plain .exe is the fallback.
        var downloadUrl = "";
        string? expectedSha256 = null;
        var changelogUrl = root.GetProperty("html_url").GetString() ?? "";
        var platformSuffix = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture switch
        {
            System.Runtime.InteropServices.Architecture.Arm64 => "-win-arm64",
            System.Runtime.InteropServices.Architecture.X86 => "-win-x86",
            _ => "-win-x64"
        };

        if (root.TryGetProperty("assets", out var assets))
        {
            string? matchingUrl = null;
            string? firstExeUrl = null;
            string? matchingDigest = null;
            string? firstExeDigest = null;

            foreach (var asset in assets.EnumerateArray())
            {
                var name = asset.GetProperty("name").GetString() ?? "";
                if (!name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    continue;

                var url = asset.GetProperty("browser_download_url").GetString() ?? "";
                var digest = ReadSha256Digest(asset);
                if (name.Contains(platformSuffix, StringComparison.OrdinalIgnoreCase))
                {
                    matchingUrl = url;
                    matchingDigest = digest;
                }

                if (firstExeUrl is null)
                {
                    firstExeUrl = url;
                    firstExeDigest = digest;
                }
            }

            downloadUrl = matchingUrl ?? firstExeUrl ?? "";
            expectedSha256 = matchingUrl is not null ? matchingDigest : firstExeDigest;
        }

        if (string.IsNullOrEmpty(downloadUrl))
        {
            _logger.LogWarning("No installer asset found in release {Tag}", tagName);
            return;
        }

        var info = new UpdateInfoEventArgs
                       {
                           CurrentVersion = version.ToString(),
                           DownloadURL = downloadUrl,
                           ChangelogURL = changelogUrl
                       };

        // The digest is captured with the update it belongs to, before the completion callback
        // runs, so no later check can clear or replace it.
        _parsedFeed = new ParsedFeed(info, expectedSha256);
        args.UpdateInfo = info;

        _logger.LogInformation(
            "Update info parsed (JSON): version={Version}, url={Url}",
            version,
            downloadUrl);
    }

    /// <summary>
    /// Reads the "sha256:…" digest GitHub records for a release asset.
    /// </summary>
    private static string? ReadSha256Digest(JsonElement asset)
    {
        if (!asset.TryGetProperty("digest", out var digestElement))
            return null;

        var digest = digestElement.GetString();
        if (digest is null || !digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
            return null;

        var hex = digest["sha256:".Length..];
        return hex.Length == 64 && hex.All(Uri.IsHexDigit) ? hex.ToLowerInvariant() : null;
    }

    /// <summary>
    /// Parses a version from a git tag like "v1.2.3" or "1.2.3".
    /// </summary>
    private static Version? ParseVersion(string tag)
    {
        var cleaned = tag.TrimStart('v', 'V');
        return Version.TryParse(cleaned, out var version) ? version : null;
    }
}
