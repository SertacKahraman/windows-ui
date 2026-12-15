using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using HarmonyShell.Native;
using HarmonyShell.Services;
using Microsoft.Web.WebView2.Core;

namespace HarmonyShell.Windows;

public partial class NavbarWindow : Window
{
    private const int EmergencyRestoreHotkeyId = 0x5201;

    private static Task<CoreWebView2Environment>? _sharedEnvTask;

    private readonly ShellController _controller;
    private readonly AppBarDockEdge _roleEdge; // Top = StatusBar, Bottom = AppDock
    private readonly AppBarManager _appBarManager;
    private readonly Action _requestShutdown;
    private readonly bool _registerEmergencyHotkey;

    private IntPtr _hwnd;
    private bool _webViewReady;
    private bool _disposed;

    internal NavbarWindow(
        ShellController controller,
        AppBarDockEdge edge,
        Action requestShutdown,
        bool registerEmergencyHotkey = false)
    {
        InitializeComponent();

        _controller = controller;
        _roleEdge = edge;
        _requestShutdown = requestShutdown;
        _registerEmergencyHotkey = registerEmergencyHotkey;

        bool inverted = controller.PinnedStore.Settings.InvertedLayout;
        AppBarDockEdge initialPhysicalEdge = ResolvePhysicalEdge(edge, inverted);
        double dipHeight = edge == AppBarDockEdge.Top
            ? AppBarManager.TopBarDipHeight
            : AppBarManager.BottomBarDipHeight;
        _appBarManager = new AppBarManager(initialPhysicalEdge, dipHeight);
        if (edge == AppBarDockEdge.Top)
        {
            _appBarManager.Positioned += () => _controller.EnsureDynamicIslandAboveStatusBar();
        }

        var mon = MonitorService.GetTargetMonitor();
        Title = edge == AppBarDockEdge.Top ? "HarmonyShell TopBar" : "HarmonyShell Dock";
        Left = mon.DipLeft;
        Width = mon.DipWidth;
        Height = dipHeight;
        Top = initialPhysicalEdge == AppBarDockEdge.Top
            ? mon.DipTop
            : Math.Max(mon.DipTop, mon.DipBottom - dipHeight);

        SourceInitialized += OnSourceInitialized;
        Loaded += OnLoaded;
        ContentRendered += (_, _) => _appBarManager.UpdatePosition();
        Closing += (_, _) => Cleanup();
    }

    private static AppBarDockEdge ResolvePhysicalEdge(AppBarDockEdge roleEdge, bool inverted)
    {
        if (!inverted) return roleEdge;
        return roleEdge == AppBarDockEdge.Top ? AppBarDockEdge.Bottom : AppBarDockEdge.Top;
    }

    public void ApplyInvertedLayout(bool inverted, bool reserveWorkArea)
    {
        AppBarDockEdge nextEdge = ResolvePhysicalEdge(_roleEdge, inverted);
        _appBarManager.SetEdge(nextEdge, reserveWorkArea);
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        ShellLogger.Info($"{Title} SourceInitialized hwnd=0x{_hwnd.ToInt64():X}");

        long exStyle = Win32Native.GetWindowLongPtr(_hwnd, Win32Native.GWL_EXSTYLE).ToInt64();
        Win32Native.SetWindowLongPtr(
            _hwnd,
            Win32Native.GWL_EXSTYLE,
            new IntPtr(exStyle | Win32Native.WS_EX_TOOLWINDOW));

        _controller.ApplySurfaceToWindow(_hwnd);

        if (_registerEmergencyHotkey)
        {
            bool hk = Win32Native.RegisterHotKey(
                _hwnd,
                EmergencyRestoreHotkeyId,
                Win32Native.MOD_CONTROL | Win32Native.MOD_ALT | Win32Native.MOD_SHIFT,
                Win32Native.VK_R);
            ShellLogger.Info($"Emergency hotkey registered={hk}");
        }

        HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);
        bool reserve = _roleEdge == AppBarDockEdge.Top
            || string.Equals(_controller.PinnedStore.Settings.DockMode, "always", StringComparison.OrdinalIgnoreCase);
        _appBarManager.Register(this, reserveWorkArea: reserve);

        _controller.RegisterBar(
            _roleEdge,
            _hwnd,
            PostStateJson,
            () => _controller.ApplySurfaceToWindow(_hwnd),
            () => _appBarManager.UpdatePosition(force: true),
            hide => _appBarManager.SetFullscreenAutoHide(
                hide,
                restoreVisible: _roleEdge == AppBarDockEdge.Top || !_controller.IsDockHidden),
            visible => _appBarManager.SetVisibility(visible),
            res => _appBarManager.SetWorkAreaReservation(res),
            (inv, res) => ApplyInvertedLayout(inv, res),
            widthDip => _appBarManager.SetCustomWidth(widthDip),
            () => _appBarManager.CurrentPhysicalBounds,
            GetAnchorEdgeDip,
            GetWindowLeftDip);
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            _appBarManager.UpdatePosition();
            await InitializeWebViewAsync();
            _appBarManager.UpdatePosition();
            _controller.SampleLuminanceNow();
            _controller.SendFullState(_roleEdge == AppBarDockEdge.Top ? ShellSurface.TopBar : ShellSurface.Dock);
        }
        catch (Exception ex)
        {
            ShellLogger.Error($"{Title} OnLoaded failed", ex);
        }
    }

    internal static Task<CoreWebView2Environment> GetSharedWebViewEnvironmentAsync()
    {
        if (_sharedEnvTask == null)
        {
            string userDataDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "HarmonyShell",
                "WebView2");
            Directory.CreateDirectory(userDataDir);
            var options = new CoreWebView2EnvironmentOptions(
                "--renderer-process-limit=1 --disable-background-networking --disable-default-apps --disable-extensions --disable-sync --metrics-recording-only");
            _sharedEnvTask = CoreWebView2Environment.CreateAsync(null, userDataDir, options);
        }
        return _sharedEnvTask;
    }

    private async Task InitializeWebViewAsync()
    {
        try
        {
            WebView.DefaultBackgroundColor = System.Drawing.Color.Transparent;

            var env = await GetSharedWebViewEnvironmentAsync();
            await WebView.EnsureCoreWebView2Async(env);

            var core = WebView.CoreWebView2;
            core.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Low;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreDevToolsEnabled = _controller.UseDevServer;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.Settings.IsGeneralAutofillEnabled = false;
            core.Settings.IsPasswordAutosaveEnabled = false;
            core.Settings.IsBuiltInErrorPageEnabled = false;

            core.WebMessageReceived += (_, args) => _controller.HandleBridgeMessage(args.WebMessageAsJson);
            core.NavigationCompleted += (_, navArgs) =>
            {
                ShellLogger.Info($"{Title} NavigationCompleted success={navArgs.IsSuccess} status={navArgs.WebErrorStatus}");
                if (navArgs.IsSuccess)
                {
                    _controller.SampleLuminanceNow();
                    _controller.SendFullState(_roleEdge == AppBarDockEdge.Top ? ShellSurface.TopBar : ShellSurface.Dock);
                }
            };

            string modeQuery = _roleEdge == AppBarDockEdge.Top ? "topbar" : "dock";
            string? distPath = ShellController.LocateUiDistFolder();

            if (!_controller.UseDevServer && distPath != null)
            {
                core.SetVirtualHostNameToFolderMapping(
                    "harmonyshell.local",
                    distPath,
                    CoreWebView2HostResourceAccessKind.Allow);
                core.Navigate($"https://harmonyshell.local/index.html?mode={modeQuery}");
            }
            else
            {
                core.Navigate($"http://localhost:5173/?mode={modeQuery}");
            }

            _webViewReady = true;
        }
        catch (Exception ex)
        {
            ShellLogger.Error($"{Title} InitializeWebViewAsync failed", ex);
            _controller.TaskbarGuard.RestoreTaskbar();
            System.Windows.MessageBox.Show(
                $"WebView2 başlatılamadı:\n{ex.Message}",
                "HarmonyShell",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            _requestShutdown();
        }
    }

    private void PostStateJson(string json)
    {
        if (!_webViewReady || _disposed || WebView.CoreWebView2 == null) return;
        WebView.CoreWebView2.PostWebMessageAsJson(json);
    }

    private double GetWindowLeftDip()
    {
        var mon = MonitorService.GetTargetMonitor();
        var rc = _appBarManager.CurrentPhysicalBounds;
        return rc.Right > rc.Left ? rc.Left / mon.DpiScaleX : Left;
    }

    private double GetAnchorEdgeDip()
    {
        var mon = MonitorService.GetTargetMonitor();
        var rc = _appBarManager.CurrentPhysicalBounds;
        bool atTop = _appBarManager.CurrentEdge == AppBarDockEdge.Top;
        double fallbackHeight = _roleEdge == AppBarDockEdge.Top
            ? AppBarManager.TopBarDipHeight
            : AppBarManager.BottomBarDipHeight;

        if (atTop)
        {
            return rc.Bottom > rc.Top ? rc.Bottom / mon.DpiScaleY : (mon.DipTop + fallbackHeight);
        }
        return rc.Bottom > rc.Top
            ? rc.Top / mon.DpiScaleY
            : (mon.DipBottom - fallbackHeight);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (_roleEdge == AppBarDockEdge.Top
            && msg == (int)Win32Native.WM_ACTIVATE
            && (wParam.ToInt64() & 0xFFFF) != 0)
        {
            _controller.EnsureDynamicIslandAboveStatusBar();
        }

        if (_roleEdge == AppBarDockEdge.Bottom
            && (msg == (int)Win32Native.WM_MOUSEACTIVATE
                || (msg == (int)Win32Native.WM_ACTIVATE && (wParam.ToInt64() & 0xFFFF) != 0)
                || (msg == (int)Win32Native.WM_PARENTNOTIFY && (wParam.ToInt64() & 0xFFFF) == 0x0201)))
        {
            _controller.NotifyDockInteracted();
        }

        if (_registerEmergencyHotkey && msg == Win32Native.WM_HOTKEY && wParam.ToInt32() == EmergencyRestoreHotkeyId)
        {
            handled = true;
            _requestShutdown();
            return IntPtr.Zero;
        }

        if (msg == (int)Win32Native.WM_DPICHANGED)
        {
            MonitorService.Current?.NotifyDpiChanged();
        }

        if (msg == (int)_appBarManager.CallbackMessage)
        {
            int abn = wParam.ToInt32();
            if (abn == 1) // ABN_POSCHANGED
            {
                _appBarManager.UpdatePosition();
            }
            else if (abn == 2) // ABN_FULLSCREENAPP
            {
                _controller.CheckFullscreenStateNow();
            }
            handled = true;
        }

        return IntPtr.Zero;
    }

    public void Cleanup()
    {
        if (_disposed) return;
        _disposed = true;

        if (_registerEmergencyHotkey && _hwnd != IntPtr.Zero)
        {
            Win32Native.UnregisterHotKey(_hwnd, EmergencyRestoreHotkeyId);
        }

        _appBarManager.Dispose();
    }
}
