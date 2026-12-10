using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using DbClone.Installer.ViewModels;
using DbClone.Installer.Views;
using WixToolset.BootstrapperApplicationApi;

namespace DbClone.Installer;

/// <summary>
/// Custom WPF bootstrapper application for DbClone installer.
/// Inherits from BootstrapperApplication and overrides Run() to show
/// the custom WPF window and interact with the Burn engine.
/// </summary>
public sealed class DbCloneBootstrapperApplication : BootstrapperApplication
{
    private Dispatcher? _dispatcher;
    private InstallerViewModel? _viewModel;
    private IBootstrapperCommand? _command;

    /// <summary>
    /// True when the installer was launched with /relaunch (used by the app's
    /// auto-update flow); the app is restarted after a successful install.
    /// </summary>
    private bool _relaunchAfterInstall;

    /// <summary>
    /// Called by the engine before <see cref="Run"/>; captures the command
    /// (requested action and display level) and the engine reference.
    /// </summary>
    protected override void OnCreate(CreateEventArgs args)
    {
        _command = args.Command;

        // Detect /relaunch (used by the app's autoupdate flow). Burn surfaces
        // the user-supplied switches it did not consume via
        // Command.CommandLine; the raw Environment process args are lost when
        // Burn relaunches itself elevated, so check both sources.
        _relaunchAfterInstall =
            ContainsRelaunch(args.Command?.CommandLine)
            || ContainsRelaunch(string.Join(" ", Environment.GetCommandLineArgs()));

        base.OnCreate(args);
    }

    private static bool ContainsRelaunch(string? text) =>
        text is not null
        && text.IndexOf("/relaunch", StringComparison.OrdinalIgnoreCase) >= 0;

    protected override void Run()
    {
        // Silent/unattended launches (autoupdate with /passive or /quiet) and
        // maintenance actions from Add/Remove Programs (uninstall/repair):
        // drive the engine directly without showing the wizard.
        var requestedAction = _command?.Action ?? LaunchAction.Install;
        var isInstallAction = requestedAction == LaunchAction.Unknown
            || requestedAction == LaunchAction.Install
            || requestedAction == LaunchAction.UpdateReplace
            || requestedAction == LaunchAction.Help;

        if (_command is null || _command.Display != Display.Full || !isInstallAction)
        {
            RunSilent(requestedAction);
            return;
        }

        RunWizard();
    }

    /// <summary>
    /// Shows the WPF wizard. Burn hosts <see cref="Run"/> on an MTA thread,
    /// but WPF requires an STA thread, so the entire UI lives on a
    /// dedicated STA thread; the calling thread blocks until it exits.
    /// </summary>
    private void RunWizard()
    {
        var uiDone = new System.Threading.ManualResetEventSlim(false);

        var uiThread = new System.Threading.Thread(() =>
        {
            try
            {
                _dispatcher = Dispatcher.CurrentDispatcher;

                // Create WPF Application to load theme resources
                var app = new App();
                app.InitializeComponent();

                _viewModel = new InstallerViewModel(engine);

                // Subscribe to engine events to forward to the view model on the UI thread
                // Each detection pass must describe the machine as it is now: the legacy
                // Inno variable is cleared at detect begin, before the search that writes
                // it runs, so a pass that no longer finds the record reports no folder.
                DetectBegin += (_, _) => _dispatcher.Invoke(() => _viewModel.ClearLegacyInnoVariable());
                DetectComplete += (_, args) => _dispatcher.Invoke(() => _viewModel.OnDetectComplete(args));
                DetectRelatedBundle += (_, args) => _dispatcher.Invoke(() => _viewModel.OnDetectRelatedBundle(args));
                DetectRelatedMsiPackage += (_, args) => _dispatcher.Invoke(() => _viewModel.OnDetectRelatedMsiPackage(args));
                PlanComplete += (_, args) => _dispatcher.Invoke(() => _viewModel.OnPlanComplete(args));
                ApplyBegin += (_, args) => _dispatcher.Invoke(() => _viewModel.OnApplyBegin(args));
                ApplyComplete += (_, args) => _dispatcher.Invoke(() => _viewModel.OnApplyComplete(args));
                ExecuteProgress += (_, args) => _dispatcher.Invoke(() => _viewModel.OnExecuteProgress(args));

                var window = new InstallerWindow { DataContext = _viewModel };

                // MainWindow must be set manually (no Application.Run);
                // its hwnd is passed to engine.Apply as the parent window.
                app.MainWindow = window;

                window.Closed += (_, _) =>
                {
                    engine.Quit(_viewModel.ExitCode);
                    _dispatcher.InvokeShutdown();
                };

                window.Show();

                // Kick off detection to determine installed state
                engine.Detect();

                // Run WPF message loop (blocks until shutdown)
                Dispatcher.Run();
            }
            finally
            {
                uiDone.Set();
            }
        })
        {
            Name = "DbCloneInstallerUI",
            IsBackground = false,
        };
        uiThread.SetApartmentState(System.Threading.ApartmentState.STA);
        uiThread.Start();
        uiDone.Wait();
    }

    /// <summary>
    /// Headless flow for passive/quiet/silent command lines. Detects, plans
    /// the requested action (install by default) and applies, then quits with
    /// the engine result. No wizard is shown, but an invisible owner window is
    /// created because engine.Apply rejects a NULL parent hwnd even in quiet
    /// mode.
    /// </summary>
    private void RunSilent(LaunchAction requestedAction)
    {
        var action = requestedAction;
        if (action == LaunchAction.Unknown || action == LaunchAction.Help)
            action = LaunchAction.Install;

        var plannedAction = action;

        // Invisible owner window on a dedicated STA thread: WPF windows need
        // STA, and Burn hosts Run() on an MTA thread.
        Dispatcher? silentDispatcher = null;
        var hwnd = System.IntPtr.Zero;
        var ready = new System.Threading.ManualResetEventSlim(false);

        var staThread = new System.Threading.Thread(() =>
        {
            silentDispatcher = Dispatcher.CurrentDispatcher;

            var owner = new Window
            {
                Width = 1,
                Height = 1,
                WindowStyle = WindowStyle.None,
                ShowInTaskbar = false,
                ShowActivated = false
            };
            owner.Show();
            owner.Hide(); // stays invisible, but the hwnd remains valid

            hwnd = new System.Windows.Interop.WindowInteropHelper(owner).Handle;
            ready.Set();

            Dispatcher.Run();
            owner.Close();
        })
        {
            Name = "DbCloneInstallerSilent",
            IsBackground = false
        };
        staThread.SetApartmentState(System.Threading.ApartmentState.STA);
        staThread.Start();
        ready.Wait();

        DetectComplete += (_, args) =>
        {
            if (args.Status < 0)
            {
                silentDispatcher?.InvokeShutdown();
                engine.Quit(args.Status);
                return;
            }

            // Same rule as the wizard: a legacy Inno Setup installation stops an
            // install, and the package blocks the same record itself. Only an
            // install is refused - a repair or an uninstall writes no new
            // installation and is how the machine is cleaned up.
            var legacyInno = WritesInstallation(plannedAction) ? ReadVariable("LegacyInnoFolder") : null;
            if (legacyInno is not null)
            {
                StopForLegacyInno(legacyInno, silentDispatcher);
                return;
            }

            engine.Plan(plannedAction);
        };

        PlanComplete += (_, args) =>
        {
            if (args.Status >= 0)
                engine.Apply(hwnd);
            else
            {
                silentDispatcher?.InvokeShutdown();
                engine.Quit(args.Status);
            }
        };

        ApplyComplete += (_, args) =>
        {
            LogOperatorLine($"ApplyComplete status={args.Status} relaunch={_relaunchAfterInstall}");

            if (args.Status >= 0 && _relaunchAfterInstall)
                RelaunchApplication();

            silentDispatcher?.InvokeShutdown();
            engine.Quit(args.Status);
        };

        engine.Detect();

        // Block Run() until the silent pump finishes.
        staThread.Join();
    }

    /// <summary>
    /// Ends a silent install that found a legacy Inno Setup record: records the
    /// sentence, shows it to the user of a passive run and quits with the
    /// shared failure code. A passive run is the application's own update,
    /// which has already closed itself, so this dialog is the only place the
    /// recovery instruction is read; a quiet run shows no dialog and reports
    /// the failure through its exit code alone.
    /// </summary>
    private void StopForLegacyInno(string folder, Dispatcher? dispatcher)
    {
        var message = LegacyInnoBlock.Message(folder);
        LogOperatorLine($"blocked: {message}");

        if (_command?.Display == Display.Passive)
        {
            dispatcher?.Invoke(() => MessageBox.Show(
                message,
                "DbClone Setup",
                MessageBoxButton.OK,
                MessageBoxImage.Warning));
        }

        dispatcher?.InvokeShutdown();
        engine.Quit(LegacyInnoBlock.ExitCode);
    }

    /// <summary>
    /// True for the actions that write a new installation; only those can be
    /// blocked by a legacy Inno Setup record.
    /// </summary>
    private static bool WritesInstallation(LaunchAction action) =>
        action is LaunchAction.Unknown or LaunchAction.Install or LaunchAction.UpdateReplace;

    /// <summary>
    /// Reads a bundle variable as text, expanding the reference rather than the
    /// value: a formatted variable's own default is resolved when the reference
    /// is expanded, while the plain string a registry search wrote is handed
    /// back untouched - which is what keeps brackets in a folder name
    /// ("D:\Apps\DbClone [Tools]") literal instead of reading them as variable
    /// references. Null for an absent or empty value.
    /// </summary>
    private string? ReadVariable(string name)
    {
        try
        {
            var value = engine.FormatString($"[{name}]");
            return string.IsNullOrWhiteSpace(value) ? null : value;
        }
        catch
        {
            // Variable not defined.
            return null;
        }
    }

    /// <summary>
    /// Appends one line to %TEMP%\dbclone-relaunch.log, the operator channel of
    /// the update flow that drives this Setup exe. Diagnostic only.
    /// </summary>
    private static void LogOperatorLine(string line)
    {
        try
        {
            File.AppendAllText(
                Path.Combine(Path.GetTempPath(), "dbclone-relaunch.log"),
                $"{DateTime.Now:O} {line}\n");
        }
        catch
        {
            // Diagnostic only.
        }
    }

    /// <summary>
    /// Restarts the installed application after a successful silent update.
    /// Launched via cmd start so the app is fully detached from the
    /// bootstrapper's process/job objects and survives engine.Quit().
    /// Best-effort: failures never affect the installer exit code.
    /// </summary>
    private void RelaunchApplication()
    {
        try
        {
            var folder = ReadVariable("InstallFolder") ?? string.Empty;

            var exePath = folder.Length == 0
                              ? ""
                              : Path.Combine(folder.TrimEnd('\\'), "DbClone.exe");
            LogOperatorLine($"relaunch: folder='{folder}' exe='{exePath}' exists={File.Exists(exePath)}");

            if (string.IsNullOrEmpty(exePath) || !File.Exists(exePath))
                return;

            var dir = Path.GetDirectoryName(exePath);
            var psi = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c start \"\" \"{exePath}\"",
                WorkingDirectory = dir,
                UseShellExecute = true,
                CreateNoWindow = true
            };
            Process.Start(psi);
            LogOperatorLine("relaunch started via cmd.");
        }
        catch (Exception ex)
        {
            LogOperatorLine($"relaunch ERROR: {ex}");
        }
    }
}
