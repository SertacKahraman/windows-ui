using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Forms;
using SertachUI.Native;
using SertachUI.Services;
using SertachUI.Windows;

namespace SertachUI;

public partial class App : System.Windows.Application
{
    private Mutex? _singleInstanceMutex;
    private ShellController? _controller;
    private DesktopSurfaceWindow? _desktopWindow;
    private NavbarWindow? _topBarWindow;
    private NavbarWindow? _bottomDockWindow;
    private NotifyIcon? _trayIcon;
    private Icon? _trayIconAsset;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShellLogger.Reset();

        if (e.Args.Any(a => a.Equals("--shutdown", StringComparison.OrdinalIgnoreCase)))
        {
            RequestExistingInstanceShutdown();
            Shutdown();
            return;
        }

        _singleInstanceMutex = new Mutex(true, "sertachUI_SingleInstance_Mutex_v1", out bool createdNew);
        if (!createdNew)
        {
            ShellLogger.Info("Another Sertach UI instance is already running; exiting.");
            Shutdown();
            return;
        }

        try
        {
            AppAssetService.EnsureExtracted();
        }
        catch (Exception ex)
        {
            ShellLogger.Error("Could not load the files embedded in Sertach UI.", ex);
            _singleInstanceMutex.ReleaseMutex();
            _singleInstanceMutex.Dispose();
            _singleInstanceMutex = null;
            System.Windows.MessageBox.Show(
                $"Sertach UI başlatılamadı:\n{ex.Message}",
                "Sertach UI",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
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

    private static void RequestExistingInstanceShutdown()
    {
        string? executablePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(executablePath))
        {
            ShellLogger.Error("Could not resolve the executable path for the shutdown request.");
            return;
        }

        string executableName = Path.GetFileNameWithoutExtension(executablePath);
        foreach (Process process in Process.GetProcessesByName(executableName))
        {
            using (process)
            {
                if (process.Id == Environment.ProcessId) continue;

                try
                {
                    if (!string.Equals(process.ProcessName, executableName, StringComparison.OrdinalIgnoreCase)) continue;

                    uint targetPid = (uint)process.Id;
                    Win32Native.EnumWindows((hwnd, _) =>
                    {
                        Win32Native.GetWindowThreadProcessId(hwnd, out uint windowPid);
                        if (windowPid == targetPid)
                        {
                            Win32Native.PostMessage(hwnd, Win32Native.WM_HOTKEY, new IntPtr(0x5201), IntPtr.Zero);
                        }
                        return true;
                    }, IntPtr.Zero);
                }
                catch (Exception ex)
                {
                    ShellLogger.Error($"Could not send shutdown request to PID {process.Id}.", ex);
                }
            }
        }
    }

    private void SetupRecoveryTrayIcon()
    {
        string executablePath = Environment.ProcessPath
            ?? throw new InvalidOperationException("Could not resolve the Sertach UI executable path for its tray icon.");
        _trayIconAsset = Icon.ExtractAssociatedIcon(executablePath)
            ?? throw new InvalidOperationException($"Could not load the Sertach UI executable icon: {executablePath}");
        _trayIcon = new NotifyIcon
        {
            Icon = _trayIconAsset,
            Visible = true,
        };
        _trayIcon.DoubleClick += (_, _) => _controller?.OpenSettingsWindow(0);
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
        menu.Items.Add(Loc.T("tray.sertachUISettings"), null, (_, _) =>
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
        _trayIconAsset?.Dispose();
        _trayIconAsset = null;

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
