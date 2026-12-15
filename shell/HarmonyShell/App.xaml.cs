using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Forms;
using HarmonyShell.Services;
using HarmonyShell.Windows;

namespace HarmonyShell;

public partial class App : System.Windows.Application
{
    private Mutex? _singleInstanceMutex;
    private ShellController? _controller;
    private DesktopSurfaceWindow? _desktopWindow;
    private NavbarWindow? _topBarWindow;
    private NavbarWindow? _bottomDockWindow;
    private NotifyIcon? _trayIcon;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShellLogger.Reset();

        _singleInstanceMutex = new Mutex(true, "HarmonyShell_SingleInstance_Mutex_v1", out bool createdNew);
        if (!createdNew)
        {
            ShellLogger.Info("Another HarmonyShell instance is already running; exiting.");
            Shutdown();
            return;
        }

        // Bulletproof Windows taskbar + native desktop icon recovery hooks on any exit or unexpected exception
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            ShellLogger.Info("ProcessExit triggered; restoring taskbar & desktop icons.");
            TaskbarGuard.ForceRestoreImmediate();
            DesktopGuard.ForceRestoreImmediate();
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            ShellLogger.Error("AppDomain UnhandledException", args.ExceptionObject as Exception);
            TaskbarGuard.ForceRestoreImmediate();
            DesktopGuard.ForceRestoreImmediate();
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            ShellLogger.Error("UnobservedTaskException", args.Exception);
            args.SetObserved();
        };
        DispatcherUnhandledException += (_, args) =>
        {
            ShellLogger.Error("DispatcherUnhandledException", args.Exception);
            TaskbarGuard.ForceRestoreImmediate();
            DesktopGuard.ForceRestoreImmediate();
            args.Handled = false;
        };

        bool useDevServer = e.Args.Any(a => a.Equals("--dev", StringComparison.OrdinalIgnoreCase));

        _controller = new ShellController(Dispatcher, useDevServer, ShutdownGracefully, RestartGracefully);
        SetupRecoveryTrayIcon();

        _desktopWindow = new DesktopSurfaceWindow(_controller);

        _topBarWindow = new NavbarWindow(
            _controller,
            AppBarDockEdge.Top,
            ShutdownGracefully,
            registerEmergencyHotkey: true);

        _bottomDockWindow = new NavbarWindow(
            _controller,
            AppBarDockEdge.Bottom,
            ShutdownGracefully,
            registerEmergencyHotkey: false);

        _desktopWindow.Show();
        _topBarWindow.Show();
        _bottomDockWindow.Show();
        _controller.StartTracking();
    }

    private void SetupRecoveryTrayIcon()
    {
        _trayIcon = new NotifyIcon
        {
            Icon = SystemIcons.Application,
            Visible = true,
        };
        RebuildRecoveryTrayMenu();
        Loc.Changed += () => Dispatcher.BeginInvoke(RebuildRecoveryTrayMenu);
    }

    private void RebuildRecoveryTrayMenu()
    {
        if (_trayIcon == null) return;
        var oldMenu = _trayIcon.ContextMenuStrip;

        var menu = new ContextMenuStrip();
        menu.Items.Add(Loc.T("tray.toggleWindowsTaskbar"), null, (_, _) =>
        {
            _controller?.TaskbarGuard.ToggleTaskbar();
            _controller?.BroadcastSystemIfChanged(force: true);
        });
        menu.Items.Add(Loc.T("tray.toggleLayout"), null, (_, _) =>
        {
            _controller?.ToggleInvertedLayout();
        });
        menu.Items.Add(Loc.T("tray.harmonySettings"), null, (_, _) =>
        {
            _controller?.OpenSettingsWindow(0);
        });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Loc.T("tray.exitRestore"), null, (_, _) => ShutdownGracefully());

        string tip = Loc.T("tray.recoveryTooltip");
        _trayIcon.Text = tip.Length <= 63 ? tip : tip.Substring(0, 63);
        _trayIcon.ContextMenuStrip = menu;
        oldMenu?.Dispose();
    }

    private void RestartGracefully()
    {
        string? exe = AutostartService.GetCurrentExecutablePath();
        CleanupBeforeExit();
        if (!string.IsNullOrWhiteSpace(exe) && File.Exists(exe))
        {
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = exe,
                    WorkingDirectory = Path.GetDirectoryName(exe) ?? AppContext.BaseDirectory,
                    UseShellExecute = false,
                });
            }
            catch (Exception ex)
            {
                ShellLogger.Error("RestartGracefully launch failed", ex);
            }
        }
        Shutdown();
    }

    private void ShutdownGracefully()
    {
        CleanupBeforeExit();
        Shutdown();
    }

    private void CleanupBeforeExit()
    {
        if (_trayIcon != null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _trayIcon = null;
        }

        _desktopWindow?.Close();
        _topBarWindow?.Cleanup();
        _topBarWindow?.Close();
        _bottomDockWindow?.Cleanup();
        _bottomDockWindow?.Close();
        _controller?.Dispose();
        if (_singleInstanceMutex != null)
        {
            try { _singleInstanceMutex.ReleaseMutex(); } catch { }
            _singleInstanceMutex.Dispose();
            _singleInstanceMutex = null;
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _topBarWindow?.Cleanup();
        _bottomDockWindow?.Cleanup();
        TaskbarGuard.ForceRestoreImmediate();
        DesktopGuard.ForceRestoreImmediate();
        base.OnExit(e);
    }
}
