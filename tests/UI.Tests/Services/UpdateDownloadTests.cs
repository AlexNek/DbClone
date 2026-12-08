using System.ComponentModel;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

using NSubstitute;

using UI.Tests.Fakes;

namespace UI.Tests.Services;

public sealed class UpdateDownloadTests : IDisposable
{
    private const string Url = "https://test.example.com/fictional-installer.exe";
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "dbclone-update-download-test-" + Guid.NewGuid().ToString("N"));
    private static readonly byte[] Payload = "fictional installer bytes"u8.ToArray();
    private static string Digest => Convert.ToHexStringLower(SHA256.HashData(Payload));
    private UpdateInstallerTarget Target => UpdateInstallerTarget.Create(_temp, "1.5.0");

    [Fact]
    public async Task FeedDigestTakesPrecedenceAndVerifiedFileRemainsClosedAndAvailable()
    {
        var target = Target;
        using var handler = new StubUpdateHttpHandler(request =>
        {
            Assert.Equal(Url, request.RequestUri!.AbsoluteUri);
            return PayloadResponse();
        });
        using var http = new HttpClient(handler);

        var path = await CreateService().DownloadInstallerAsync(Url, target, http, Digest);

        Assert.Equal(target.FilePath, path);
        Assert.Equal(new[] { Url }, handler.RequestedUrls);
        Assert.Equal(Payload, File.ReadAllBytes(path));
        using var exclusive = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Equal(Payload.Length, exclusive.Length);
    }

    [Fact]
    public async Task SecondDownloadSucceedsWhilePreviousAttemptFileIsLocked()
    {
        var first = Target;
        Directory.CreateDirectory(first.Folder);
        using var locked = File.Open(first.FilePath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        locked.WriteByte(42);
        Assert.Throws<IOException>(() => File.Open(first.FilePath, FileMode.Open, FileAccess.Write, FileShare.None));
        var second = Target;
        using var handler = new StubUpdateHttpHandler(_ => PayloadResponse());
        using var http = new HttpClient(handler);

        var path = await CreateService().DownloadInstallerAsync(Url, second, http, Digest);

        Assert.Equal(first.Folder, second.Folder);
        Assert.NotEqual(first.FilePath, path);
        Assert.Equal(second.FilePath, path);
        Assert.Equal(Payload, File.ReadAllBytes(path));
        Assert.Equal(1, locked.Length);
        Assert.Equal(new[] { Url }, handler.RequestedUrls);
    }

    [Fact]
    public async Task MissingFeedDigestUsesSiblingChecksumAndSweepsOnlyStaleDownloads()
    {
        var target = Target;
        Directory.CreateDirectory(target.Folder);
        var stale = Path.Combine(target.Folder, "stale.exe");
        File.WriteAllText(stale, "fictional stale installer");
        File.SetLastWriteTimeUtc(stale, DateTime.UtcNow.AddDays(-8));
        using var handler = new StubUpdateHttpHandler(request => request.RequestUri!.AbsoluteUri == Url
            ? PayloadResponse()
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Digest + "  fictional-installer.exe") });
        using var http = new HttpClient(handler);

        var path = await CreateService().DownloadInstallerAsync(Url, target, http, null);

        Assert.Equal(new[] { Url, Url + ".sha256" }, handler.RequestedUrls);
        Assert.Equal(Payload, File.ReadAllBytes(path));
        Assert.False(File.Exists(stale));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ChecksumMismatchClosesAllStreamsBeforeDeletingFile(bool feedDigest)
    {
        var target = Target;
        using var source = new MemoryStream(Payload);
        var wrongDigest = new string('0', 64);
        using var handler = new StubUpdateHttpHandler(request => request.RequestUri!.AbsoluteUri == Url
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(source) }
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(wrongDigest) });
        using var http = new HttpClient(handler);

        var error = await Assert.ThrowsAsync<CryptographicException>(() =>
            CreateService().DownloadInstallerAsync(Url, target, http, feedDigest ? wrongDigest : null));

        Assert.Equal("The downloaded installer checksum does not match the release metadata.", error.Message);
        Assert.False(source.CanRead);
        Assert.False(File.Exists(target.FilePath));
    }

    [Fact]
    public async Task UnavailableChecksumFailsClosedAndRemovesDownload()
    {
        var target = Target;
        using var handler = new StubUpdateHttpHandler(request => request.RequestUri!.AbsoluteUri == Url
            ? PayloadResponse()
            : new HttpResponseMessage(HttpStatusCode.NotFound));
        using var http = new HttpClient(handler);

        var error = await Assert.ThrowsAsync<CryptographicException>(() =>
            CreateService().DownloadInstallerAsync(Url, target, http, null));

        Assert.Equal("The release publishes no installer checksum, so the download cannot be verified.", error.Message);
        Assert.False(File.Exists(target.FilePath));
    }

    [Fact]
    public async Task MalformedChecksumFailsClosedAndRemovesDownload()
    {
        var target = Target;
        using var handler = new StubUpdateHttpHandler(request => request.RequestUri!.AbsoluteUri == Url
            ? PayloadResponse()
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("not a checksum") });
        using var http = new HttpClient(handler);

        var error = await Assert.ThrowsAsync<CryptographicException>(() =>
            CreateService().DownloadInstallerAsync(Url, target, http, null));

        Assert.Equal("The release did not provide a valid installer SHA-256 checksum.", error.Message);
        Assert.False(File.Exists(target.FilePath));
    }

    [Fact]
    public async Task ProgressExceptionClosesStreamsAndRemovesPartialDownloadWithoutMaskingFailure()
    {
        var target = Target;
        var service = CreateService();
        var failure = new InvalidOperationException("fictional progress failure");
        service.InstallProgressChanged += (_, _) => throw failure;
        using var source = new MemoryStream(Payload);
        using var handler = new StubUpdateHttpHandler(_ =>
        {
            var content = new StreamContent(source);
            content.Headers.ContentLength = Payload.Length;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        });
        using var http = new HttpClient(handler);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.DownloadInstallerAsync(Url, target, http, Digest));

        Assert.Same(failure, error);
        Assert.False(source.CanRead);
        Assert.False(File.Exists(target.FilePath));
    }

    [Fact]
    public async Task LockedCleanupDoesNotMaskTheOriginalChecksumDownloadFailure()
    {
        var target = Target;
        var failure = new HttpRequestException("fictional checksum download failure");
        FileStream? locked = null;
        using var handler = new StubUpdateHttpHandler(request =>
        {
            if (request.RequestUri!.AbsoluteUri == Url)
                return PayloadResponse();
            locked = File.Open(target.FilePath, FileMode.Open, FileAccess.Read, FileShare.None);
            throw failure;
        });
        using var http = new HttpClient(handler);

        try
        {
            var error = await Assert.ThrowsAsync<CryptographicException>(() =>
                CreateService().DownloadInstallerAsync(Url, target, http, null));
            Assert.Same(failure, error.InnerException);
            Assert.True(File.Exists(target.FilePath));
        }
        finally
        {
            locked?.Dispose();
        }
    }

    [Theory]
    [InlineData(5)]
    [InlineData(1223)]
    public async Task FailedLaunchRemovesVerifiedDownloadAndPreservesOriginalError(int errorCode)
    {
        var target = Target;
        var service = CreateService();
        using var handler = new StubUpdateHttpHandler(_ => PayloadResponse());
        using var http = new HttpClient(handler);
        var path = await service.DownloadInstallerAsync(Url, target, http, Digest);
        var failure = new Win32Exception(errorCode, "fictional launch failure");
        var shutdownCalled = false;

        var error = await Assert.ThrowsAsync<Win32Exception>(() => service.LaunchInstallerAsync(
            path, _ => throw failure, () => { shutdownCalled = true; return Task.CompletedTask; }));

        Assert.Same(failure, error);
        Assert.False(shutdownCalled);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task RepeatedFailedLaunchesRemoveOnlyTheirOwnDownloads()
    {
        var service = CreateService();
        var first = Target;
        var second = Target;
        var retained = Target;
        Directory.CreateDirectory(retained.Folder);
        File.WriteAllBytes(retained.FilePath, Payload);
        using var handler = new StubUpdateHttpHandler(_ => PayloadResponse());
        using var http = new HttpClient(handler);

        foreach (var target in new[] { first, second })
        {
            var path = await service.DownloadInstallerAsync(Url, target, http, Digest);
            await Assert.ThrowsAsync<Win32Exception>(() => service.LaunchInstallerAsync(
                path, _ => throw new Win32Exception(1223), () => Task.CompletedTask));
            Assert.False(File.Exists(path));
        }

        Assert.NotEqual(first.FilePath, second.FilePath);
        Assert.Equal(new[] { retained.FilePath }, Directory.GetFiles(retained.Folder));
        Assert.Equal(Payload, File.ReadAllBytes(retained.FilePath));
        Assert.Equal(new[] { Url, Url }, handler.RequestedUrls);
    }

    [Fact]
    public async Task LockedCleanupDoesNotMaskOriginalLaunchFailure()
    {
        var target = Target;
        var service = CreateService();
        using var handler = new StubUpdateHttpHandler(_ => PayloadResponse());
        using var http = new HttpClient(handler);
        var path = await service.DownloadInstallerAsync(Url, target, http, Digest);
        var failure = new Win32Exception(5, "fictional launch failure");
        using var locked = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None);

        var error = await Assert.ThrowsAsync<Win32Exception>(() => service.LaunchInstallerAsync(
            path, _ => throw failure, () => Task.CompletedTask));

        Assert.Same(failure, error);
        Assert.True(File.Exists(path));
        Assert.Equal(Payload.Length, locked.Length);
    }

    [Fact]
    public async Task SuccessfulLaunchKeepsVerifiedDownloadAndRequestsShutdownAfterLaunch()
    {
        var target = Target;
        var service = CreateService();
        using var handler = new StubUpdateHttpHandler(_ => PayloadResponse());
        using var http = new HttpClient(handler);
        var path = await service.DownloadInstallerAsync(Url, target, http, Digest);
        var calls = new List<string>();
        service.InstallProgressChanged += (_, args) =>
        {
            Assert.Equal(InstallProgressState.Launching, args.State);
            calls.Add("launching");
        };

        await service.LaunchInstallerAsync(path, startInfo =>
        {
            Assert.Equal(path, startInfo.FileName);
            Assert.Equal("/passive /norestart /relaunch", startInfo.Arguments);
            Assert.True(startInfo.UseShellExecute);
            Assert.Equal(Payload, File.ReadAllBytes(path));
            calls.Add("launch");
        }, () =>
        {
            Assert.True(File.Exists(path));
            calls.Add("shutdown");
            return Task.CompletedTask;
        });

        Assert.Equal(new[] { "launching", "launch", "shutdown" }, calls);
        Assert.Equal(Payload, File.ReadAllBytes(path));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ShutdownFailureAfterLaunchPreservesInstallerAndOriginalError(bool synchronous)
    {
        var target = Target;
        var service = CreateService();
        using var handler = new StubUpdateHttpHandler(_ => PayloadResponse());
        using var http = new HttpClient(handler);
        var path = await service.DownloadInstallerAsync(Url, target, http, Digest);
        var failure = new InvalidOperationException("fictional shutdown failure");
        var launchCalled = false;

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => service.LaunchInstallerAsync(
            path, _ => launchCalled = true, () => synchronous ? throw failure : Task.FromException(failure)));

        Assert.Same(failure, error);
        Assert.True(launchCalled);
        Assert.Equal(Payload, File.ReadAllBytes(path));
    }

    [Fact]
    public async Task LaunchProgressFailureRemovesDownloadWithoutStartingInstaller()
    {
        var target = Target;
        var service = CreateService();
        using var handler = new StubUpdateHttpHandler(_ => PayloadResponse());
        using var http = new HttpClient(handler);
        var path = await service.DownloadInstallerAsync(Url, target, http, Digest);
        var failure = new InvalidOperationException("fictional launch progress failure");
        service.InstallProgressChanged += (_, _) => throw failure;
        var launchCalled = false;
        var shutdownCalled = false;

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => service.LaunchInstallerAsync(
            path, _ => launchCalled = true, () => { shutdownCalled = true; return Task.CompletedTask; }));

        Assert.Same(failure, error);
        Assert.False(launchCalled);
        Assert.False(shutdownCalled);
        Assert.False(File.Exists(path));
    }

    private static HttpResponseMessage PayloadResponse() =>
        new(HttpStatusCode.OK) { Content = new ByteArrayContent(Payload) };

    private static UpdateService CreateService()
    {
        var configuration = Substitute.For<IConfiguration>();
        configuration["Update:Url"].Returns("https://test.example.com/unused-feed");
        return new UpdateService(NullLogger<UpdateService>.Instance, configuration);
    }

    public void Dispose()
    {
        if (Directory.Exists(_temp))
            Directory.Delete(_temp, recursive: true);
    }
}
