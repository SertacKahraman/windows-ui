using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Threading;
using HarmonyShell.Models;
using HarmonyShell.Native;
using HarmonyShell.Windows;

namespace HarmonyShell.Services;

internal enum ShellSurface
{
    TopBar,
    Dock,
    Desktop,
}

/// <summary>
/// Central coordinator shared by TopBarWindow, NavbarWindow (Dock), and DesktopSurfaceWindow.
/// Uses targeted, diff-based IPC slices so idle CPU & memory usage stay minimal.
/// </summary>
internal sealed class ShellController : IDisposable
{
    public const uint DarkAcrylicAbgr = 0x7420120B;
    public const uint LightAcrylicAbgr = 0x9AFBF7F3;

    private static readonly string[] DefaultStarterWidgets =
    {
        "calendar",
        "weather",
        "flip-clock",
        "system-graphs",
        "sticky-note",
    };

    private static readonly JsonSerializerOptions PatchJsonOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _statusPollTimer;
    private readonly DispatcherTimer _luminanceTimer;
    private readonly DispatcherTimer _intelliHideTimer;
    private readonly DispatcherTimer _dockHwndHideDelayTimer;
    private readonly DispatcherTimer _dockDragTimer;
    private bool _isDockDragging;
    private double _lastExternalDockDragX = double.NaN;
    private readonly Action _requestShutdown;
    private readonly Action _requestRestart;
    private readonly List<Action> _surfaceRefreshers = new();
    private readonly List<Action> _barRepositioners = new();
    private readonly List<Action<bool>> _fullscreenHandlers = new();
    private SettingsWindow? _settingsWindow;

    private Action<string>? _topBarPost;
    private Action<string>? _dockPost;
    private Action<string>? _desktopPost;
    private Action<IReadOnlyList<string>>? _beginDesktopDragTrack;
    private Action? _stopDesktopDragTrack;
    private Action<IReadOnlyList<string>>? _executeDesktopNativeDrag;
    private IntPtr _topBarHwnd;
    private string _lastSystemJson = string.Empty;
    private string _lastDesktopTimerFingerprint = string.Empty;
    private List<string> _cachedWidgetPhotoDataUrls = new();
    private int _photoLoadGeneration;
    private bool _wasFullscreen;

    private Action<bool>? _setBottomDockVisibility;
    private Action<bool>? _setBottomDockAppBarReserve;
    private Action<bool, bool>? _applyStatusBarEdge;
    private Action<bool, bool>? _applyDockEdge;
    private Action<double?>? _setDockCustomWidth;
    private Func<Win32Native.RECT>? _topBoundsProvider;
    private Func<Win32Native.RECT>? _bottomBoundsProvider;
    private Func<double>? _topBarBottomDipProvider;
    private Func<double>? _topBarLeftDipProvider;
    private Func<double>? _bottomBarTopDipProvider;
    private Func<double>? _dockLeftDipProvider;
    private bool _isFullscreen;
    private int _fullscreenTickCounter;
    private bool _dockHidden;
    private DateTime? _pendingHideSinceUtc;
    private DateTime _lastOverlapCheckUtc = DateTime.MinValue;
    private bool _cachedWindowOverlapsDock;
    private bool _disposed;

    public TaskbarGuard TaskbarGuard { get; }
    public DesktopGuard DesktopGuard { get; }
    public PinnedAppsStore PinnedStore { get; }
    public MonitorService Monitors { get; }
    public WindowTrackerService WindowTracker { get; }
    public DesktopItemsService DesktopItems { get; }
    public TrayAppsService TrayApps { get; }
    public ShellContextMenuService ShellContextMenu { get; }
    public SystemStatusService SystemStatus { get; }
    public MediaSessionService MediaSession { get; }
    public IslandEventMonitor IslandEvents { get; }
    public DownloadTrackerService DownloadTracker { get; }
    public IslandTimerService IslandTimer { get; }
    public BackdropLuminanceService TopLuminance { get; } = new();
    public BackdropLuminanceService BottomLuminance { get; } = new();
    public TooltipHudWindow TooltipHud { get; }
    public DockPreviewWindow DockPreview { get; }
    public FlyoutMenuWindow FlyoutMenu { get; }
    public StatusFlyoutWindow StatusFlyout { get; }
    public NativeFlyoutPositioner NativeFlyouts { get; }
    public DynamicIslandWindow DynamicIsland { get; }
    public bool UseDevServer { get; }
    public bool IsDockHidden => _dockHidden;

    public ShellController(
        Dispatcher dispatcher,
        bool useDevServer,
        Action requestShutdown,
        Action requestRestart)
    {
        _dispatcher = dispatcher;
        UseDevServer = useDevServer;
        _requestShutdown = requestShutdown;
        _requestRestart = requestRestart;

        TaskbarGuard = new TaskbarGuard();
        DesktopGuard = new DesktopGuard();
        PinnedStore = new PinnedAppsStore();
        EnsureActiveWidgetsInitialized();
        Monitors = new MonitorService(dispatcher, PinnedStore.Settings.TargetMonitorDevice);
        Monitors.DisplayConfigurationChanged += HandleDisplayConfigurationChanged;
        Loc.Initialize(PinnedStore.Settings.Language);
        var sharedIcons = new IconExtractor();
        WindowTracker = new WindowTrackerService(PinnedStore, sharedIcons, dispatcher);
        DesktopItems = new DesktopItemsService(dispatcher, sharedIcons);
        TrayApps = new TrayAppsService(sharedIcons);
        ShellContextMenu = new ShellContextMenuService(dispatcher);
        SystemStatus = new SystemStatusService();

        ShellContextMenu.RenameVerbRequested += path =>
        {
            string msg = JsonSerializer.Serialize(new { type = "desktop:startRename", path });
            _desktopPost?.Invoke(msg);
        };
        ShellContextMenu.ToggleDockPinRequested += path =>
        {
            WindowTracker.TogglePinFromFilePath(path);
        };
        ShellContextMenu.BackgroundActionRequested += action =>
        {
            switch (action)
            {
                case "toggleIcons":
                    PinnedStore.Settings.ShowDesktopIcons = !PinnedStore.Settings.ShowDesktopIcons;
                    PinnedStore.SaveSettings();
                    BroadcastUiState();
                    break;
                case "toggleWidgets":
                    PinnedStore.Settings.ShowDesktopWidgets = !PinnedStore.Settings.ShowDesktopWidgets;
                    PinnedStore.SaveSettings();
                    BroadcastUiState();
                    break;
                case "sort:name":
                    DesktopItems.SortDesktop("name");
                    break;
                case "sort:kind":
                    DesktopItems.SortDesktop("kind");
                    break;
                case "sort:date":
                    DesktopItems.SortDesktop("date");
                    break;
                case "refresh":
                    RefreshDesktopFull();
                    break;
                case "toggleInverted":
                    ToggleInvertedLayout();
                    break;
                case "openWidgetGallery":
                    OpenWidgetGallery();
                    break;
            }
        };
        ShellContextMenu.CommandInvoked += () =>
        {
            _dispatcher.InvokeAsync(async () =>
            {
                await Task.Delay(350);
                DesktopItems.RefreshNow();
                await Task.Delay(800);
                DesktopItems.RefreshNow();
            });
        };
        MediaSession = new MediaSessionService(dispatcher);
        IslandEvents = new IslandEventMonitor(dispatcher, SystemStatus, PinnedStore.Settings);
        DownloadTracker = new DownloadTrackerService(dispatcher);
        IslandTimer = new IslandTimerService(dispatcher);
        TooltipHud = new TooltipHudWindow();
        TooltipHud.WindowActivateRequested += hwnd => WindowTracker.ActivateWindow(hwnd);
        TooltipHud.WindowCloseRequested += hwnd => WindowTracker.CloseWindow(hwnd);
        DockPreview = new DockPreviewWindow();
        DockPreview.WindowActivateRequested += hwnd => WindowTracker.ActivateWindow(hwnd);
        DockPreview.WindowCloseRequested += hwnd => WindowTracker.CloseWindow(hwnd);
        FlyoutMenu = new FlyoutMenuWindow();
        FlyoutMenu.ShouldDeferDeactivateClose = () =>
            Win32Native.GetCursorPos(out var pt) && IsPointInsideStatusBar(pt);
        StatusFlyout = new StatusFlyoutWindow(this);
        NativeFlyouts = new NativeFlyoutPositioner();
        WindowTracker.StartMenuOpened += hwnd => NativeFlyouts.NotifyStartMenuOpened(hwnd);
        WindowTracker.StartMenuClosed += () => NativeFlyouts.NotifyStartMenuClosed();
        DynamicIsland = new DynamicIslandWindow();

        DynamicIsland.PlayPauseRequested += () => _ = MediaSession.TogglePlayPauseAsync();
        DynamicIsland.NextRequested += () => _ = MediaSession.SkipNextAsync();
        DynamicIsland.PreviousRequested += () => _ = MediaSession.SkipPreviousAsync();
        DynamicIsland.SeekRequested += seconds => _ = MediaSession.SeekToSecondsAsync(seconds);
        DynamicIsland.FocusSourceAppRequested += () =>
        {
            if (WindowTracker.TryFocusMediaSourceWindow(
                MediaSession.CurrentSourceAppUserModelId,
                MediaSession.Current.SourceApp,
                MediaSession.Current.Title))
            {
                DynamicIsland.Collapse();
            }
        };
        DynamicIsland.ExpandedStateChanged += _ => BroadcastUiState();
        DynamicIsland.TimerTogglePauseRequested += () => IslandTimer.TogglePause();
        DynamicIsland.TimerAddMinutesRequested += mins => IslandTimer.AddMinutes(mins);
        DynamicIsland.TimerCancelRequested += () => IslandTimer.Cancel();
        DynamicIsland.TimerDismissAlertRequested += () => IslandTimer.DismissFinishedAlert();
        DynamicIsland.OpenDownloadsFolderRequested += () => LaunchShellUri(DownloadTracker.DownloadsDirectory);

        WindowTracker.AppsChanged += () =>
        {
            BroadcastApps();
            CheckFullscreenStateNow();
            TickIntelliHide(forceOverlapRefresh: true);
            if (!_isFullscreen && PinnedStore.Settings.Theme == "adaptive" && SampleLuminanceIfChanged())
            {
                BroadcastUiState();
            }
        };
        DesktopItems.ItemsChanged += BroadcastDesktopItems;
        MediaSession.MediaChanged += () =>
        {
            DynamicIsland.UpdateMedia(MediaSession.Current, MediaSession.CurrentThumbnailPngBytes);
            if (IsWidgetActive("now-playing"))
            {
                _desktopPost?.Invoke(SerializePatch(new HarmonyShellStateDto { Media = MediaSession.Current }));
            }
        };
        IslandEvents.HudRequested += hud =>
        {
            if (_disposed || _isFullscreen) return;
            // Suppress duplicate volume/brightness HUD while the user is already dragging sliders inside StatusFlyout
            if (StatusFlyout.IsVisible && hud.Kind is IslandHudKind.Volume or IslandHudKind.Brightness)
            {
                return;
            }
            DynamicIsland.ShowHud(hud);
            if (hud.Kind is IslandHudKind.Volume
                or IslandHudKind.BatteryCharging
                or IslandHudKind.BatteryDischarging
                or IslandHudKind.BatteryFull
                or IslandHudKind.WifiConnected
                or IslandHudKind.WifiDisconnected)
            {
                BroadcastSystemIfChanged(force: true);
            }
        };
        DownloadTracker.ActiveDownloadChanged += snap =>
        {
            if (_disposed) return;
            DynamicIsland.UpdateDownloadActivity(snap);
        };
        DownloadTracker.DownloadCompleted += (finalPath, fileName, totalBytes) =>
        {
            if (_disposed || _isFullscreen || !PinnedStore.Settings.IslandLiveDownloads) return;
            DynamicIsland.ShowDownloadCompletedHud(finalPath, fileName, totalBytes);
        };
        IslandTimer.TimerChanged += snap =>
        {
            if (_disposed) return;
            DynamicIsland.UpdateTimerActivity(snap);
            BroadcastDesktopTimerIfChanged(snap);
        };

        _statusPollTimer = new DispatcherTimer(DispatcherPriority.Background, dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(1800),
        };
        _statusPollTimer.Tick += (_, _) =>
        {
            if (_disposed) return;
            CheckFullscreenStateNow();

            if (DynamicIsland.IsExpanded)
            {
                MediaSession.RefreshTimelineOnly();
            }

            BroadcastSystemIfChanged();
        };

        _luminanceTimer = new DispatcherTimer(DispatcherPriority.Background, dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(1400),
        };
        _luminanceTimer.Tick += (_, _) =>
        {
            if (_disposed || _isFullscreen || PinnedStore.Settings.Theme != "adaptive") return;
            if (SampleLuminanceIfChanged())
            {
                BroadcastUiState();
            }
        };

        _dockHwndHideDelayTimer = new DispatcherTimer(DispatcherPriority.Normal, dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(210),
        };
        _dockHwndHideDelayTimer.Tick += (_, _) =>
        {
            _dockHwndHideDelayTimer.Stop();
            if (_dockHidden && !_disposed)
            {
                _setBottomDockVisibility?.Invoke(false);
            }
        };

        _intelliHideTimer = new DispatcherTimer(DispatcherPriority.Input, dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(100),
        };
        _intelliHideTimer.Tick += (_, _) =>
        {
            if (++_fullscreenTickCounter % 3 == 0)
            {
                CheckFullscreenStateNow();
            }
            TickIntelliHide();
        };

        _dockDragTimer = new DispatcherTimer(DispatcherPriority.Input, dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(16),
        };
        _dockDragTimer.Tick += (_, _) => TickDockExternalDrag();
    }

    public void RegisterBar(
        AppBarDockEdge edge,
        IntPtr hwnd,
        Action<string> postJson,
        Action refreshSurface,
        Action repositionBar,
        Action<bool> setFullscreenHidden,
        Action<bool> setVisibility,
        Action<bool> setAppBarReserve,
        Action<bool, bool> applyInvertedEdge,
        Action<double?> setCustomWidth,
        Func<Win32Native.RECT> boundsProvider,
        Func<double> anchorEdgeDipProvider,
        Func<double> windowLeftDipProvider)
    {
        _surfaceRefreshers.Add(refreshSurface);
        _barRepositioners.Add(repositionBar);
        _fullscreenHandlers.Add(setFullscreenHidden);

        if (edge == AppBarDockEdge.Top)
        {
            _topBarHwnd = hwnd;
            _topBarPost = postJson;
            _applyStatusBarEdge = applyInvertedEdge;
            _topBoundsProvider = boundsProvider;
            _topBarBottomDipProvider = anchorEdgeDipProvider;
            _topBarLeftDipProvider = windowLeftDipProvider;
        }
        else
        {
            _dockPost = postJson;
            _applyDockEdge = applyInvertedEdge;
            _setDockCustomWidth = setCustomWidth;
            _setBottomDockVisibility = setVisibility;
            _setBottomDockAppBarReserve = setAppBarReserve;
            _bottomBoundsProvider = boundsProvider;
            _bottomBarTopDipProvider = anchorEdgeDipProvider;
            _dockLeftDipProvider = windowLeftDipProvider;
        }
    }

    public void RegisterDesktopSurface(
        Action<string> postJson,
        Action reposition,
        Action<IReadOnlyList<string>> beginDragTrack,
        Action stopDragTrack,
        Action<IReadOnlyList<string>> executeNativeDrag)
    {
        _desktopPost = postJson;
        _beginDesktopDragTrack = beginDragTrack;
        _stopDesktopDragTrack = stopDragTrack;
        _executeDesktopNativeDrag = executeNativeDrag;
        _surfaceRefreshers.Add(reposition);
    }

    public void StartTracking()
    {
        Monitors.Start();
        TaskbarGuard.HideTaskbar();
        DesktopGuard.HideNativeDesktopIcons();
        DynamicIsland.SetInverted(PinnedStore.Settings.InvertedLayout);
        DynamicIsland.ShowAnchored();
        WindowTracker.Start();
        UpdateDockWindowWidth();
        DesktopItems.Start();
        _ = MediaSession.StartAsync();
        IslandEvents.Start();
        DownloadTracker.Start(PinnedStore.Settings.IslandLiveDownloads);
        if (PinnedStore.Settings.WidgetPhotoPaths is { Count: > 0 })
        {
            _ = RefreshWidgetPhotosAsync();
        }
        _statusPollTimer.Start();
        _luminanceTimer.Start();
        _intelliHideTimer.Start();
        SampleLuminanceNow();
        TickIntelliHide(forceOverlapRefresh: true);
        SendFullState(ShellSurface.TopBar);
        SendFullState(ShellSurface.Dock);
        SendFullState(ShellSurface.Desktop);
    }

    public void CheckFullscreenStateNow()
    {
        if (_disposed) return;
        bool nowFs = SystemStatus.IsForegroundFullscreen();
        if (nowFs == _isFullscreen && nowFs == _wasFullscreen) return;

        _isFullscreen = nowFs;
        _wasFullscreen = nowFs;
        ShellLogger.Info($"Fullscreen state changed -> {_isFullscreen}");

        foreach (var handler in _fullscreenHandlers) handler(_isFullscreen);
        if (_isFullscreen)
        {
            TooltipHud.HideImmediate();
            DockPreview.HideImmediate();
            FlyoutMenu.Hide();
            StatusFlyout.CloseFlyout();
            DynamicIsland.SetFullscreenHidden(true);
        }
        else
        {
            DynamicIsland.SetFullscreenHidden(false);
            DynamicIsland.EnsureTopmostWithoutActivating();
            TickIntelliHide(forceOverlapRefresh: true);
        }
    }

    private void TickIntelliHide(bool forceOverlapRefresh = false)
    {
        if (_disposed || _isFullscreen || _bottomBoundsProvider == null) return;

        string dockMode = PinnedStore.Settings.DockMode ?? "intellihide";
        if (dockMode == "always")
        {
            _pendingHideSinceUtc = null;
            SetDockHidden(false);
            return;
        }

        var screen = Monitors.ResolveTargetMonitor().Bounds;
        var dockRc = _bottomBoundsProvider();
        bool dockAtTop = PinnedStore.Settings.InvertedLayout;

        bool hasCursor = Win32Native.GetCursorPos(out var pt);
        bool hasDockBand = dockRc.Right > dockRc.Left;
        int triggerLeft = hasDockBand ? Math.Max(screen.Left + 140, dockRc.Left - 16) : (screen.Left + screen.Width / 4);
        int triggerRight = hasDockBand ? Math.Min(screen.Right - 140, dockRc.Right + 16) : (screen.Right - screen.Width / 4);
        bool cursorInDockBandX = hasCursor && pt.X >= triggerLeft && pt.X <= triggerRight;

        // Only trigger reveal inside the centered dock horizontal band so top-right Close (X) and top-left tabs are NEVER blocked
        bool cursorAtDockEdge = cursorInDockBandX && (dockAtTop
            ? pt.Y <= screen.Top + 2
            : pt.Y >= screen.Bottom - 3);
        bool cursorInsideRevealedDock = !_dockHidden && cursorInDockBandX && (dockAtTop
            ? (pt.Y >= screen.Top && pt.Y <= dockRc.Bottom + 8)
            : (pt.Y >= dockRc.Top - 8 && pt.Y <= screen.Bottom));

        bool wantReveal;
        if (_isDockDragging
            || FlyoutMenu.IsVisible
            || cursorAtDockEdge
            || cursorInsideRevealedDock
            || (hasCursor && (TooltipHud.IsKeepingDockOpen(pt) || DockPreview.IsKeepingDockOpen(pt))))
        {
            wantReveal = true;
        }
        else if (dockMode == "intellihide")
        {
            if (forceOverlapRefresh || (DateTime.UtcNow - _lastOverlapCheckUtc).TotalMilliseconds >= 500)
            {
                _lastOverlapCheckUtc = DateTime.UtcNow;
                _cachedWindowOverlapsDock = IsAnyWindowOverlappingDock(dockRc, screen, dockAtTop);
            }
            wantReveal = !_cachedWindowOverlapsDock;
        }
        else
        {
            // "autohide" mode: only reveal on bottom edge hover
            wantReveal = false;
        }

        if (wantReveal)
        {
            _pendingHideSinceUtc = null;
            SetDockHidden(false);
            return;
        }

        if (_dockHidden) return;

        if (_pendingHideSinceUtc == null)
        {
            _pendingHideSinceUtc = DateTime.UtcNow;
            return;
        }

        if ((DateTime.UtcNow - _pendingHideSinceUtc.Value).TotalMilliseconds >= 260)
        {
            _pendingHideSinceUtc = null;
            SetDockHidden(true);
        }
    }

    private void SetDockHidden(bool hidden)
    {
        if (_dockHidden == hidden) return;
        _dockHidden = hidden;

        if (hidden)
        {
            TooltipHud.HideImmediate();
            DockPreview.HideImmediate();
            BroadcastUiState();
            _dockHwndHideDelayTimer.Stop();
            _dockHwndHideDelayTimer.Start();
        }
        else
        {
            _dockHwndHideDelayTimer.Stop();
            _setBottomDockVisibility?.Invoke(true);
            BroadcastUiState();
        }
    }

    private bool IsAnyWindowOverlappingDock(Win32Native.RECT dockRc, System.Drawing.Rectangle screenBounds, bool dockAtTop)
    {
        uint ownPid = (uint)Environment.ProcessId;
        bool overlaps = false;

        Win32Native.EnumWindows((hwnd, _) =>
        {
            if (!Win32Native.IsWindowVisible(hwnd) || Win32Native.IsIconic(hwnd)) return true;

            Win32Native.GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == 0 || pid == ownPid) return true;

            long exStyle = Win32Native.GetWindowLongPtr(hwnd, Win32Native.GWL_EXSTYLE).ToInt64();
            if ((exStyle & Win32Native.WS_EX_TOOLWINDOW) != 0) return true;

            if (Win32Native.DwmGetWindowAttribute(hwnd, Win32Native.DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0
                && cloaked != 0)
            {
                return true;
            }

            var cls = new System.Text.StringBuilder(64);
            Win32Native.GetClassName(hwnd, cls, cls.Capacity);
            string className = cls.ToString();
            if (className is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd"
                or "Windows.UI.Core.CoreWindow" or "ForegroundStaging")
            {
                return true;
            }

            if (Win32Native.DwmGetWindowAttribute(
                hwnd,
                Win32Native.DWMWA_EXTENDED_FRAME_BOUNDS,
                out Win32Native.RECT ext,
                System.Runtime.InteropServices.Marshal.SizeOf<Win32Native.RECT>()) != 0)
            {
                if (!Win32Native.GetWindowRect(hwnd, out ext)) return true;
            }

            if ((ext.Right - ext.Left) <= 2 || (ext.Bottom - ext.Top) <= 2) return true;

            // Check intersection with HarmonyShell's target monitor + vertical reach into dock zone
            bool onTargetMonitor = ext.Right > screenBounds.Left + 8
                && ext.Left < screenBounds.Right - 8
                && ext.Bottom > screenBounds.Top + 8
                && ext.Top < screenBounds.Bottom - 8;
            bool reachesDock = dockAtTop ? (ext.Top < dockRc.Bottom - 4) : (ext.Bottom > dockRc.Top + 4);
            if (onTargetMonitor && (Win32Native.IsZoomed(hwnd) || reachesDock))
            {
                overlaps = true;
                return false;
            }

            return true;
        }, IntPtr.Zero);

        return overlaps;
    }

    public void SampleLuminanceNow()
    {
        if (PinnedStore.Settings.Theme != "adaptive") return;
        if (_topBoundsProvider != null) TopLuminance.Sample(_topBoundsProvider());
        if (!_dockHidden && _bottomBoundsProvider != null) BottomLuminance.Sample(_bottomBoundsProvider());
    }

    private bool SampleLuminanceIfChanged()
    {
        bool changed = false;
        if (_topBoundsProvider != null && !StatusFlyout.IsVisible && !FlyoutMenu.IsVisible)
        {
            changed |= TopLuminance.Sample(_topBoundsProvider());
        }
        if (!_dockHidden && _bottomBoundsProvider != null) changed |= BottomLuminance.Sample(_bottomBoundsProvider());
        return changed;
    }

    public Win32Native.RECT GetStatusBarPhysicalBounds() => _topBoundsProvider?.Invoke() ?? default;

    public bool IsPointInsideStatusBar(Win32Native.POINT pt)
    {
        if (_topBoundsProvider == null) return false;
        var rc = _topBoundsProvider();
        if (rc.Right <= rc.Left || rc.Bottom <= rc.Top) return false;
        return pt.X >= rc.Left - 2 && pt.X <= rc.Right + 2
            && pt.Y >= rc.Top - 2 && pt.Y <= rc.Bottom + 2;
    }

    public void KeepStatusBarOnTop()
    {
        if (_topBarHwnd == IntPtr.Zero || _isFullscreen) return;
        Win32Native.SetWindowPos(
            _topBarHwnd,
            Win32Native.HWND_TOPMOST,
            0,
            0,
            0,
            0,
            Win32Native.SWP_NOMOVE | Win32Native.SWP_NOSIZE | Win32Native.SWP_NOACTIVATE);
        EnsureDynamicIslandAboveStatusBar();
    }

    public void EnsureDynamicIslandAboveStatusBar()
    {
        if (_disposed || _isFullscreen) return;
        if (DynamicIsland.IsVisible)
        {
            DynamicIsland.EnsureTopmostWithoutActivating();
        }
    }

    public void ApplySurfaceToWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        switch (PinnedStore.Settings.Theme)
        {
            case "dark":
                Win32Native.SetTransparentSurface(hwnd, acrylic: true, DarkAcrylicAbgr);
                break;
            case "light":
                Win32Native.SetTransparentSurface(hwnd, acrylic: true, LightAcrylicAbgr);
                break;
            case "scrim":
            case "adaptive":
            default:
                Win32Native.SetTransparentSurface(hwnd, acrylic: false, 0);
                break;
        }
    }

    private AdaptiveZonesDto BuildBotZones()
    {
        var botLum = BottomLuminance.Current;
        return new AdaptiveZonesDto
        {
            Left = botLum.LeftLightBackdrop ? "light" : "dark",
            Center = botLum.CenterLightBackdrop ? "light" : "dark",
            Right = botLum.RightLightBackdrop ? "light" : "dark",
        };
    }

    private AdaptiveZonesDto BuildTopZones()
    {
        var topLum = TopLuminance.Current;
        return new AdaptiveZonesDto
        {
            Left = topLum.LeftLightBackdrop ? "light" : "dark",
            Center = topLum.CenterLightBackdrop ? "light" : "dark",
            Right = topLum.RightLightBackdrop ? "light" : "dark",
        };
    }

    /// <summary>
    /// Sends the initial full state tailored strictly to the requesting surface (zero cross-surface icon bloat).
    /// </summary>
    public void SendFullState(ShellSurface surface)
    {
        if (_disposed) return;

        switch (surface)
        {
            case ShellSurface.TopBar:
                if (_topBarPost == null) return;
                _topBarPost(SerializePatch(new HarmonyShellStateDto
                {
                    IsNativeHost = true,
                    ActiveApp = WindowTracker.CurrentActiveApp,
                    System = SystemStatus.ReadStatus(WindowTracker.LastExternalForegroundWindow, TaskbarGuard.IsTaskbarHidden),
                    Settings = PinnedStore.Settings,
                    TopAdaptiveZones = BuildTopZones(),
                    IslandExpanded = DynamicIsland.IsExpanded,
                    Locale = Loc.GetUiBundle(),
                }));
                break;

            case ShellSurface.Dock:
                if (_dockPost == null) return;
                _dockPost(SerializePatch(new HarmonyShellStateDto
                {
                    IsNativeHost = true,
                    Apps = WindowTracker.CurrentApps.ToList(),
                    Settings = PinnedStore.Settings,
                    AdaptiveZones = BuildBotZones(),
                    DockHidden = _dockHidden,
                    Locale = Loc.GetUiBundle(),
                }));
                break;

            case ShellSurface.Desktop:
                if (_desktopPost == null) return;
                _desktopPost(SerializePatch(new HarmonyShellStateDto
                {
                    IsNativeHost = true,
                    DesktopItems = DesktopItems.CurrentItems.ToList(),
                    System = SystemStatus.ReadStatus(
                        WindowTracker.LastExternalForegroundWindow,
                        TaskbarGuard.IsTaskbarHidden,
                        includeNetworkSpeed: IsWidgetActive("network-speed"),
                        includeDrives: IsWidgetActive("storage")),
                    Settings = PinnedStore.Settings,
                    Locale = Loc.GetUiBundle(),
                    Timer = BuildTimerDto(IslandTimer.Current),
                    Media = IsWidgetActive("now-playing") ? MediaSession.Current : null,
                    WidgetPhotoDataUrls = _cachedWidgetPhotoDataUrls.ToList(),
                }));
                break;
        }
    }

    private void UpdateDockWindowWidth()
    {
        if (_setDockCustomWidth == null) return;
        var apps = WindowTracker.CurrentApps;
        int pinned = 0;
        int runningOnly = 0;
        foreach (var a in apps)
        {
            if (a.Pinned) pinned++;
            else if (a.Running) runningOnly++;
        }

        // 1 Start button + pinned + running-only icons, 49 DIP per slot (40px icon + 9px gap) + separator + edge glow padding
        int totalIcons = 1 + pinned + runningOnly;
        double dipWidth = totalIcons * 49.0 + (runningOnly > 0 ? 16.0 : 0.0) + 34.0;
        _setDockCustomWidth(dipWidth);
    }

    private void BroadcastApps()
    {
        if (_disposed) return;
        UpdateDockWindowWidth();
        if (_dockPost != null)
        {
            _dockPost(SerializePatch(new HarmonyShellStateDto
            {
                Apps = WindowTracker.CurrentApps.ToList(),
                ActiveApp = WindowTracker.CurrentActiveApp,
            }));
        }
        if (_topBarPost != null)
        {
            _topBarPost(SerializePatch(new HarmonyShellStateDto
            {
                ActiveApp = WindowTracker.CurrentActiveApp,
            }));
        }
    }

    private void BroadcastDesktopItems()
    {
        if (_disposed || _desktopPost == null) return;
        _desktopPost(SerializePatch(new HarmonyShellStateDto
        {
            DesktopItems = DesktopItems.CurrentItems.ToList(),
        }));
    }

    public void BroadcastSystemIfChanged(bool force = false)
    {
        if (_disposed || (_topBarPost == null && _desktopPost == null)) return;

        var sys = SystemStatus.ReadStatus(
            WindowTracker.LastExternalForegroundWindow,
            TaskbarGuard.IsTaskbarHidden,
            includeNetworkSpeed: IsWidgetActive("network-speed"),
            includeDrives: IsWidgetActive("storage"));

        IslandEvents.CheckBatterySnapshot(sys.HasBattery, sys.BatteryPercent, sys.BatteryCharging);

        string json = SerializePatch(new HarmonyShellStateDto { System = sys });
        if (!force && string.Equals(json, _lastSystemJson, StringComparison.Ordinal))
        {
            return;
        }
        _lastSystemJson = json;

        _topBarPost?.Invoke(json);
        if (PinnedStore.Settings.ShowDesktopWidgets)
        {
            _desktopPost?.Invoke(json);
        }
    }

    private void BroadcastUiState()
    {
        if (_disposed) return;
        string json = SerializePatch(new HarmonyShellStateDto
        {
            Settings = PinnedStore.Settings,
            AdaptiveZones = BuildBotZones(),
            TopAdaptiveZones = BuildTopZones(),
            DockHidden = _dockHidden,
            IslandExpanded = DynamicIsland.IsExpanded,
        });
        _topBarPost?.Invoke(json);
        _dockPost?.Invoke(json);
        _desktopPost?.Invoke(json);
    }

    private static string SerializePatch(HarmonyShellStateDto patch) =>
        JsonSerializer.Serialize(new { type = "shell:state", payload = patch }, PatchJsonOptions);

    public void HandleBridgeMessage(string rawJson, IReadOnlyList<string>? droppedFilePaths = null)
    {
        try
        {
            var msg = JsonSerializer.Deserialize<IncomingBridgeMessage>(rawJson);
            if (msg == null || string.IsNullOrWhiteSpace(msg.Type)) return;

            bool fromStatusBar = msg.FromTop ?? false;
            bool inverted = PinnedStore.Settings.InvertedLayout;
            bool placeBelow = fromStatusBar ? !inverted : inverted;
            bool isDarkPopup = ResolvePopupDarkTheme(fromStatusBar);
            double edgeY = fromStatusBar ? GetTopBarBottomDip() : GetBottomBarTopDip();
            double xOffset = fromStatusBar ? GetStatusBarLeftDip() : GetDockLeftDip();

            switch (msg.Type)
            {
                case "shell:ready":
                    SampleLuminanceNow();
                    switch (msg.Payload)
                    {
                        case "topbar": SendFullState(ShellSurface.TopBar); break;
                        case "dock": SendFullState(ShellSurface.Dock); break;
                        case "desktop": SendFullState(ShellSurface.Desktop); break;
                        default:
                            SendFullState(ShellSurface.TopBar);
                            SendFullState(ShellSurface.Dock);
                            SendFullState(ShellSurface.Desktop);
                            break;
                    }
                    break;

                case "dock:activate":
                    if (!string.IsNullOrEmpty(msg.AppId))
                    {
                        NativeFlyouts.ClearPendingStartDismiss();
                        TooltipHud.HideImmediate();
                        DockPreview.HideImmediate();
                        WindowTracker.ActivateApp(msg.AppId);
                    }
                    break;

                case "dock:close":
                    if (!string.IsNullOrEmpty(msg.AppId)) WindowTracker.CloseApp(msg.AppId);
                    break;

                case "dock:togglePin":
                    if (!string.IsNullOrEmpty(msg.AppId)) WindowTracker.TogglePin(msg.AppId);
                    break;

                case "dock:reorderPinned":
                    if (msg.OrderedIds is { Count: > 0 })
                    {
                        WindowTracker.ReorderPinnedApps(msg.OrderedIds);
                    }
                    break;

                case "dock:pinAt":
                    if (!string.IsNullOrEmpty(msg.AppId) && msg.TargetIndex.HasValue)
                    {
                        WindowTracker.PinAppAt(msg.AppId, msg.TargetIndex.Value);
                    }
                    break;

                case "dock:dragStart":
                    StartDockDragTracking();
                    break;

                case "dock:dragEnd":
                    StopDockDragTracking();
                    break;

                case "system:setVolume":
                    if (msg.Volume.HasValue)
                    {
                        SystemStatus.SetVolume(msg.Volume.Value);
                        BroadcastSystemIfChanged(force: true);
                    }
                    break;

                case "system:toggleMute":
                    SystemStatus.ToggleMute();
                    BroadcastSystemIfChanged(force: true);
                    break;

                case "system:cycleKeyboardLayout":
                    SystemStatus.CycleKeyboardLayout(WindowTracker.LastExternalForegroundWindow);
                    _dispatcher.InvokeAsync(async () =>
                    {
                        await Task.Delay(120);
                        BroadcastSystemIfChanged(force: true);
                    });
                    break;

                case "system:toggleWifi":
                    OpenStatusFlyout(StatusFlyoutMode.Wifi, msg.X.HasValue ? msg.X.Value + xOffset : null, fromStatusBar);
                    break;

                case "action:control-center":
                    OpenStatusFlyout(StatusFlyoutMode.ControlCenter, msg.X.HasValue ? msg.X.Value + xOffset : null, fromStatusBar);
                    break;

                case "action:tray-item":
                    {
                        StatusFlyoutMode mode = msg.Payload switch
                        {
                            "wifi" => StatusFlyoutMode.Wifi,
                            "battery" => StatusFlyoutMode.Battery,
                            "volume" => StatusFlyoutMode.Volume,
                            _ => StatusFlyoutMode.ControlCenter,
                        };
                        OpenStatusFlyout(mode, msg.X.HasValue ? msg.X.Value + xOffset : null, fromStatusBar);
                    }
                    break;

                case "action:start":
                case "action:app-drawer":
                    StatusFlyout.CloseFlyout();
                    OpenNativeWindowsFlyout(NativeWindowsFlyoutKind.StartMenu);
                    break;

                case "action:search":
                    OpenStatusFlyout(StatusFlyoutMode.Search, msg.X.HasValue ? msg.X.Value + xOffset : null, fromStatusBar);
                    break;

                case "action:screenshot":
                    TooltipHud.HideImmediate();
                    DockPreview.HideImmediate();
                    FlyoutMenu.Hide();
                    StatusFlyout.CloseFlyout();
                    _dispatcher.InvokeAsync(async () =>
                    {
                        await Task.Delay(65);
                        Win32Native.SendKeyCombo(Win32Native.VK_LWIN, Win32Native.VK_LSHIFT, Win32Native.VK_S);
                    });
                    break;

                case "action:projection":
                    StatusFlyout.CloseFlyout();
                    Win32Native.SendKeyCombo(Win32Native.VK_LWIN, Win32Native.VK_P);
                    break;

                case "action:calendar":
                    OpenStatusFlyout(StatusFlyoutMode.Calendar, msg.X.HasValue ? msg.X.Value + xOffset : null, fromStatusBar);
                    break;

                case "action:system-tray":
                    OpenStatusFlyout(StatusFlyoutMode.SystemTray, msg.X.HasValue ? msg.X.Value + xOffset : null, fromStatusBar);
                    break;

                case "action:widget-gallery":
                    TooltipHud.HideImmediate();
                    DockPreview.HideImmediate();
                    FlyoutMenu.Hide();
                    StatusFlyout.CloseFlyout();
                    OpenWidgetGallery();
                    break;

                case "action:celia":
                    OpenShellQuickMenu(
                        msg.X.HasValue ? (msg.X.Value + xOffset) : (Monitors.ResolveTargetMonitor().DipRight - 40),
                        fromStatusBar);
                    break;

                case "media:playPause":
                    _ = MediaSession.TogglePlayPauseAsync();
                    break;

                case "media:next":
                    _ = MediaSession.SkipNextAsync();
                    break;

                case "media:previous":
                    _ = MediaSession.SkipPreviousAsync();
                    break;

                case "desktop:open":
                    if (!string.IsNullOrEmpty(msg.Path)) DesktopItems.OpenItem(msg.Path);
                    break;

                case "desktop:requestContextMenu":
                    {
                        string? targetPath = msg.Path;
                        double x = msg.X ?? 120;
                        double y = msg.Y ?? 120;
                        bool showIcons = PinnedStore.Settings.ShowDesktopIcons;
                        bool showWidgets = PinnedStore.Settings.ShowDesktopWidgets;
                        bool invertedLayout = PinnedStore.Settings.InvertedLayout;
                        _dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() =>
                        {
                            ShellMenuSessionDto? menuDto;
                            if (!string.IsNullOrEmpty(targetPath))
                            {
                                bool canPin = PinnedStore.CanPinFilePath(targetPath);
                                bool isPinned = canPin && PinnedStore.IsFilePathPinned(targetPath);
                                menuDto = ShellContextMenu.BuildMenuForDesktopItem(targetPath, x, y, canPin, isPinned);
                            }
                            else
                            {
                                menuDto = ShellContextMenu.BuildMenuForDesktopBackground(showIcons, showWidgets, invertedLayout, x, y);
                            }

                            if (menuDto != null)
                            {
                                string payloadJson = JsonSerializer.Serialize(new
                                {
                                    type = "desktop:menuData",
                                    payload = menuDto,
                                }, PatchJsonOptions);
                                _desktopPost?.Invoke(payloadJson);
                            }
                        }));
                    }
                    break;

                case "desktop:expandSubmenu":
                    if (msg.SessionId.HasValue && !string.IsNullOrEmpty(msg.SubmenuKey))
                    {
                        int sid = msg.SessionId.Value;
                        string key = msg.SubmenuKey;
                        _dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() =>
                        {
                            var children = ShellContextMenu.ExpandSubmenu(sid, key);
                            string payloadJson = JsonSerializer.Serialize(new
                            {
                                type = "desktop:submenuData",
                                sessionId = sid,
                                submenuKey = key,
                                items = children,
                            }, PatchJsonOptions);
                            _desktopPost?.Invoke(payloadJson);
                        }));
                    }
                    break;

                case "desktop:invokeMenuCommand":
                    if (msg.SessionId.HasValue && msg.CmdId.HasValue)
                    {
                        int sid = msg.SessionId.Value;
                        int cmdId = msg.CmdId.Value;
                        _dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() =>
                        {
                            ShellContextMenu.InvokeCommand(sid, cmdId);
                        }));
                    }
                    break;

                case "desktop:closeMenu":
                    if (msg.SessionId.HasValue)
                    {
                        int sid = msg.SessionId.Value;
                        _dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() =>
                        {
                            ShellContextMenu.CloseSession(sid);
                        }));
                    }
                    break;

                case "desktop:reveal":
                    if (!string.IsNullOrEmpty(msg.Path)) DesktopItems.RevealInExplorer(msg.Path);
                    break;

                case "desktop:rename":
                    if (!string.IsNullOrEmpty(msg.Path) && !string.IsNullOrEmpty(msg.NewName))
                    {
                        DesktopItems.RenameItem(msg.Path, msg.NewName);
                    }
                    break;

                case "desktop:recycle":
                    if (!string.IsNullOrEmpty(msg.Path)) DesktopItems.MoveToRecycleBin(msg.Path);
                    break;

                case "desktop:emptyRecycleBin":
                    DesktopItems.EmptyRecycleBin();
                    break;

                case "desktop:newFolder":
                    DesktopItems.CreateNewFolder();
                    break;

                case "desktop:move":
                    if (!string.IsNullOrEmpty(msg.Path) && msg.Col.HasValue && msg.Row.HasValue)
                    {
                        DesktopItems.UpdatePosition(msg.Path, msg.Col.Value, msg.Row.Value, msg.MaxCols, msg.MaxRows);
                    }
                    break;

                case "desktop:moveBatch":
                    if (msg.Moves is { Count: > 0 })
                    {
                        DesktopItems.UpdatePositionsBatch(msg.Moves, msg.MaxCols, msg.MaxRows);
                    }
                    break;

                case "desktop:externalDrop":
                    if (droppedFilePaths is { Count: > 0 })
                    {
                        DesktopItems.HandleExternalFileDrop(
                            droppedFilePaths,
                            msg.Col ?? 0,
                            msg.Row ?? 0,
                            msg.MaxCols,
                            msg.MaxRows,
                            msg.TargetFolderPath,
                            msg.CtrlKey ?? false,
                            msg.ShiftKey ?? false,
                            msg.AltKey ?? false);
                    }
                    break;

                case "desktop:dropIntoTarget":
                    if (msg.SourcePaths is { Count: > 0 } && !string.IsNullOrWhiteSpace(msg.TargetFolderPath))
                    {
                        DesktopItems.HandleExternalFileDrop(
                            msg.SourcePaths,
                            0,
                            0,
                            null,
                            null,
                            msg.TargetFolderPath,
                            msg.CtrlKey ?? false,
                            msg.ShiftKey ?? false,
                            msg.AltKey ?? false);
                    }
                    break;

                case "desktop:dragStart":
                    if (msg.SourcePaths is { Count: > 0 })
                    {
                        _beginDesktopDragTrack?.Invoke(msg.SourcePaths);
                    }
                    break;

                case "desktop:dragEnd":
                    _stopDesktopDragTrack?.Invoke();
                    break;

                case "desktop:beginNativeDrag":
                    if (msg.SourcePaths is { Count: > 0 })
                    {
                        var paths = msg.SourcePaths;
                        _dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
                        {
                            _executeDesktopNativeDrag?.Invoke(paths);
                        }));
                    }
                    break;

                case "desktop:gridMetrics":
                    if (msg.MaxCols.HasValue && msg.MaxRows.HasValue)
                    {
                        DesktopItems.UpdateGridMetrics(msg.MaxCols.Value, msg.MaxRows.Value);
                    }
                    break;

                case "desktop:sort":
                    DesktopItems.SortDesktop(msg.Payload ?? "name");
                    break;

                case "desktop:refresh":
                    RefreshDesktopFull();
                    break;

                case "desktop:wallpaperSettings":
                    LaunchShellUri("ms-settings:personalization-background");
                    break;

                case "desktop:toggleIcons":
                    PinnedStore.Settings.ShowDesktopIcons = !PinnedStore.Settings.ShowDesktopIcons;
                    PinnedStore.SaveSettings();
                    BroadcastUiState();
                    break;

                case "desktop:toggleWidgets":
                    PinnedStore.Settings.ShowDesktopWidgets = !PinnedStore.Settings.ShowDesktopWidgets;
                    PinnedStore.SaveSettings();
                    BroadcastUiState();
                    break;

                case "widget:move":
                    if (!string.IsNullOrWhiteSpace(msg.WidgetId) && msg.X.HasValue && msg.Y.HasValue)
                    {
                        PinnedStore.Settings.WidgetPositions ??= new();
                        PinnedStore.Settings.WidgetPositions[msg.WidgetId] = new WidgetPositionDto
                        {
                            X = Math.Round(msg.X.Value),
                            Y = Math.Round(msg.Y.Value),
                        };
                        PinnedStore.SaveSettings();
                        _desktopPost?.Invoke(SerializePatch(new HarmonyShellStateDto { Settings = PinnedStore.Settings }));
                    }
                    break;

                case "widget:resetPositions":
                    ResetWidgetPositions();
                    break;

                case "widget:toggleClockStyle":
                    UpdateWidgetSettings(s =>
                    {
                        s.ClockStyle = string.Equals(s.ClockStyle, "analog", StringComparison.OrdinalIgnoreCase)
                            ? "flip"
                            : "analog";
                    });
                    break;

                case "widget:hide":
                    if (!string.IsNullOrWhiteSpace(msg.WidgetId))
                    {
                        HideIndividualWidget(msg.WidgetId);
                    }
                    break;

                case "widget:toggle":
                    if (!string.IsNullOrWhiteSpace(msg.WidgetId))
                    {
                        ToggleWidgetActive(msg.WidgetId);
                    }
                    break;

                case "widget:openGallery":
                    OpenWidgetGallery();
                    break;

                case "system:lockScreen":
                    Win32Native.LockWorkStation();
                    break;

                case "system:openSettings":
                    _dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() => OpenSettingsWindow(0)));
                    break;

                case "system:openPath":
                    if (!string.IsNullOrWhiteSpace(msg.Path))
                    {
                        DesktopItems.OpenItem(msg.Path);
                    }
                    break;

                case "widget:pickPhoto":
                    _dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(PickWidgetPhotos));
                    break;

                case "widget:pickPhotoFolder":
                    _dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(PickWidgetPhotoFolder));
                    break;

                case "widget:clearPhotos":
                    ClearWidgetPhotos();
                    break;

                case "timer:start":
                    IslandTimer.Start(TimeSpan.FromMinutes(Math.Clamp(msg.Minutes ?? 5, 1, 180)));
                    break;

                case "timer:togglePause":
                    IslandTimer.TogglePause();
                    break;

                case "timer:addMinutes":
                    IslandTimer.AddMinutes(msg.Minutes ?? 1);
                    break;

                case "timer:cancel":
                    IslandTimer.Cancel();
                    break;

                case "timer:dismiss":
                    IslandTimer.DismissFinishedAlert();
                    break;

                case "island:expand":
                    if (MediaSession.Current.HasMedia)
                    {
                        TooltipHud.HideImmediate();
                        DockPreview.HideImmediate();
                        MediaSession.RefreshTimelineOnly();
                        DynamicIsland.UpdateMedia(MediaSession.Current, MediaSession.CurrentThumbnailPngBytes);
                        DynamicIsland.Expand();
                    }
                    break;

                case "island:collapse":
                    DynamicIsland.Collapse();
                    break;

                case "topbar:openMenu":
                    if (!string.IsNullOrEmpty(msg.Menu))
                    {
                        OpenTopMenu(msg.Menu, (msg.X ?? 24) + GetStatusBarLeftDip());
                    }
                    break;

                case "ui:hoverTooltip":
                    if (msg.X.HasValue)
                    {
                        double screenAnchorX = msg.X.Value + xOffset;
                        if (!fromStatusBar && !string.IsNullOrEmpty(msg.AppId))
                        {
                            var (appName, windows) = WindowTracker.GetAppWindows(msg.AppId);
                            if (windows.Count > 0)
                            {
                                TooltipHud.HideImmediate();
                                string title = !string.IsNullOrWhiteSpace(appName) ? appName : (msg.Label ?? string.Empty);
                                DockPreview.ShowRunningAppPreviews(title, windows, screenAnchorX, edgeY, isDarkPopup, placeBelow: placeBelow);
                                break;
                            }
                        }

                        DockPreview.HideImmediate();
                        if (!string.IsNullOrWhiteSpace(msg.Label))
                        {
                            TooltipHud.ShowAppTooltip(msg.Label, screenAnchorX, edgeY, isDarkPopup, placeBelow: placeBelow);
                        }
                    }
                    break;

                case "ui:hideTooltip":
                    TooltipHud.RequestDelayedHide();
                    DockPreview.RequestDelayedHide();
                    break;

                case "ui:volumeHud":
                    if (msg.Volume.HasValue && msg.X.HasValue)
                    {
                        DockPreview.HideImmediate();
                        TooltipHud.ShowVolumeHud(msg.Volume.Value, msg.Muted ?? false, msg.X.Value + xOffset, edgeY, isDarkPopup, placeBelow: placeBelow);
                    }
                    break;

                case "ui:openDockMenu":
                    if (!string.IsNullOrEmpty(msg.AppId) && msg.X.HasValue)
                    {
                        OpenDockContextMenu(msg.AppId, msg.X.Value + GetDockLeftDip());
                    }
                    break;

                case "ui:openTrayMenu":
                    OpenShellQuickMenu(
                        msg.X.HasValue ? (msg.X.Value + xOffset) : (Monitors.ResolveTargetMonitor().DipRight - 180),
                        fromStatusBar);
                    break;
            }
        }
        catch (Exception ex)
        {
            ShellLogger.Error("HandleBridgeMessage error", ex);
        }
    }

    public void NotifyDockInteracted() => NativeFlyouts.NotifyDockInteracted();

    private void StartDockDragTracking()
    {
        if (_disposed) return;
        _isDockDragging = true;
        _lastExternalDockDragX = double.NaN;
        _dockDragTimer.Start();
    }

    private void StopDockDragTracking()
    {
        _isDockDragging = false;
        _lastExternalDockDragX = double.NaN;
        _dockDragTimer.Stop();
    }

    private void TickDockExternalDrag()
    {
        if (_disposed || !_isDockDragging)
        {
            StopDockDragTracking();
            return;
        }

        // If user released left mouse button anywhere on screen (even outside Dock HWND), commit immediately
        if ((Win32Native.GetAsyncKeyState(Win32Native.VK_LBUTTON) & 0x8000) == 0)
        {
            StopDockDragTracking();
            _dockPost?.Invoke("{\"type\":\"dock:externalDragEnd\"}");
            return;
        }

        if (!Win32Native.GetCursorPos(out var pt)) return;
        var dockRc = _bottomBoundsProvider?.Invoke() ?? default;
        if (dockRc.Right <= dockRc.Left || dockRc.Bottom <= dockRc.Top) return;

        // While cursor is outside the Dock HWND, keep feeding exact Dock-local DIP X at 60fps so the icon never freezes
        bool insideDock = pt.X >= dockRc.Left && pt.X <= dockRc.Right
            && pt.Y >= dockRc.Top && pt.Y <= dockRc.Bottom;
        if (insideDock)
        {
            _lastExternalDockDragX = double.NaN;
            return;
        }

        var mon = Monitors.ResolveTargetMonitor();
        double localDipX = (pt.X - dockRc.Left) / mon.DpiScaleX;
        if (double.IsNaN(_lastExternalDockDragX) || Math.Abs(localDipX - _lastExternalDockDragX) >= 0.5)
        {
            _lastExternalDockDragX = localDipX;
            string payload = JsonSerializer.Serialize(new { type = "dock:externalDragMove", x = localDipX });
            _dockPost?.Invoke(payload);
        }
    }

    private void OpenStatusFlyout(StatusFlyoutMode mode, double? anchorCenterDipX, bool fromStatusBar)
    {
        TooltipHud.HideImmediate();
        DockPreview.HideImmediate();
        FlyoutMenu.Hide();

        bool inverted = PinnedStore.Settings.InvertedLayout;
        bool openBelow = fromStatusBar ? !inverted : inverted;
        double edgeY = fromStatusBar ? GetTopBarBottomDip() : GetBottomBarTopDip();
        bool isDark = ResolvePopupDarkTheme(fromStatusBar);

        StatusFlyout.ToggleOrOpen(mode, anchorCenterDipX, edgeY, isDark, openBelow);
    }

    private void OpenNativeWindowsFlyout(NativeWindowsFlyoutKind kind)
    {
        TooltipHud.HideImmediate();
        DockPreview.HideImmediate();
        FlyoutMenu.Hide();
        StatusFlyout.CloseFlyout();

        var statusRc = _topBoundsProvider?.Invoke() ?? default;
        var dockRc = _bottomBoundsProvider?.Invoke() ?? default;
        NativeFlyouts.OpenAndPosition(kind, PinnedStore.Settings.InvertedLayout, MediaSession.Current.HasMedia, statusRc, dockRc);
    }

    private void OpenTopMenu(string menuId, double anchorLeftDipX)
    {
        TooltipHud.HideImmediate();
        DockPreview.HideImmediate();
        bool isDark = ResolvePopupDarkTheme(fromTop: true);
        double topY = GetTopBarBottomDip();

        switch (menuId)
        {
            case "system":
                OpenSystemMenu(anchorLeftDipX, topY, isDark);
                break;
            case "app":
                OpenActiveAppMenu(anchorLeftDipX, topY, isDark);
                break;
            case "window":
                OpenWindowMenu(anchorLeftDipX, topY, isDark);
                break;
            case "desktop":
                OpenDesktopMenu(anchorLeftDipX, topY, isDark);
                break;
            case "tools":
                OpenToolsMenu(anchorLeftDipX, topY, isDark);
                break;
        }
    }

    private void OpenSystemMenu(double x, double topY, bool isDark)
    {
        string themeLabel = GetThemeDisplayName();
        string iconLabel = GetIconStyleDisplayName();

        var actions = new List<FlyoutMenuAction>
        {
            new() { Label = "Bu Bilgisayar Hakkında", OnClick = () => LaunchShellUri("ms-settings:about") },
            new() { Label = "Windows Ayarları", Badge = "Win+I", OnClick = () => LaunchShellUri("ms-settings:") },
            new() { Label = "Görev Yöneticisi", OnClick = () => LaunchShellUri("taskmgr.exe") },
            new()
            {
                Label = "Arka Plan Modu",
                Badge = themeLabel,
                IsSeparatorBefore = true,
                OnClick = CycleThemeMode,
            },
            new()
            {
                Label = "Dock İkon Stili",
                Badge = iconLabel,
                OnClick = CycleIconStyle,
            },
            new()
            {
                Label = TaskbarGuard.IsTaskbarHidden ? "Windows Görev Çubuğunu Göster" : "Windows Görev Çubuğunu Gizle",
                OnClick = () =>
                {
                    TaskbarGuard.ToggleTaskbar();
                    BroadcastSystemIfChanged(force: true);
                },
            },
            new()
            {
                Label = "Ekranı Kilitle",
                Badge = "Win+L",
                IsSeparatorBefore = true,
                OnClick = () => Win32Native.LockWorkStation(),
            },
            new()
            {
                Label = "Uyku Modu",
                OnClick = () => Win32Native.SetSuspendState(false, false, false),
            },
            new()
            {
                Label = "HarmonyShell'den Çık",
                Badge = "Ctrl+Alt+Shift+R",
                IsDanger = true,
                IsSeparatorBefore = true,
                OnClick = _requestShutdown,
            },
        };

        FlyoutMenu.OpenMenu("HarmonyShell", "Windows", actions, x, topY, isDark, openBelow: true, alignLeft: true);
    }

    private void OpenActiveAppMenu(double x, double topY, bool isDark)
    {
        var active = WindowTracker.CurrentActiveApp;
        if (!active.HasActiveWindow)
        {
            var desktopActions = new List<FlyoutMenuAction>
            {
                new() { Label = "Dosya Gezgini'ni Aç", OnClick = () => LaunchShellUri("explorer.exe") },
                new() { Label = "Masaüstü Ayarları", OnClick = () => LaunchShellUri("ms-settings:personalization") },
                new() { Label = "Pencereleri Yenile", OnClick = () => WindowTracker.RefreshNow() },
            };
            FlyoutMenu.OpenMenu("Masaüstü", null, desktopActions, x, topY, isDark, openBelow: true, alignLeft: true);
            return;
        }

        var actions = new List<FlyoutMenuAction>
        {
            new()
            {
                Label = active.IsTopmost ? "Her Zaman Üstte: Açık" : "Her Zaman Üstte Tut",
                Badge = active.IsTopmost ? "✓" : null,
                OnClick = () => WindowTracker.ToggleActiveWindowTopmost(),
            },
            new()
            {
                Label = "Pencereyi Küçült",
                OnClick = () => WindowTracker.SnapActiveWindow("minimize"),
            },
            new()
            {
                Label = "Dosya Konumunu Aç",
                OnClick = () => WindowTracker.OpenActiveAppFolder(),
            },
            new()
            {
                Label = "Uygulamayı Kapat",
                IsDanger = true,
                IsSeparatorBefore = true,
                OnClick = () => WindowTracker.SnapActiveWindow("close"),
            },
        };

        FlyoutMenu.OpenMenu(active.Name, "Aktif", actions, x, topY, isDark, openBelow: true, alignLeft: true);
    }

    private void OpenWindowMenu(double x, double topY, bool isDark)
    {
        var active = WindowTracker.CurrentActiveApp;
        var actions = new List<FlyoutMenuAction>
        {
            new() { Label = "Sola Yasla", Badge = "Sol 1/2", OnClick = () => WindowTracker.SnapActiveWindow("left") },
            new() { Label = "Sağa Yasla", Badge = "Sağ 1/2", OnClick = () => WindowTracker.SnapActiveWindow("right") },
            new()
            {
                Label = active.IsMaximized ? "Önceki Boyuta Dön" : "Ekranı Kapla",
                OnClick = () => WindowTracker.SnapActiveWindow("maximize"),
            },
            new() { Label = "Ekranda Ortala", OnClick = () => WindowTracker.SnapActiveWindow("center") },
            new()
            {
                Label = "Pencereyi Küçült",
                IsSeparatorBefore = true,
                OnClick = () => WindowTracker.SnapActiveWindow("minimize"),
            },
            new()
            {
                Label = "Pencereyi Kapat",
                IsDanger = true,
                OnClick = () => WindowTracker.SnapActiveWindow("close"),
            },
        };

        FlyoutMenu.OpenMenu("Pencere Düzeni", active.HasActiveWindow ? active.Name : null, actions, x, topY, isDark, openBelow: true, alignLeft: true);
    }

    private void OpenDesktopMenu(double x, double topY, bool isDark)
    {
        var actions = new List<FlyoutMenuAction>
        {
            new() { Label = "Dosya Gezgini", Badge = "Win+E", OnClick = () => LaunchShellUri("explorer.exe") },
            new() { Label = "Masaüstünü Göster", Badge = "Win+D", OnClick = () => Win32Native.SendKeyCombo(Win32Native.VK_LWIN, Win32Native.VK_D) },
            new() { Label = "Sanal Masaüstleri", Badge = "Win+Tab", OnClick = () => Win32Native.SendKeyCombo(Win32Native.VK_LWIN, Win32Native.VK_TAB) },
            new()
            {
                Label = "Açık Pencereleri Yenile",
                IsSeparatorBefore = true,
                OnClick = () => WindowTracker.RefreshNow(),
            },
        };

        FlyoutMenu.OpenMenu("Masaüstü", null, actions, x, topY, isDark, openBelow: true, alignLeft: true);
    }

    private void OpenToolsMenu(double x, double topY, bool isDark)
    {
        var actions = new List<FlyoutMenuAction>
        {
            new() { Label = "Ekran Alıntısı", Badge = "Win+Shift+S", OnClick = () => Win32Native.SendKeyCombo(Win32Native.VK_LWIN, Win32Native.VK_LSHIFT, Win32Native.VK_S) },
            new() { Label = "Pano Geçmişi", Badge = "Win+V", OnClick = () => Win32Native.SendKeyCombo(Win32Native.VK_LWIN, Win32Native.VK_V) },
            new() { Label = "Ekran Yansıtma", Badge = "Win+P", OnClick = () => Win32Native.SendKeyCombo(Win32Native.VK_LWIN, Win32Native.VK_P) },
            new()
            {
                Label = "Terminal Aç",
                IsSeparatorBefore = true,
                OnClick = () =>
                {
                    try { LaunchShellUri("wt.exe"); }
                    catch { LaunchShellUri("powershell.exe"); }
                },
            },
            new() { Label = "Hızlı Ayarlar", Badge = "Panel", OnClick = () => OpenStatusFlyout(StatusFlyoutMode.ControlCenter, null, fromStatusBar: true) },
        };

        FlyoutMenu.OpenMenu("Araçlar", null, actions, x, topY, isDark, openBelow: true, alignLeft: true);
    }

    private void OpenDockContextMenu(string appId, double anchorDipX)
    {
        var app = WindowTracker.FindApp(appId);
        if (app == null) return;

        TooltipHud.HideImmediate();
        DockPreview.HideImmediate();
        StatusFlyout.CloseFlyout();
        bool isDark = ResolvePopupDarkTheme(fromTop: false);
        var actions = new List<FlyoutMenuAction>
        {
            new()
            {
                Label = !app.Running
                    ? Loc.T("dock.launchApp")
                    : app.Focused && !app.Minimized
                        ? Loc.T("dock.minimizeWindow")
                        : Loc.T("dock.bringToFront"),
                OnClick = () => WindowTracker.ActivateApp(app.Id),
            },
            new()
            {
                Label = app.Pinned ? Loc.T("dock.unpin") : Loc.T("dock.pin"),
                OnClick = () => WindowTracker.TogglePin(app.Id),
            },
        };

        if (app.Running)
        {
            actions.Add(new FlyoutMenuAction
            {
                Label = Loc.T("dock.closeWindow"),
                IsDanger = true,
                IsSeparatorBefore = true,
                OnClick = () => WindowTracker.CloseApp(app.Id),
            });
        }

        bool dockAtTop = PinnedStore.Settings.InvertedLayout;
        FlyoutMenu.OpenMenu(app.Name, app.Running ? Loc.T("common.open") : null, actions, anchorDipX, GetBottomBarTopDip(), isDark, openBelow: dockAtTop, alignLeft: false);
    }

    public void OpenShellQuickMenu(double anchorDipX, bool fromTop = true)
    {
        TooltipHud.HideImmediate();
        DockPreview.HideImmediate();
        StatusFlyout.CloseFlyout();
        bool isDark = ResolvePopupDarkTheme(fromTop);
        bool inverted = PinnedStore.Settings.InvertedLayout;

        var actions = new List<FlyoutMenuAction>
        {
            new()
            {
                Label = Loc.T("menu.harmonySettings"),
                Badge = Loc.T("common.window"),
                OnClick = () => OpenSettingsWindow(0),
            },
            new()
            {
                Label = Loc.T("menu.layoutMode"),
                Badge = inverted ? Loc.T("menu.layoutInvertedBadge") : Loc.T("menu.layoutStandardBadge"),
                IsSeparatorBefore = true,
                OnClick = ToggleInvertedLayout,
            },
            new()
            {
                Label = Loc.T("menu.iconStyle"),
                Badge = GetIconStyleDisplayName(),
                OnClick = CycleIconStyle,
            },
            new()
            {
                Label = Loc.T("menu.background"),
                Badge = GetThemeDisplayName(),
                OnClick = CycleThemeMode,
            },
            new()
            {
                Label = Loc.T("menu.dockBehavior"),
                Badge = GetDockModeDisplayName(),
                OnClick = CycleDockMode,
            },
            new()
            {
                Label = Loc.T("menu.desktopWidgets"),
                Badge = PinnedStore.Settings.ShowDesktopWidgets ? Loc.T("common.on") : Loc.T("common.hidden"),
                IsSeparatorBefore = true,
                OnClick = () =>
                {
                    SetShowDesktopWidgets(!PinnedStore.Settings.ShowDesktopWidgets);
                },
            },
            new()
            {
                Label = Loc.T("widgetLib.modalTitle"),
                OnClick = OpenWidgetGallery,
            },
            new()
            {
                Label = Loc.T("menu.desktopIcons"),
                Badge = PinnedStore.Settings.ShowDesktopIcons ? Loc.T("common.on") : Loc.T("common.hidden"),
                OnClick = () =>
                {
                    SetShowDesktopIcons(!PinnedStore.Settings.ShowDesktopIcons);
                },
            },
            new()
            {
                Label = TaskbarGuard.IsTaskbarHidden
                    ? Loc.T("menu.showWindowsTaskbar")
                    : Loc.T("menu.hideWindowsTaskbar"),
                IsSeparatorBefore = true,
                OnClick = () =>
                {
                    TaskbarGuard.ToggleTaskbar();
                    BroadcastSystemIfChanged(force: true);
                },
            },
            new()
            {
                Label = Loc.T("menu.refreshWindows"),
                OnClick = () => WindowTracker.RefreshNow(),
            },
            new()
            {
                Label = Loc.T("menu.exitHarmony"),
                Badge = "Ctrl+Alt+Shift+R",
                IsDanger = true,
                IsSeparatorBefore = true,
                OnClick = _requestShutdown,
            },
        };

        bool openBelow = fromTop ? !inverted : inverted;
        double edgeY = fromTop ? GetTopBarBottomDip() : GetBottomBarTopDip();
        FlyoutMenu.OpenMenu("HarmonyShell", Loc.T("common.active"), actions, anchorDipX, edgeY, isDark, openBelow: openBelow, alignLeft: false);
        if (fromTop) KeepStatusBarOnTop();
    }

    public void OpenSettingsWindow(int initialTabIndex = 0)
    {
        TooltipHud.HideImmediate();
        DockPreview.HideImmediate();
        FlyoutMenu.Hide();
        StatusFlyout.CloseFlyout();

        if (_settingsWindow != null)
        {
            _settingsWindow.SelectTab(initialTabIndex);
            if (_settingsWindow.WindowState == WindowState.Minimized)
            {
                _settingsWindow.WindowState = WindowState.Normal;
            }
            _settingsWindow.Activate();
            return;
        }

        _settingsWindow = new SettingsWindow(this, initialTabIndex);
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    public void RequestShutdown() => _requestShutdown();

    public void RestartApplication() => _requestRestart();

    public void RestoreWindowsShellElements()
    {
        TaskbarGuard.RestoreTaskbar();
        DesktopGuard.RestoreNativeDesktopIcons();
        BroadcastSystemIfChanged(force: true);
    }

    public void SetWindowsTaskbarHidden(bool hidden)
    {
        if (hidden == TaskbarGuard.IsTaskbarHidden) return;
        if (hidden) TaskbarGuard.HideTaskbar();
        else TaskbarGuard.RestoreTaskbar();
        BroadcastSystemIfChanged(force: true);
    }

    public void ToggleInvertedLayout() => SetInvertedLayout(!PinnedStore.Settings.InvertedLayout);

    public void RefreshDesktopFull()
    {
        DesktopItems.RefreshNow(clearIconCache: true);
        WindowTracker.RefreshNow();
        SampleLuminanceNow();
        _desktopPost?.Invoke("{\"type\":\"desktop:refreshPulse\"}");
    }

    public void SetInvertedLayout(bool nextInverted)
    {
        if (PinnedStore.Settings.InvertedLayout == nextInverted) return;
        PinnedStore.Settings.InvertedLayout = nextInverted;

        // Rigid-shift saved widget coordinates by the 64px Dock zone height so widgets keep their exact arrangement without colliding
        if (PinnedStore.Settings.WidgetPositions is { Count: > 0 } savedWidgets)
        {
            double deltaY = nextInverted ? 64.0 : -64.0;
            foreach (var pos in savedWidgets.Values)
            {
                pos.Y = Math.Round(pos.Y + deltaY);
            }
        }

        PinnedStore.SaveSettings();

        TooltipHud.HideImmediate();
        DockPreview.HideImmediate();
        FlyoutMenu.Hide();
        StatusFlyout.CloseFlyout();

        bool reserveDock = string.Equals(PinnedStore.Settings.DockMode, "always", StringComparison.OrdinalIgnoreCase);
        _applyStatusBarEdge?.Invoke(nextInverted, true);
        _applyDockEdge?.Invoke(nextInverted, reserveDock);
        UpdateDockWindowWidth();
        DynamicIsland.SetInverted(nextInverted);
        EnsureDynamicIslandAboveStatusBar();
        SetDockHidden(false);

        foreach (var refresh in _surfaceRefreshers) refresh();
        TickIntelliHide(forceOverlapRefresh: true);
        SampleLuminanceNow();
        BroadcastUiState();
    }

    public void SetIconStyle(string iconStyle)
    {
        if (string.Equals(PinnedStore.Settings.IconStyle, iconStyle, StringComparison.OrdinalIgnoreCase)) return;
        PinnedStore.Settings.IconStyle = iconStyle;
        PinnedStore.SaveSettings();
        BroadcastUiState();
    }

    public void SetThemeMode(string theme)
    {
        if (string.Equals(PinnedStore.Settings.Theme, theme, StringComparison.OrdinalIgnoreCase)) return;
        PinnedStore.Settings.Theme = theme;
        PinnedStore.SaveSettings();
        foreach (var refresh in _surfaceRefreshers) refresh();
        SampleLuminanceNow();
        BroadcastUiState();
    }

    public void SetDockMode(string dockMode)
    {
        if (string.Equals(PinnedStore.Settings.DockMode, dockMode, StringComparison.OrdinalIgnoreCase)) return;
        PinnedStore.Settings.DockMode = dockMode;
        PinnedStore.SaveSettings();
        bool reserveBottom = string.Equals(PinnedStore.Settings.DockMode, "always", StringComparison.OrdinalIgnoreCase);
        _setBottomDockAppBarReserve?.Invoke(reserveBottom);
        TickIntelliHide(forceOverlapRefresh: true);
        BroadcastUiState();
    }

    public void SetDockMagnification(bool enabled)
    {
        if (PinnedStore.Settings.DockMagnification == enabled) return;
        PinnedStore.Settings.DockMagnification = enabled;
        PinnedStore.SaveSettings();
        BroadcastUiState();
    }

    public void SetShowDesktopIcons(bool show)
    {
        if (PinnedStore.Settings.ShowDesktopIcons == show) return;
        PinnedStore.Settings.ShowDesktopIcons = show;
        PinnedStore.SaveSettings();
        BroadcastUiState();
    }

    public void SetShowDesktopWidgets(bool show)
    {
        if (PinnedStore.Settings.ShowDesktopWidgets == show) return;
        PinnedStore.Settings.ShowDesktopWidgets = show;
        PinnedStore.SaveSettings();
        BroadcastUiState();
    }

    public void UpdateWidgetSettings(Action<ShellSettingsDto> mutate)
    {
        mutate(PinnedStore.Settings);
        PinnedStore.SaveSettings();
        BroadcastUiState();
    }

    public void ResetWidgetPositions()
    {
        PinnedStore.Settings.WidgetPositions ??= new();
        PinnedStore.Settings.WidgetPositions.Clear();
        PinnedStore.SaveSettings();
        BroadcastUiState();
    }

    public void PickWidgetPhotos()
    {
        try
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = Loc.T("settings.widgets.pickPhotosTitle"),
                Filter = "Images|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.webp",
                Multiselect = true,
                CheckFileExists = true,
            };
            if (dlg.ShowDialog() == true && dlg.FileNames.Length > 0)
            {
                PinnedStore.Settings.WidgetPhotoPaths = dlg.FileNames.Take(16).ToList();
                PinnedStore.Settings.ShowPhotoWidget = true;
                EnsureWidgetInActiveList("photo-frame");
                PinnedStore.SaveSettings();
                BroadcastUiState();
                _ = RefreshWidgetPhotosAsync();
                if (_settingsWindow is { IsVisible: true }) _settingsWindow.RefreshView();
            }
        }
        catch (Exception ex)
        {
            ShellLogger.Error("PickWidgetPhotos failed", ex);
        }
    }

    public void PickWidgetPhotoFolder()
    {
        try
        {
            var dlg = new Microsoft.Win32.OpenFolderDialog
            {
                Title = Loc.T("settings.widgets.pickFolderTitle"),
                Multiselect = false,
            };
            if (dlg.ShowDialog() == true && !string.IsNullOrWhiteSpace(dlg.FolderName))
            {
                PinnedStore.Settings.WidgetPhotoPaths = new List<string> { dlg.FolderName };
                PinnedStore.Settings.ShowPhotoWidget = true;
                EnsureWidgetInActiveList("photo-frame");
                PinnedStore.SaveSettings();
                BroadcastUiState();
                _ = RefreshWidgetPhotosAsync();
                if (_settingsWindow is { IsVisible: true }) _settingsWindow.RefreshView();
            }
        }
        catch (Exception ex)
        {
            ShellLogger.Error("PickWidgetPhotoFolder failed", ex);
        }
    }

    public void ClearWidgetPhotos()
    {
        PinnedStore.Settings.WidgetPhotoPaths = new List<string>();
        PinnedStore.SaveSettings();
        _photoLoadGeneration++;
        _cachedWidgetPhotoDataUrls = new List<string>();
        _desktopPost?.Invoke(SerializePatch(new HarmonyShellStateDto
        {
            Settings = PinnedStore.Settings,
            WidgetPhotoDataUrls = _cachedWidgetPhotoDataUrls,
        }));
        if (_settingsWindow is { IsVisible: true }) _settingsWindow.RefreshView();
    }

    public async Task RefreshWidgetPhotosAsync()
    {
        int gen = ++_photoLoadGeneration;
        var paths = PinnedStore.Settings.WidgetPhotoPaths?.ToList() ?? new List<string>();
        var urls = await Task.Run(() => WidgetPhotoService.BuildDataUrls(paths));
        if (_disposed || gen != _photoLoadGeneration) return;

        await _dispatcher.InvokeAsync(() =>
        {
            if (_disposed || gen != _photoLoadGeneration) return;
            _cachedWidgetPhotoDataUrls = urls;
            _desktopPost?.Invoke(SerializePatch(new HarmonyShellStateDto
            {
                WidgetPhotoDataUrls = _cachedWidgetPhotoDataUrls,
            }));
        });
    }

    private void EnsureActiveWidgetsInitialized()
    {
        if (PinnedStore.Settings.ActiveWidgets != null) return;
        PinnedStore.Settings.ActiveWidgets = new List<string>(DefaultStarterWidgets);
        PinnedStore.SaveSettings();
    }

    private bool IsWidgetActive(string widgetId)
    {
        if (!PinnedStore.Settings.ShowDesktopWidgets) return false;
        var list = PinnedStore.Settings.ActiveWidgets;
        return list != null && list.Contains(widgetId, StringComparer.OrdinalIgnoreCase);
    }

    private void EnsureWidgetInActiveList(string widgetId)
    {
        PinnedStore.Settings.ActiveWidgets ??= new List<string>(DefaultStarterWidgets);
        if (!PinnedStore.Settings.ActiveWidgets.Contains(widgetId, StringComparer.OrdinalIgnoreCase))
        {
            PinnedStore.Settings.ActiveWidgets.Add(widgetId);
        }
    }

    public void OpenWidgetGallery()
    {
        if (!PinnedStore.Settings.ShowDesktopWidgets)
        {
            PinnedStore.Settings.ShowDesktopWidgets = true;
            PinnedStore.SaveSettings();
            BroadcastUiState();
        }
        _desktopPost?.Invoke("{\"type\":\"widget:openGallery\"}");
    }

    public void ToggleWidgetActive(string widgetId)
    {
        PinnedStore.Settings.ActiveWidgets ??= new List<string>(DefaultStarterWidgets);
        int existingIdx = PinnedStore.Settings.ActiveWidgets.FindIndex(
            w => string.Equals(w, widgetId, StringComparison.OrdinalIgnoreCase));

        bool added;
        if (existingIdx >= 0)
        {
            PinnedStore.Settings.ActiveWidgets.RemoveAt(existingIdx);
            added = false;
        }
        else
        {
            PinnedStore.Settings.ActiveWidgets.Add(widgetId);
            added = true;
        }

        PinnedStore.SaveSettings();
        BroadcastUiState();

        if (added)
        {
            if (string.Equals(widgetId, "now-playing", StringComparison.OrdinalIgnoreCase))
            {
                _desktopPost?.Invoke(SerializePatch(new HarmonyShellStateDto { Media = MediaSession.Current }));
            }
            else if (string.Equals(widgetId, "network-speed", StringComparison.OrdinalIgnoreCase)
                || string.Equals(widgetId, "storage", StringComparison.OrdinalIgnoreCase))
            {
                BroadcastSystemIfChanged(force: true);
            }
        }
        if (_settingsWindow is { IsVisible: true }) _settingsWindow.RefreshView();
    }

    private void HideIndividualWidget(string widgetId)
    {
        UpdateWidgetSettings(s =>
        {
            if (s.ActiveWidgets != null)
            {
                s.ActiveWidgets.RemoveAll(w => string.Equals(w, widgetId, StringComparison.OrdinalIgnoreCase));
            }
            switch (widgetId)
            {
                case "calendar": s.ShowCalendarWidget = false; break;
                case "weather": s.ShowWeatherWidget = false; break;
                case "clock": s.ShowClockWidget = false; break;
                case "system": s.ShowSystemWidget = false; break;
                case "timer": s.ShowTimerWidget = false; break;
                case "notes": s.ShowNotesWidget = false; break;
                case "photo": s.ShowPhotoWidget = false; break;
            }
        });
        if (_settingsWindow is { IsVisible: true }) _settingsWindow.RefreshView();
    }

    private static TimerStateDto BuildTimerDto(TimerActivitySnapshot snap) => new()
    {
        IsActive = snap.IsActive,
        IsPaused = snap.IsPaused,
        IsFinished = snap.IsFinished,
        TotalSeconds = snap.TotalSeconds,
        RemainingSeconds = snap.RemainingSeconds,
        Label = snap.Label,
    };

    private void BroadcastDesktopTimerIfChanged(TimerActivitySnapshot snap)
    {
        if (_disposed || _desktopPost == null) return;
        int sec = (int)Math.Ceiling(Math.Max(0, snap.RemainingSeconds));
        string fp = $"{snap.IsActive}|{snap.IsPaused}|{snap.IsFinished}|{sec}|{snap.TotalSeconds:0.#}|{snap.Label}";
        if (string.Equals(fp, _lastDesktopTimerFingerprint, StringComparison.Ordinal)) return;
        _lastDesktopTimerFingerprint = fp;
        _desktopPost(SerializePatch(new HarmonyShellStateDto { Timer = BuildTimerDto(snap) }));
    }

    public void UpdateIslandHudSettings(Action<ShellSettingsDto> mutate)
    {
        mutate(PinnedStore.Settings);
        PinnedStore.SaveSettings();
        IslandEvents.UpdateSettings(PinnedStore.Settings);
        if (!PinnedStore.Settings.IslandHudEnabled)
        {
            DynamicIsland.DismissHud();
        }
        DownloadTracker.SetEnabled(PinnedStore.Settings.IslandLiveDownloads);
        if (!PinnedStore.Settings.IslandLiveTimer && IslandTimer.Current.IsActive)
        {
            IslandTimer.Cancel();
        }
        BroadcastUiState();
    }

    public void SetTargetMonitor(string deviceName)
    {
        string normalized = string.IsNullOrWhiteSpace(deviceName) ? MonitorService.PrimaryDeviceToken : deviceName.Trim();
        if (string.Equals(PinnedStore.Settings.TargetMonitorDevice, normalized, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }
        PinnedStore.Settings.TargetMonitorDevice = normalized;
        PinnedStore.SaveSettings();
        Monitors.SetPreferredDevice(normalized);
        BroadcastUiState();
    }

    private void HandleDisplayConfigurationChanged()
    {
        if (_disposed) return;

        TooltipHud.HideImmediate();
        DockPreview.HideImmediate();
        FlyoutMenu.Hide();
        StatusFlyout.CloseFlyout();

        foreach (var reposition in _barRepositioners) reposition();
        UpdateDockWindowWidth();
        foreach (var refresh in _surfaceRefreshers) refresh();
        DynamicIsland.RepositionForTargetMonitor();
        EnsureDynamicIslandAboveStatusBar();

        TickIntelliHide(forceOverlapRefresh: true);
        SampleLuminanceNow();
        BroadcastUiState();

        if (_settingsWindow is { IsVisible: true })
        {
            _settingsWindow.RefreshView();
        }
    }

    public void SetLanguage(string languageSetting)
    {
        string normalized = string.IsNullOrWhiteSpace(languageSetting) ? "auto" : languageSetting.Trim();
        PinnedStore.Settings.Language = normalized;
        PinnedStore.SaveSettings();

        Loc.SetLanguage(normalized);
        ApplyLanguageRefresh();
    }

    public int ReloadLanguagePacks()
    {
        Loc.ReloadAndApply(PinnedStore.Settings.Language);
        ApplyLanguageRefresh();
        return Loc.AvailableLanguages.Count;
    }

    private void ApplyLanguageRefresh()
    {
        StatusFlyout.InvalidateLocalizedCaches();
        SystemStatus.InvalidateLocalizedCache();
        WindowTracker.RefreshNow();
        DesktopItems.RefreshNow();
        BroadcastLocaleAndState();
        BroadcastSystemIfChanged(force: true);
    }

    private void BroadcastLocaleAndState()
    {
        if (_disposed) return;
        var bundle = Loc.GetUiBundle();
        string json = SerializePatch(new HarmonyShellStateDto
        {
            Settings = PinnedStore.Settings,
            Locale = bundle,
        });
        _topBarPost?.Invoke(json);
        _dockPost?.Invoke(json);
        _desktopPost?.Invoke(json);
    }

    private void CycleIconStyle()
    {
        string next = PinnedStore.Settings.IconStyle switch
        {
            "light-tile" => "dark-tile",
            "dark-tile" => "original",
            _ => "light-tile",
        };
        SetIconStyle(next);
    }

    private void CycleThemeMode()
    {
        string next = PinnedStore.Settings.Theme switch
        {
            "adaptive" => "scrim",
            "scrim" => "dark",
            "dark" => "light",
            _ => "adaptive",
        };
        SetThemeMode(next);
    }

    private void CycleDockMode()
    {
        string next = PinnedStore.Settings.DockMode switch
        {
            "intellihide" => "autohide",
            "autohide" => "always",
            _ => "intellihide",
        };
        SetDockMode(next);
    }

    private string GetDockModeDisplayName() => PinnedStore.Settings.DockMode switch
    {
        "autohide" => Loc.T("menu.dockAutoHide"),
        "always" => Loc.T("menu.dockAlways"),
        _ => Loc.T("menu.dockIntelliHide"),
    };

    private string GetThemeDisplayName() => PinnedStore.Settings.Theme switch
    {
        "scrim" => Loc.T("menu.themeScrim"),
        "dark" => Loc.T("menu.themeDark"),
        "light" => Loc.T("menu.themeLight"),
        _ => Loc.T("menu.themeAdaptive"),
    };

    private string GetIconStyleDisplayName() => PinnedStore.Settings.IconStyle switch
    {
        "dark-tile" => Loc.T("menu.iconDarkTile"),
        "original" => Loc.T("menu.iconOriginal"),
        _ => Loc.T("menu.iconLightTile"),
    };

    private bool ResolvePopupDarkTheme(bool fromTop)
    {
        _ = fromTop;
        if (PinnedStore.Settings.Theme == "light") return false;
        // Follow Windows 11 system flyout theme (Wi-Fi / Search panel)
        return !SystemStatusService.ReadSystemUsesLightTheme();
    }

    private double GetTopBarBottomDip() =>
        _topBarBottomDipProvider?.Invoke() ?? (Monitors.ResolveTargetMonitor().DipTop + AppBarManager.TopBarDipHeight);

    private double GetStatusBarLeftDip() =>
        _topBarLeftDipProvider?.Invoke() ?? Monitors.ResolveTargetMonitor().DipLeft;

    private double GetBottomBarTopDip() =>
        _bottomBarTopDipProvider?.Invoke() ?? (Monitors.ResolveTargetMonitor().DipBottom - AppBarManager.BottomBarDipHeight);

    private double GetDockLeftDip() => _dockLeftDipProvider?.Invoke() ?? Monitors.ResolveTargetMonitor().DipLeft;

    private static void LaunchShellUri(string target)
    {
        try
        {
            Process.Start(new ProcessStartInfo { FileName = target, UseShellExecute = true });
        }
        catch
        {
            // Ignore launch failures
        }
    }

    public static string? LocateUiDistFolder()
    {
        string baseDir = AppContext.BaseDirectory;
        string[] candidates =
        {
            Path.Combine(baseDir, "ui"),
            Path.Combine(baseDir, "dist"),
            Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "..", "..", "ui", "dist")),
            Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "..", "ui", "dist")),
        };

        foreach (string dir in candidates)
        {
            if (File.Exists(Path.Combine(dir, "index.html"))) return dir;
        }
        return null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _statusPollTimer.Stop();
        _luminanceTimer.Stop();
        _intelliHideTimer.Stop();
        _dockHwndHideDelayTimer.Stop();
        _dockDragTimer.Stop();
        TopLuminance.Dispose();
        BottomLuminance.Dispose();
        TooltipHud.Close();
        DockPreview.Close();
        FlyoutMenu.Close();
        StatusFlyout.Close();
        _settingsWindow?.Close();
        _settingsWindow = null;
        NativeFlyouts.Dispose();
        DynamicIsland.Close();
        WindowTracker.Dispose();
        DesktopItems.Dispose();
        ShellContextMenu.Dispose();
        MediaSession.Dispose();
        IslandEvents.Dispose();
        DownloadTracker.Dispose();
        IslandTimer.Dispose();
        SystemStatus.Dispose();
        DesktopGuard.Dispose();
        TaskbarGuard.Dispose();
        Monitors.Dispose();
    }
}
