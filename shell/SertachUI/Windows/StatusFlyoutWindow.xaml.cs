using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SertachUI.Models;
using SertachUI.Native;
using SertachUI.Services;
using Brushes = System.Windows.Media.Brushes;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using Cursors = System.Windows.Input.Cursors;
using FontFamily = System.Windows.Media.FontFamily;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Image = System.Windows.Controls.Image;
using Orientation = System.Windows.Controls.Orientation;
using TextBox = System.Windows.Controls.TextBox;
using PasswordBox = System.Windows.Controls.PasswordBox;

namespace SertachUI.Windows;

internal enum StatusFlyoutMode
{
    None,
    ControlCenter,
    Wifi,
    Battery,
    Volume,
    Calendar,
    Search,
    SystemTray,
}

/// <summary>
/// Single reusable Windows 11 Fluent Acrylic flyout anchored cleanly to SertachUI's Status Bar.
/// Uses authentic Windows 11 DWMSBT_TRANSIENTWINDOW Acrylic + DWMWCP_ROUND corners + Segoe Fluent Icons,
/// sliding DOWN from top in Standart Mod and UP from bottom in Ters Mod, with dedicated real-hardware
/// panels for Wi-Fi, Volume/Output Devices, Battery/Power Modes, Control Center, Calendar, and Search.
/// Zero idle CPU timers when closed; zero extra WebView2 processes.
/// </summary>
public partial class StatusFlyoutWindow : Window
{
    private sealed record SearchEntry(string Name, string Subtitle, string TargetPath, string? FallbackGlyph = null);

    private static readonly FontFamily UiFont = new("Segoe UI Variable Text, Segoe UI");
    private static readonly FontFamily DisplayFont = new("Segoe UI Variable Display, Segoe UI");
    private static readonly FontFamily FluentIconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    private static readonly Style CleanButtonStyle = CreateCleanButtonStyle();

    private readonly ShellController _controller;
    private readonly DispatcherTimer _clockTimer;
    private readonly DispatcherTimer _deferredDeactivateTimer;
    private readonly DispatcherTimer _nativeTrayMenuWatchTimer;

    private IntPtr _hwnd;
    private StatusFlyoutMode _currentMode = StatusFlyoutMode.None;
    private DateTime _lastClosedUtc = DateTime.MinValue;
    private StatusFlyoutMode _lastClosedMode = StatusFlyoutMode.None;
    private bool _isDark = true;
    private bool _openBelow = true;
    private double _anchorEdgeDipY = 26;
    private double? _anchorCenterDipX;
    private bool _isAnimatingTop;
    private DateTime _calendarMonth = new(DateTime.Now.Year, DateTime.Now.Month, 1);
    private TextBlock? _liveClockText;
    private TextBlock? _liveTimerCountdownText;
    private DateTime _lastBrightnessApplyUtc = DateTime.MinValue;
    private DateTime _wifiRefreshAnimationUntilUtc = DateTime.MinValue;
    private string? _wifiActionPendingSsid;
    private PasswordBox? _wifiPasswordBox;
    private string _wifiPassword = string.Empty;
    private string? _wifiPasswordSsid;
    private string? _wifiConnectionErrorSsid;
    private string? _wifiConnectionErrorKey;
    private List<SearchEntry>? _cachedSearchIndex;
    private const int MaxSearchIconCacheEntries = 128;
    private readonly Dictionary<string, ImageSource?> _searchIconCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> _searchIconCacheOrder = new();
    private string? _selectedWifiSsid;
    private bool _wifiAutoConnect = true;
    private string? _selectedTrayExePath;
    private bool _keepOpenForNativeTrayMenu;
    private DateTime _keepOpenUntilUtc = DateTime.MinValue;
    private IntPtr _activeNativeTrayMenuHwnd = IntPtr.Zero;
    private Win32Native.RECT _activeNativeTrayMenuRect;

    internal StatusFlyoutWindow(ShellController controller)
    {
        InitializeComponent();
        _controller = controller;

        _clockTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _clockTimer.Tick += (_, _) =>
        {
            if (_currentMode == StatusFlyoutMode.Calendar && IsVisible)
            {
                if (_liveClockText != null)
                {
                    _liveClockText.Text = DateTime.Now.ToString("HH:mm:ss", Loc.Culture);
                }
                if (_liveTimerCountdownText != null)
                {
                    var t = _controller.IslandTimer.Current;
                    if (t.IsActive)
                    {
                        var ts = TimeSpan.FromSeconds(Math.Max(0, t.RemainingSeconds));
                        _liveTimerCountdownText.Text = ts.Hours > 0
                            ? $"{(int)ts.TotalHours}:{ts.Minutes:D2}:{ts.Seconds:D2}"
                            : $"{ts.Minutes}:{ts.Seconds:D2}";
                    }
                    else
                    {
                        _liveTimerCountdownText = null;
                        RenderAndPosition(animateEntrance: false);
                    }
                }
            }
        };

        _deferredDeactivateTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
        _deferredDeactivateTimer.Tick += (_, _) =>
        {
            _deferredDeactivateTimer.Stop();
            if (IsVisible && !IsActive && !_keepOpenForNativeTrayMenu)
            {
                CloseFlyout();
            }
        };

        _nativeTrayMenuWatchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
        _nativeTrayMenuWatchTimer.Tick += (_, _) =>
        {
            if (!_keepOpenForNativeTrayMenu || !IsVisible)
            {
                _nativeTrayMenuWatchTimer.Stop();
                return;
            }

            if (_activeNativeTrayMenuHwnd != IntPtr.Zero)
            {
                bool stillVisible = Win32Native.IsWindow(_activeNativeTrayMenuHwnd)
                    && Win32Native.IsWindowVisible(_activeNativeTrayMenuHwnd)
                    && !(Win32Native.DwmGetWindowAttribute(_activeNativeTrayMenuHwnd, Win32Native.DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0);

                if (stillVisible)
                {
                    Win32Native.GetWindowRect(_activeNativeTrayMenuHwnd, out _activeNativeTrayMenuRect);
                    return; // Native tray context menu is still open -> keep our SystemTray drawer visible!
                }

                // Native tray menu just closed — determine whether user clicked ANOTHER icon inside our drawer
                var lastMenuRc = _activeNativeTrayMenuRect;
                _nativeTrayMenuWatchTimer.Stop();
                _keepOpenForNativeTrayMenu = false;
                _activeNativeTrayMenuHwnd = IntPtr.Zero;
                _activeNativeTrayMenuRect = default;

                bool clickedElsewhereInsideDrawer = Win32Native.GetCursorPos(out var pt)
                    && IsPointInsideSelf(pt)
                    && !IsPointInsideRect(pt, lastMenuRc);

                if (clickedElsewhereInsideDrawer)
                {
                    // User dismissed the menu by clicking inside our SystemTray drawer (e.g. another icon)
                    // Keep the drawer open and re-activate it cleanly so the next click works immediately!
                    Activate();
                    return;
                }

                _controller.TrayApps.EnsureOverflowClosedAsync();
                if (!IsActive)
                {
                    CloseFlyout();
                }
                return;
            }

            if (DateTime.UtcNow >= _keepOpenUntilUtc)
            {
                _nativeTrayMenuWatchTimer.Stop();
                _keepOpenForNativeTrayMenu = false;
                _controller.TrayApps.EnsureOverflowClosedAsync();
                if (!IsActive)
                {
                    CloseFlyout();
                }
            }
        };

        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            long ex = Win32Native.GetWindowLongPtr(_hwnd, Win32Native.GWL_EXSTYLE).ToInt64();
            Win32Native.SetWindowLongPtr(_hwnd, Win32Native.GWL_EXSTYLE, new IntPtr(ex | Win32Native.WS_EX_TOOLWINDOW));

            if (HwndSource.FromHwnd(_hwnd)?.CompositionTarget != null)
            {
                HwndSource.FromHwnd(_hwnd)!.CompositionTarget!.BackgroundColor = Colors.Transparent;
            }
            var margins = new Win32Native.MARGINS(-1);
            Win32Native.DwmExtendFrameIntoClientArea(_hwnd, ref margins);
            ApplyDwmChrome(_isDark);
        };

        Activated += (_, _) =>
        {
            _deferredDeactivateTimer.Stop();
            _controller.KeepStatusBarOnTop();
        };
        Deactivated += (_, _) =>
        {
            if (!IsVisible) return;

            // Keep SystemTray drawer open while an app's native right-click menu is open on top of it
            if (_keepOpenForNativeTrayMenu)
            {
                bool menuAlive = _activeNativeTrayMenuHwnd != IntPtr.Zero
                    && Win32Native.IsWindow(_activeNativeTrayMenuHwnd)
                    && Win32Native.IsWindowVisible(_activeNativeTrayMenuHwnd);
                if (menuAlive || DateTime.UtcNow < _keepOpenUntilUtc)
                {
                    return;
                }
                _keepOpenForNativeTrayMenu = false;
                _activeNativeTrayMenuHwnd = IntPtr.Zero;
                _nativeTrayMenuWatchTimer.Stop();
            }

            // When user clicks another button on the Status Bar, defer hiding briefly so synchronous
            // ShowWindow(SW_HIDE) doesn't cancel WebView2's mouseup/click event on the target button!
            if (Win32Native.GetCursorPos(out var pt) && _controller.IsPointInsideStatusBar(pt))
            {
                _deferredDeactivateTimer.Stop();
                _deferredDeactivateTimer.Start();
                return;
            }
            CloseFlyout();
        };
        SizeChanged += (_, _) =>
        {
            if (IsVisible && !_openBelow && !_isAnimatingTop && ActualHeight > 0)
            {
                Top = Math.Max(10, _anchorEdgeDipY - ActualHeight - 8);
            }
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                CloseFlyout();
            }
        };
    }

    internal void ToggleOrOpen(
        StatusFlyoutMode mode,
        double? anchorCenterDipX,
        double barEdgeDipY,
        bool isDark,
        bool openBelow)
    {
        _deferredDeactivateTimer.Stop();

        if ((IsVisible && _currentMode == mode)
            || (!IsVisible && _lastClosedMode == mode && (DateTime.UtcNow - _lastClosedUtc).TotalMilliseconds < 260))
        {
            _lastClosedMode = StatusFlyoutMode.None;
            CloseFlyout();
            return;
        }

        bool animateEntrance = !IsVisible || _currentMode != mode;
        _currentMode = mode;
        _isDark = isDark;
        _openBelow = openBelow;
        _anchorEdgeDipY = barEdgeDipY;
        _anchorCenterDipX = anchorCenterDipX;
        _calendarMonth = new DateTime(DateTime.Now.Year, DateTime.Now.Month, 1);
        _selectedWifiSsid = null;
        _selectedTrayExePath = null;

        RenderAndPosition(animateEntrance);
    }

    public void CloseFlyout()
    {
        bool wasSystemTray = _currentMode == StatusFlyoutMode.SystemTray;
        if (_currentMode == StatusFlyoutMode.Wifi)
        {
            ClearWifiPassword();
        }
        _deferredDeactivateTimer.Stop();
        _nativeTrayMenuWatchTimer.Stop();
        _keepOpenForNativeTrayMenu = false;
        _activeNativeTrayMenuHwnd = IntPtr.Zero;
        _activeNativeTrayMenuRect = default;
        _clockTimer.Stop();
        _liveClockText = null;
        _liveTimerCountdownText = null;
        if (IsVisible)
        {
            _lastClosedMode = _currentMode;
            _lastClosedUtc = DateTime.UtcNow;
            Hide();
        }
        _currentMode = StatusFlyoutMode.None;
        if (wasSystemTray)
        {
            _controller.TrayApps.EnsureOverflowClosedAsync();
        }
    }

    private bool IsPointInsideSelf(Win32Native.POINT pt)
    {
        if (_hwnd == IntPtr.Zero || !Win32Native.GetWindowRect(_hwnd, out var rc)) return false;
        return IsPointInsideRect(pt, rc);
    }

    private static bool IsPointInsideRect(Win32Native.POINT pt, Win32Native.RECT rc)
    {
        return rc.Right > rc.Left
            && rc.Bottom > rc.Top
            && pt.X >= rc.Left
            && pt.X <= rc.Right
            && pt.Y >= rc.Top
            && pt.Y <= rc.Bottom;
    }

    public void InvalidateLocalizedCaches()
    {
        _cachedSearchIndex = null;
        if (IsVisible)
        {
            RenderAndPosition(animateEntrance: false);
        }
    }

    private void RenderAndPosition(bool animateEntrance)
    {
        FlowDirection = Loc.IsRtl ? System.Windows.FlowDirection.RightToLeft : System.Windows.FlowDirection.LeftToRight;
        _clockTimer.Stop();
        _liveClockText = null;
        _liveTimerCountdownText = null;
        ContentHost.Children.Clear();
        FooterHost.Children.Clear();
        ApplySurfaceTheme(_isDark);

        RootSurface.Width = _currentMode switch
        {
            StatusFlyoutMode.Volume => 336,
            StatusFlyoutMode.Battery => 336,
            StatusFlyoutMode.Wifi => 360,
            StatusFlyoutMode.Calendar => 324,
            StatusFlyoutMode.Search => 368,
            StatusFlyoutMode.SystemTray => 284,
            _ => 356,
        };

        var sys = _controller.SystemStatus.ReadStatus(
            _controller.WindowTracker.LastExternalForegroundWindow,
            _controller.TaskbarGuard.IsTaskbarHidden);

        switch (_currentMode)
        {
            case StatusFlyoutMode.ControlCenter:
                BuildControlCenter(sys);
                break;
            case StatusFlyoutMode.Wifi:
                BuildWifiPanel(sys);
                break;
            case StatusFlyoutMode.Battery:
                BuildBatteryPanel(sys);
                break;
            case StatusFlyoutMode.Volume:
                BuildVolumePanel(sys);
                break;
            case StatusFlyoutMode.Calendar:
                BuildCalendarPanel();
                _clockTimer.Start();
                break;
            case StatusFlyoutMode.Search:
                BuildSearchPanel();
                break;
            case StatusFlyoutMode.SystemTray:
                BuildSystemTrayPanel();
                break;
        }

        FooterSurface.Visibility = FooterHost.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        var mon = MonitorService.GetTargetMonitor();
        double minX = mon.DipLeft + 10;
        double minY = mon.DipTop + 10;
        double screenH = mon.DipHeight;

        // Pre-position before first Show() so the window never flashes at (0,0)
        if (!IsVisible)
        {
            RootSurface.Measure(new System.Windows.Size(RootSurface.Width, screenH));
            double estW = RootSurface.Width;
            double estH = Math.Max(140, RootSurface.DesiredSize.Height);
            double preLeft = _anchorCenterDipX.HasValue
                ? _anchorCenterDipX.Value - estW / 2.0
                : mon.DipRight - estW - 10;
            Left = Math.Clamp(preLeft, minX, Math.Max(minX, mon.DipRight - estW - 10));
            Top = _openBelow
                ? Math.Clamp(_anchorEdgeDipY + 8, minY, Math.Max(minY, mon.DipBottom - estH - 10))
                : Math.Max(minY, _anchorEdgeDipY - estH - 8);
            Show();
        }
        MonitorService.EnsureWindowOnTargetMonitor(this, mon);
        ApplyDwmChrome(_isDark);

        InvalidateMeasure();
        RootSurface.Measure(new System.Windows.Size(RootSurface.Width, screenH));
        UpdateLayout();

        double w = RootSurface.Width;
        double h = RootSurface.DesiredSize.Height > 40
            ? RootSurface.DesiredSize.Height
            : (ActualHeight > 0 ? ActualHeight : 280);

        double targetLeft = _anchorCenterDipX.HasValue
            ? _anchorCenterDipX.Value - w / 2.0
            : mon.DipRight - w - 10;

        Left = Math.Clamp(targetLeft, minX, Math.Max(minX, mon.DipRight - w - 10));
        double targetTop = _openBelow
            ? Math.Clamp(_anchorEdgeDipY + 8, minY, Math.Max(minY, mon.DipBottom - h - 10))
            : Math.Max(minY, _anchorEdgeDipY - h - 8);

        BeginAnimation(TopProperty, null);
        Top = targetTop;

        if (animateEntrance)
        {
            PlayDirectionalEntrance(_openBelow, targetTop);
        }

        Activate();
        _controller.KeepStatusBarOnTop();
    }

    private void PlayDirectionalEntrance(bool fromTopDown, double targetTop)
    {
        // Standart Mod (bar at top): entire Acrylic window glides smoothly DOWN from top bar
        // Ters Mod (bar at bottom): entire Acrylic window glides smoothly UP from bottom bar
        double offset = fromTopDown ? -10.0 : 10.0;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var moveDur = TimeSpan.FromMilliseconds(185);
        var fadeDur = TimeSpan.FromMilliseconds(145);

        _isAnimatingTop = true;
        var topAnim = new DoubleAnimation(targetTop + offset, targetTop, moveDur)
        {
            EasingFunction = ease,
            FillBehavior = FillBehavior.Stop,
        };
        topAnim.Completed += (_, _) => _isAnimatingTop = false;
        BeginAnimation(TopProperty, topAnim);

        SlideTransform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(offset * 0.25, 0, moveDur) { EasingFunction = ease });
        AnimatedRoot.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, fadeDur) { EasingFunction = ease });
    }

    // ─────────────────────────────────────────────────────────────────────────
    // 1. CONTROL CENTER (Windows 11 Quick Settings Exact Aesthetic)
    // ─────────────────────────────────────────────────────────────────────────
    private void BuildControlCenter(SystemStatusDto sys)
    {
        var tileGrid = new UniformGrid { Columns = 3, Margin = new Thickness(0, 0, 0, 14) };
        bool inverted = _controller.PinnedStore.Settings.InvertedLayout;

        bool isEthernet = string.Equals(sys.NetworkType, "ethernet", StringComparison.OrdinalIgnoreCase);
        tileGrid.Children.Add(BuildWin11Tile(
            isEthernet ? "\uE839" : GetWifiGlyph(sys.WifiConnected ? sys.WifiStrength : 0, sys.WifiConnected),
            isEthernet ? Loc.T("system.ethernet") : (sys.WifiConnected ? sys.WifiSsid : Loc.T("flyout.wifi")),
            active: sys.WifiConnected,
            hasChevron: true,
            margin: new Thickness(0, 0, 5, 8),
            onClick: () => SwitchMode(StatusFlyoutMode.Wifi)));

        tileGrid.Children.Add(BuildWin11Tile(
            "\uE702",
            Loc.T("flyout.bluetooth"),
            active: false,
            hasChevron: false,
            margin: new Thickness(3, 0, 3, 8),
            onClick: () => OpenUriAndClose("ms-settings:bluetooth")));

        tileGrid.Children.Add(BuildWin11Tile(
            "\uE708",
            Loc.T("flyout.nightLight"),
            active: false,
            hasChevron: false,
            margin: new Thickness(5, 0, 0, 8),
            onClick: () => OpenUriAndClose("ms-settings:nightlight")));

        tileGrid.Children.Add(BuildWin11Tile(
            "\uE722",
            Loc.T("flyout.screenshot"),
            active: false,
            hasChevron: false,
            margin: new Thickness(0, 0, 5, 0),
            onClick: () =>
            {
                CloseFlyout();
                Dispatcher.InvokeAsync(async () =>
                {
                    await Task.Delay(65);
                    Win32Native.SendKeyCombo(Win32Native.VK_LWIN, Win32Native.VK_LSHIFT, Win32Native.VK_S);
                });
            }));

        tileGrid.Children.Add(BuildWin11Tile(
            "\uE7F4",
            Loc.T("flyout.project"),
            active: false,
            hasChevron: false,
            margin: new Thickness(3, 0, 3, 0),
            onClick: () =>
            {
                CloseFlyout();
                Win32Native.SendKeyCombo(Win32Native.VK_LWIN, Win32Native.VK_P);
            }));

        tileGrid.Children.Add(BuildWin11Tile(
            "\uE8AB",
            inverted ? Loc.T("flyout.invertedMode") : Loc.T("flyout.standardMode"),
            active: inverted,
            hasChevron: false,
            margin: new Thickness(5, 0, 0, 0),
            onClick: () =>
            {
                CloseFlyout();
                _controller.ToggleInvertedLayout();
            }));

        ContentHost.Children.Add(tileGrid);

        // Live Master Volume Slider + chevron into Audio Output Device selector
        ContentHost.Children.Add(BuildFluentSliderRow(
            GetVolumeGlyph(sys.Volume, sys.Muted),
            sys.Muted ? 0 : sys.Volume,
            onValueChanged: val =>
            {
                _controller.SystemStatus.SetVolume(val);
                _controller.BroadcastSystemIfChanged(force: true);
            },
            onIconClick: () =>
            {
                _controller.SystemStatus.ToggleMute();
                _controller.BroadcastSystemIfChanged(force: true);
                RenderAndPosition(animateEntrance: false);
            },
            onChevronClick: () => SwitchMode(StatusFlyoutMode.Volume)));

        // Live Brightness Slider directly below the Volume Slider
        if (SystemStatusService.TryGetBrightness(out int brightness))
        {
            ContentHost.Children.Add(BuildFluentSliderRow(
                "\uE706",
                brightness,
                onValueChanged: ApplyBrightnessThrottled,
                onIconClick: null,
                onChevronClick: null,
                reserveChevronSpace: true));
        }

        // Windows 11 Elevated Footer: Battery on left, Settings & Lock icon buttons on right
        var footerDock = new DockPanel { LastChildFill = true };
        var rightIcons = new StackPanel { Orientation = Orientation.Horizontal };
        rightIcons.Children.Add(BuildIconButton("\uE713", Loc.T("common.settings"), () => OpenUriAndClose("ms-settings:")));
        rightIcons.Children.Add(BuildIconButton("\uE72E", Loc.T("flyout.lockScreen"), () =>
        {
            CloseFlyout();
            Win32Native.LockWorkStation();
        }, marginLeft: 4));
        DockPanel.SetDock(rightIcons, Dock.Right);
        footerDock.Children.Add(rightIcons);

        if (sys.HasBattery)
        {
            var batStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            batStack.Children.Add(new TextBlock
            {
                Text = GetBatteryGlyph(sys.BatteryPercent, sys.BatteryCharging),
                FontFamily = FluentIconFont,
                FontSize = 15,
                Foreground = PrimaryBrush(),
                VerticalAlignment = VerticalAlignment.Center,
            });
            batStack.Children.Add(new TextBlock
            {
                Text = $"%{sys.BatteryPercent}",
                Margin = new Thickness(7, 0, 0, 0),
                FontFamily = UiFont,
                FontSize = 12,
                Foreground = PrimaryBrush(),
                VerticalAlignment = VerticalAlignment.Center,
            });
            footerDock.Children.Add(BuildFooterPillButton(batStack, () => SwitchMode(StatusFlyoutMode.Battery)));
        }
        else
        {
            footerDock.Children.Add(new TextBlock
            {
                Text = "Sertach UI",
                FontFamily = UiFont,
                FontSize = 11.5,
                Foreground = MutedBrush(),
                VerticalAlignment = VerticalAlignment.Center,
            });
        }
        FooterHost.Children.Add(footerDock);
    }

    // ─────────────────────────────────────────────────────────────────────────
    // 2. DEDICATED WI-FI FLYOUT (Pixel-Accurate Windows 11 Wi-Fi Subpage)
    // ─────────────────────────────────────────────────────────────────────────
    private void BuildWifiPanel(SystemStatusDto sys)
    {
        bool wifiRadioOn = _controller.SystemStatus.IsWifiRadioOn();

        // Top Windows 11 Header: [ ←  Wi-Fi                     ( ● ) ]
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };

        var toggleSwitch = BuildWin11ToggleSwitch(wifiRadioOn, nextOn =>
        {
            if (!_controller.SystemStatus.SetWifiRadioState(nextOn))
            {
                OpenUriAndClose("ms-settings:network-wifi");
                return;
            }
            _controller.BroadcastSystemIfChanged(force: true);
            Dispatcher.InvokeAsync(async () =>
            {
                await Task.Delay(350);
                if (IsVisible && _currentMode == StatusFlyoutMode.Wifi)
                {
                    _controller.SystemStatus.InvalidateNetworkCache();
                    _controller.BroadcastSystemIfChanged(force: true);
                    RenderAndPosition(animateEntrance: false);
                }
            });
        });
        DockPanel.SetDock(toggleSwitch, Dock.Right);
        header.Children.Add(toggleSwitch);

        var leftGroup = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        leftGroup.Children.Add(BuildIconButton("\uE72B", Loc.T("flyout.controlCenter"), () => SwitchMode(StatusFlyoutMode.ControlCenter)));
        leftGroup.Children.Add(new TextBlock
        {
            Text = Loc.T("flyout.wifi"),
            Margin = new Thickness(6, 0, 0, 0),
            FontFamily = UiFont,
            FontSize = 14.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = PrimaryBrush(),
            VerticalAlignment = VerticalAlignment.Center,
        });
        header.Children.Add(leftGroup);
        ContentHost.Children.Add(header);

        if (string.Equals(sys.NetworkType, "ethernet", StringComparison.OrdinalIgnoreCase))
        {
            var ethDock = new DockPanel { LastChildFill = true };
            var ethIcon = new TextBlock
            {
                Text = "\uE839",
                FontFamily = FluentIconFont,
                FontSize = 18,
                Foreground = PrimaryBrush(),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(2, 0, 14, 0),
            };
            DockPanel.SetDock(ethIcon, Dock.Left);
            ethDock.Children.Add(ethIcon);

            var ethInfo = BuildIconButton("\uE946", Loc.T("desktop.properties"), () => OpenUriAndClose("ms-settings:network-ethernet"));
            DockPanel.SetDock(ethInfo, Dock.Right);
            ethDock.Children.Add(ethInfo);

            var ethStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            ethStack.Children.Add(new TextBlock
            {
                Text = Loc.T("system.ethernet"),
                FontFamily = UiFont,
                FontSize = 13.5,
                Foreground = PrimaryBrush(),
            });
            ethStack.Children.Add(new TextBlock
            {
                Text = Loc.T("flyout.ethernetConnected"),
                FontFamily = UiFont,
                FontSize = 12,
                Foreground = MutedBrush(),
            });
            ethDock.Children.Add(ethStack);

            ContentHost.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(12, 10, 10, 10),
                Margin = new Thickness(0, 0, 0, 6),
                Background = new SolidColorBrush(_isDark ? Color.FromArgb(18, 255, 255, 255) : Color.FromArgb(16, 0, 0, 0)),
                BorderThickness = new Thickness(1),
                BorderBrush = new SolidColorBrush(_isDark ? Color.FromArgb(18, 255, 255, 255) : Color.FromArgb(16, 0, 0, 0)),
                Child = ethDock,
            });
        }

        if (!wifiRadioOn)
        {
            ClearWifiPassword();
            var offStack = new StackPanel
            {
                Margin = new Thickness(6, 26, 6, 30),
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            offStack.Children.Add(new TextBlock
            {
                Text = Loc.T("flyout.wifiOff"),
                FontFamily = UiFont,
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                Foreground = PrimaryBrush(),
                HorizontalAlignment = HorizontalAlignment.Center,
            });
            offStack.Children.Add(new TextBlock
            {
                Text = Loc.T("flyout.wifiOffHint"),
                FontFamily = UiFont,
                FontSize = 12,
                Foreground = MutedBrush(),
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 4, 0, 0),
            });
            ContentHost.Children.Add(offStack);
        }
        else
        {
            var networks = _controller.SystemStatus.GetAvailableWifiNetworks();
            if (networks.Count == 0)
            {
                ClearWifiPassword();
                var emptyBox = new StackPanel
                {
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(8, 24, 8, 26),
                };
                emptyBox.Children.Add(new TextBlock
                {
                    Text = Loc.T("flyout.wifiNoNetworks"),
                    FontFamily = UiFont,
                    FontSize = 13.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = PrimaryBrush(),
                    HorizontalAlignment = HorizontalAlignment.Center,
                });
                emptyBox.Children.Add(new TextBlock
                {
                    Text = Loc.T("flyout.wifiNoNetworksHint"),
                    FontFamily = UiFont,
                    FontSize = 12,
                    Foreground = MutedBrush(),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 4, 0, 0),
                });
                ContentHost.Children.Add(emptyBox);
            }
            else
            {
                if (string.IsNullOrEmpty(_selectedWifiSsid)
                    || !networks.Any(n => string.Equals(n.Ssid, _selectedWifiSsid, StringComparison.OrdinalIgnoreCase)))
                {
                    _selectedWifiSsid = networks.FirstOrDefault(n => n.Connected)?.Ssid;
                }

                if (!string.Equals(_wifiPasswordSsid, _selectedWifiSsid, StringComparison.OrdinalIgnoreCase))
                {
                    _wifiPassword = string.Empty;
                    _wifiPasswordSsid = _selectedWifiSsid;
                    _wifiConnectionErrorSsid = null;
                    _wifiConnectionErrorKey = null;
                }

                _wifiPasswordBox = null;
                int selectedIndex = networks.FindIndex(n => string.Equals(n.Ssid, _selectedWifiSsid, StringComparison.OrdinalIgnoreCase));
                if (selectedIndex > 0)
                {
                    WifiNetworkInfo selectedNetwork = networks[selectedIndex];
                    networks.RemoveAt(selectedIndex);
                    networks.Insert(0, selectedNetwork);
                }

                var stack = new StackPanel { Margin = new Thickness(0, 0, 4, 0) };
                foreach (var net in networks)
                {
                    bool expanded = string.Equals(net.Ssid, _selectedWifiSsid, StringComparison.OrdinalIgnoreCase);
                    stack.Children.Add(BuildWifiNetworkCard(net, expanded));
                }
                ContentHost.Children.Add(new ScrollViewer
                {
                    Content = stack,
                    MaxHeight = 310,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                });
            }
        }

        // Authentic Windows 11 Footer: "Diğer Wi-Fi ayarları" on left, Refresh icon on right
        var footerDock = new DockPanel();
        var refreshBtn = BuildIconButton("\uE72C", Loc.T("common.refresh"), () =>
        {
            _wifiRefreshAnimationUntilUtc = DateTime.UtcNow.AddMilliseconds(1500);
            _controller.SystemStatus.RequestWifiScan();
            RenderAndPosition(animateEntrance: false);
            Dispatcher.InvokeAsync(async () =>
            {
                await Task.Delay(900);
                if (IsVisible && _currentMode == StatusFlyoutMode.Wifi)
                {
                    _controller.SystemStatus.InvalidateNetworkCache();
                    RenderAndPosition(animateEntrance: false);
                }
            });
        }, onIconCreated: icon =>
        {
            if (_wifiRefreshAnimationUntilUtc > DateTime.UtcNow)
            {
                var remaining = _wifiRefreshAnimationUntilUtc - DateTime.UtcNow;
                icon.RenderTransformOrigin = new System.Windows.Point(0.5, 0.5);
                var rotation = new RotateTransform();
                icon.RenderTransform = rotation;
                rotation.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(500))
                {
                    RepeatBehavior = new RepeatBehavior(remaining),
                    FillBehavior = FillBehavior.Stop,
                });
            }
        });
        DockPanel.SetDock(refreshBtn, Dock.Right);
        footerDock.Children.Add(refreshBtn);
        footerDock.Children.Add(BuildFooterLink(Loc.T("flyout.wifiMoreSettings"), () => OpenUriAndClose("ms-settings:network-wifi")));
        FooterHost.Children.Add(footerDock);
    }

    private UIElement BuildWifiNetworkCard(WifiNetworkInfo net, bool expanded)
    {
        var idleBg = expanded
            ? new SolidColorBrush(_isDark ? Color.FromArgb(16, 255, 255, 255) : Color.FromArgb(150, 255, 255, 255))
            : Brushes.Transparent;
        var hoverBg = new SolidColorBrush(_isDark ? Color.FromArgb(14, 255, 255, 255) : Color.FromArgb(12, 0, 0, 0));
        var cardBorder = expanded
            ? new SolidColorBrush(_isDark ? Color.FromArgb(18, 255, 255, 255) : Color.FromArgb(20, 0, 0, 0))
            : Brushes.Transparent;

        int bars = net.SignalQuality >= 75 ? 3 : net.SignalQuality >= 50 ? 2 : net.SignalQuality >= 25 ? 1 : 0;

        var outerStack = new StackPanel();
        var rowDock = new DockPanel { LastChildFill = true };

        // Authentic Windows 11 Wi-Fi icon: crisp white/primary glyph + tiny bottom-right lock badge when secured
        var iconContainer = new Grid
        {
            Width = 24,
            Height = 22,
            Margin = new Thickness(0, 0, 14, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        iconContainer.Children.Add(new TextBlock
        {
            Text = GetWifiGlyph(bars, connected: true),
            FontFamily = FluentIconFont,
            FontSize = 18,
            Foreground = PrimaryBrush(),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        });
        if (net.Secured)
        {
            iconContainer.Children.Add(new TextBlock
            {
                Text = "\uE72E",
                FontFamily = FluentIconFont,
                FontSize = 8.5,
                Foreground = PrimaryBrush(),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 0, 0),
            });
        }
        DockPanel.SetDock(iconContainer, Dock.Left);
        rowDock.Children.Add(iconContainer);

        // Windows 11 Info (i) properties icon on expanded connected network
        if (expanded && net.Connected)
        {
            var infoBtn = BuildIconButton("\uE946", Loc.T("desktop.properties"), () => OpenUriAndClose("ms-settings:network-wifi"));
            DockPanel.SetDock(infoBtn, Dock.Right);
            rowDock.Children.Add(infoBtn);
        }

        var textStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        textStack.Children.Add(new TextBlock
        {
            Text = net.Ssid,
            FontFamily = UiFont,
            FontSize = 13.5,
            FontWeight = FontWeights.Normal,
            Foreground = PrimaryBrush(),
            TextTrimming = TextTrimming.CharacterEllipsis,
        });

        // Windows 11 shows subtitle ONLY on Connected or Selected/Expanded items (unselected rows stay super clean!)
        if (net.Connected)
        {
            textStack.Children.Add(new TextBlock
            {
                Text = net.Secured ? Loc.T("flyout.wifiConnectedSecured") : Loc.T("flyout.wifiConnectedOpen"),
                FontFamily = UiFont,
                FontSize = 12,
                Foreground = MutedBrush(),
                Margin = new Thickness(0, 2, 0, 0),
            });
        }
        else if (expanded)
        {
            textStack.Children.Add(new TextBlock
            {
                Text = net.Secured ? Loc.T("flyout.wifiSecured") : Loc.T("flyout.wifiOpen"),
                FontFamily = UiFont,
                FontSize = 12,
                Foreground = MutedBrush(),
                Margin = new Thickness(0, 2, 0, 0),
            });
        }

        rowDock.Children.Add(textStack);
        outerStack.Children.Add(rowDock);

        // Windows 11 Expanded Body
        if (expanded)
        {
            if (!net.Connected)
            {
                // Authentic Windows 11 "Connect automatically" checkbox aligned cleanly under SSID text
                outerStack.Children.Add(BuildWin11Checkbox(Loc.T("flyout.wifiAutoConnect"), _wifiAutoConnect, val =>
                {
                    if (_wifiActionPendingSsid is not null) return;
                    _wifiAutoConnect = val;
                    RenderAndPosition(animateEntrance: false);
                }));

                if (CanEnterWifiPassword(net))
                {
                    var passwordPanel = new StackPanel { Margin = new Thickness(38, 10, 0, 0) };
                    TextBlock? passwordError = null;
                    passwordPanel.Children.Add(new TextBlock
                    {
                        Text = Loc.T("flyout.wifiPassword"),
                        FontFamily = UiFont,
                        FontSize = 12,
                        Foreground = MutedBrush(),
                        Margin = new Thickness(0, 0, 0, 5),
                    });
                    var passwordBox = new PasswordBox
                    {
                        Password = string.Equals(_wifiPasswordSsid, net.Ssid, StringComparison.OrdinalIgnoreCase) ? _wifiPassword : string.Empty,
                        FontFamily = UiFont,
                        FontSize = 13,
                        Foreground = PrimaryBrush(),
                        CaretBrush = Brushes.White,
                        Background = Brushes.Transparent,
                        BorderThickness = new Thickness(0),
                        Padding = new Thickness(8, 4, 8, 4),
                        VerticalContentAlignment = VerticalAlignment.Center,
                        IsEnabled = _wifiActionPendingSsid is null,
                    };
                    var passwordBorder = new Border
                    {
                        Height = 32,
                        CornerRadius = new CornerRadius(4),
                        BorderThickness = new Thickness(1),
                        BorderBrush = new SolidColorBrush(_isDark ? Color.FromArgb(42, 255, 255, 255) : Color.FromArgb(42, 0, 0, 0)),
                        Background = new SolidColorBrush(_isDark ? Color.FromArgb(12, 255, 255, 255) : Color.FromArgb(10, 0, 0, 0)),
                        Child = passwordBox,
                    };
                    passwordBox.PasswordChanged += (_, _) =>
                    {
                        _wifiPassword = passwordBox.Password;
                        _wifiConnectionErrorSsid = null;
                        _wifiConnectionErrorKey = null;
                        if (passwordError is not null)
                        {
                            passwordError.Text = string.Empty;
                        }
                    };
                    _wifiPasswordBox = passwordBox;
                    passwordPanel.Children.Add(passwordBorder);
                    if (string.Equals(_wifiConnectionErrorSsid, net.Ssid, StringComparison.OrdinalIgnoreCase)
                        && _wifiConnectionErrorKey is not null)
                    {
                        passwordError = new TextBlock
                        {
                            Text = Loc.T(_wifiConnectionErrorKey),
                            FontFamily = UiFont,
                            FontSize = 11,
                            Foreground = new SolidColorBrush(Color.FromRgb(255, 105, 97)),
                            Margin = new Thickness(0, 5, 0, 0),
                            TextWrapping = TextWrapping.Wrap,
                        };
                        passwordPanel.Children.Add(passwordError);
                    }
                    outerStack.Children.Add(passwordPanel);
                }
            }

            var actionRow = new DockPanel { Margin = new Thickness(0, 14, 0, 2) };
            bool wifiActionPending = string.Equals(_wifiActionPendingSsid, net.Ssid, StringComparison.OrdinalIgnoreCase);
            bool wifiActionBlocked = _wifiActionPendingSsid is not null;
            UIElement actionBtn = net.Connected
                ? BuildWin11WifiActionButton(Loc.T("flyout.wifiDisconnect"), accent: false, isPending: wifiActionPending, isBlocked: wifiActionBlocked, onClick: () =>
                {
                    if (wifiActionBlocked) return;
                    _controller.SystemStatus.DisconnectWifi();
                    _controller.BroadcastSystemIfChanged(force: true);
                    BeginWifiAction(net.Ssid, shouldBeConnected: false);
                })
                : BuildWin11WifiActionButton(Loc.T("flyout.wifiConnect"), accent: true, isPending: wifiActionPending, isBlocked: wifiActionBlocked, onClick: () =>
                {
                    if (wifiActionBlocked) return;
                    string password = _wifiPasswordBox?.Password ?? string.Empty;
                    bool canEnterPassword = CanEnterWifiPassword(net);
                    bool requestAccepted;
                    if (canEnterPassword && password.Length > 0)
                    {
                        requestAccepted = _controller.SystemStatus.ConnectWifiWithPassword(net, password, _wifiAutoConnect);
                    }
                    else if (net.HasProfile)
                    {
                        requestAccepted = _controller.SystemStatus.ConnectWifiProfile(net.ProfileName);
                    }
                    else if (!net.Secured)
                    {
                        requestAccepted = _controller.SystemStatus.ConnectWifiWithPassword(net, string.Empty, _wifiAutoConnect);
                    }
                    else if (canEnterPassword)
                    {
                        _wifiConnectionErrorSsid = net.Ssid;
                        _wifiConnectionErrorKey = "flyout.wifiPasswordRequired";
                        RenderAndPosition(animateEntrance: false);
                        return;
                    }
                    else
                    {
                        OpenUriAndClose("ms-settings:network-wifi");
                        return;
                    }

                    if (requestAccepted)
                    {
                        _wifiPassword = string.Empty;
                        _wifiConnectionErrorSsid = null;
                        _wifiConnectionErrorKey = null;
                        _controller.BroadcastSystemIfChanged(force: true);
                        BeginWifiAction(net.Ssid, shouldBeConnected: true);
                    }
                    else
                    {
                        _wifiConnectionErrorSsid = net.Ssid;
                        _wifiConnectionErrorKey = "flyout.wifiConnectionFailed";
                        RenderAndPosition(animateEntrance: false);
                    }
                });

            DockPanel.SetDock(actionBtn, Dock.Right);
            actionRow.Children.Add(actionBtn);
            outerStack.Children.Add(actionRow);
        }

        var card = new Border
        {
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(12, expanded ? 12 : 11, 12, expanded ? 12 : 11),
            Margin = new Thickness(0, 0, 0, 4),
            Background = idleBg,
            BorderThickness = new Thickness(1),
            BorderBrush = cardBorder,
            Cursor = expanded ? Cursors.Arrow : Cursors.Hand,
            Child = outerStack,
        };

        if (!expanded)
        {
            card.MouseEnter += (_, _) => card.Background = hoverBg;
            card.MouseLeave += (_, _) => card.Background = idleBg;
            card.MouseLeftButtonUp += (_, _) =>
            {
                if (_wifiActionPendingSsid is not null) return;
                if (!string.Equals(_selectedWifiSsid, net.Ssid, StringComparison.OrdinalIgnoreCase))
                {
                    _wifiPassword = string.Empty;
                    _wifiConnectionErrorSsid = null;
                    _wifiConnectionErrorKey = null;
                }
                _selectedWifiSsid = net.Ssid;
                RenderAndPosition(animateEntrance: false);
            };
        }

        return card;
    }

    private void BeginWifiAction(string ssid, bool shouldBeConnected)
    {
        _wifiActionPendingSsid = ssid;
        RenderAndPosition(animateEntrance: false);
        _ = MonitorWifiActionAsync(ssid, shouldBeConnected);
    }

    private async Task MonitorWifiActionAsync(string ssid, bool shouldBeConnected)
    {
        bool completed = false;
        for (int attempt = 0; attempt < 60; attempt++)
        {
            await Task.Delay(500);
            _controller.SystemStatus.InvalidateNetworkCache();
            var network = _controller.SystemStatus.GetAvailableWifiNetworks()
                .FirstOrDefault(candidate => string.Equals(candidate.Ssid, ssid, StringComparison.OrdinalIgnoreCase));
            if (network?.Connected == shouldBeConnected || (network is null && !shouldBeConnected))
            {
                completed = true;
                break;
            }
        }

        if (!string.Equals(_wifiActionPendingSsid, ssid, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _wifiActionPendingSsid = null;
        if (completed && !shouldBeConnected)
        {
            _selectedWifiSsid = null;
        }
        if (completed)
        {
            _wifiPassword = string.Empty;
            _wifiConnectionErrorSsid = null;
            _wifiConnectionErrorKey = null;
        }
        else if (shouldBeConnected)
        {
            _wifiConnectionErrorSsid = ssid;
            _wifiConnectionErrorKey = "flyout.wifiConnectionFailed";
        }
        _controller.BroadcastSystemIfChanged(force: true);
        if (IsVisible && _currentMode == StatusFlyoutMode.Wifi)
        {
            RenderAndPosition(animateEntrance: false);
        }
    }

    private static bool CanEnterWifiPassword(WifiNetworkInfo network) =>
        network.Secured && (network.AuthAlgorithm is 2 or 4 or 7 or 9 || network.CipherAlgorithm is 1 or 5);

    private UIElement BuildWin11ToggleSwitch(bool isOn, Action<bool> onToggle)
    {
        var trackBg = isOn
            ? AccentBrush()
            : Brushes.Transparent;
        var trackBorder = isOn
            ? AccentBrush()
            : new SolidColorBrush(_isDark ? Color.FromArgb(165, 255, 255, 255) : Color.FromArgb(150, 0, 0, 0));
        var thumbFill = isOn
            ? (_isDark ? new SolidColorBrush(Color.FromRgb(18, 18, 18)) : Brushes.White)
            : new SolidColorBrush(_isDark ? Color.FromArgb(200, 255, 255, 255) : Color.FromArgb(160, 0, 0, 0));

        var thumb = new Border
        {
            Width = 12,
            Height = 12,
            CornerRadius = new CornerRadius(6),
            Background = thumbFill,
            HorizontalAlignment = isOn ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(3, 0, 3, 0),
        };

        var track = new Border
        {
            Width = 40,
            Height = 20,
            CornerRadius = new CornerRadius(10),
            Background = trackBg,
            BorderThickness = new Thickness(1),
            BorderBrush = trackBorder,
            VerticalAlignment = VerticalAlignment.Center,
            Child = thumb,
        };

        var btn = new Button
        {
            Content = track,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            Cursor = Cursors.Hand,
            ToolTip = isOn ? Loc.T("flyout.wifiOn") : Loc.T("flyout.wifiOff"),
            Style = CleanButtonStyle,
        };
        btn.MouseEnter += (_, _) =>
        {
            if (isOn) track.Background = AccentHoverBrush();
            else track.Background = new SolidColorBrush(_isDark ? Color.FromArgb(20, 255, 255, 255) : Color.FromArgb(14, 0, 0, 0));
        };
        btn.MouseLeave += (_, _) => track.Background = trackBg;
        btn.Click += (_, _) => onToggle(!isOn);
        return btn;
    }

    private UIElement BuildWin11Checkbox(string label, bool isChecked, Action<bool> onChanged)
    {
        var box = new Border
        {
            Width = 16,
            Height = 16,
            CornerRadius = new CornerRadius(3.5),
            Background = isChecked ? AccentBrush() : Brushes.Transparent,
            BorderThickness = new Thickness(1),
            BorderBrush = isChecked
                ? AccentBrush()
                : new SolidColorBrush(_isDark ? Color.FromArgb(140, 255, 255, 255) : Color.FromArgb(120, 0, 0, 0)),
            VerticalAlignment = VerticalAlignment.Center,
            Child = isChecked
                ? new TextBlock
                {
                    Text = "\uE73E",
                    FontFamily = FluentIconFont,
                    FontSize = 10,
                    FontWeight = FontWeights.Bold,
                    Foreground = _isDark ? new SolidColorBrush(Color.FromRgb(18, 18, 18)) : Brushes.White,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                }
                : null,
        };

        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(38, 10, 0, 0),
        };
        row.Children.Add(box);
        row.Children.Add(new TextBlock
        {
            Text = label,
            Margin = new Thickness(8, 0, 0, 0),
            FontFamily = UiFont,
            FontSize = 12,
            Foreground = PrimaryBrush(),
            VerticalAlignment = VerticalAlignment.Center,
        });

        var btn = new Button
        {
            Content = row,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Left,
            Cursor = Cursors.Hand,
            Style = CleanButtonStyle,
        };
        btn.Click += (_, _) => onChanged(!isChecked);
        return btn;
    }

    private UIElement BuildWin11WifiActionButton(string label, bool accent, bool isPending, bool isBlocked, Action onClick)
    {
        var idleBg = accent
            ? AccentBrush()
            : new SolidColorBrush(_isDark ? Color.FromArgb(20, 255, 255, 255) : Color.FromArgb(16, 0, 0, 0));
        var hoverBg = accent
            ? AccentHoverBrush()
            : new SolidColorBrush(_isDark ? Color.FromArgb(34, 255, 255, 255) : Color.FromArgb(26, 0, 0, 0));
        var contentBrush = accent
            ? (_isDark ? new SolidColorBrush(Color.FromRgb(18, 18, 18)) : Brushes.White)
            : PrimaryBrush();
        var content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (isPending)
        {
            var spinner = new System.Windows.Shapes.Ellipse
            {
                Width = 13,
                Height = 13,
                Stroke = contentBrush,
                StrokeThickness = 1.5,
                StrokeDashArray = new DoubleCollection { 2, 2 },
                RenderTransformOrigin = new System.Windows.Point(0.5, 0.5),
                RenderTransform = new RotateTransform(),
                Margin = new Thickness(0, 0, 8, 0),
            };
            ((RotateTransform)spinner.RenderTransform).BeginAnimation(
                RotateTransform.AngleProperty,
                new DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(700))
                {
                    RepeatBehavior = RepeatBehavior.Forever,
                });
            content.Children.Add(spinner);
        }
        content.Children.Add(new TextBlock
        {
            Text = label,
            FontFamily = UiFont,
            FontSize = 13,
            FontWeight = accent ? FontWeights.SemiBold : FontWeights.Normal,
            Foreground = contentBrush,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        });

        var box = new Border
        {
            MinWidth = 118,
            Height = 32,
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(16, 0, 16, 0),
            Background = idleBg,
            BorderThickness = new Thickness(accent ? 0 : 1),
            BorderBrush = new SolidColorBrush(_isDark ? Color.FromArgb(26, 255, 255, 255) : Color.FromArgb(24, 0, 0, 0)),
            Child = content,
        };
        var btn = new Button
        {
            Content = box,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            Cursor = isBlocked ? Cursors.Wait : Cursors.Hand,
            IsEnabled = !isBlocked,
            Style = CleanButtonStyle,
        };
        btn.MouseEnter += (_, _) => box.Background = hoverBg;
        btn.MouseLeave += (_, _) => box.Background = idleBg;
        btn.Click += (_, _) => onClick();
        return btn;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // 3. DEDICATED VOLUME & REAL AUDIO OUTPUT DEVICE SWITCHER
    // ─────────────────────────────────────────────────────────────────────────
    private void BuildVolumePanel(SystemStatusDto sys)
    {
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var leftGroup = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        leftGroup.Children.Add(BuildIconButton("\uE72B", Loc.T("flyout.controlCenter"), () => SwitchMode(StatusFlyoutMode.ControlCenter)));
        leftGroup.Children.Add(new TextBlock
        {
            Text = Loc.T("flyout.soundOutput"),
            Margin = new Thickness(8, 0, 0, 0),
            FontFamily = DisplayFont,
            FontSize = 14.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = PrimaryBrush(),
            VerticalAlignment = VerticalAlignment.Center,
        });
        header.Children.Add(leftGroup);
        ContentHost.Children.Add(header);

        // Master Volume Fluent Slider
        ContentHost.Children.Add(BuildFluentSliderRow(
            GetVolumeGlyph(sys.Volume, sys.Muted),
            sys.Muted ? 0 : sys.Volume,
            onValueChanged: val =>
            {
                _controller.SystemStatus.SetVolume(val);
                _controller.BroadcastSystemIfChanged(force: true);
            },
            onIconClick: () =>
            {
                _controller.SystemStatus.ToggleMute();
                _controller.BroadcastSystemIfChanged(force: true);
                RenderAndPosition(animateEntrance: false);
            },
            onChevronClick: null));

        ContentHost.Children.Add(BuildDivider(new Thickness(0, 8, 0, 10)));

        ContentHost.Children.Add(new TextBlock
        {
            Text = Loc.T("flyout.outputDevice"),
            FontFamily = UiFont,
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = MutedBrush(),
            Margin = new Thickness(2, 0, 0, 6),
        });

        var devices = _controller.SystemStatus.GetAudioOutputDevices();
        if (devices.Count == 0)
        {
            ContentHost.Children.Add(new TextBlock
            {
                Text = Loc.T("flyout.noAudioDevices"),
                FontFamily = UiFont,
                FontSize = 12,
                Foreground = MutedBrush(),
                Margin = new Thickness(4, 4, 4, 6),
            });
        }
        else
        {
            var devStack = new StackPanel();
            foreach (var dev in devices)
            {
                devStack.Children.Add(BuildAudioDeviceRow(dev));
            }
            ContentHost.Children.Add(new ScrollViewer
            {
                Content = devStack,
                MaxHeight = 200,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            });
        }

        var footerDock = new DockPanel();
        var rightLink = BuildFooterLink(Loc.T("flyout.soundSettings"), () => OpenUriAndClose("ms-settings:sound"));
        DockPanel.SetDock(rightLink, Dock.Right);
        footerDock.Children.Add(rightLink);
        footerDock.Children.Add(BuildFooterLink(Loc.T("flyout.volumeMixer"), () => OpenUriAndClose("ms-settings:apps-volume")));
        FooterHost.Children.Add(footerDock);
    }

    private UIElement BuildAudioDeviceRow(AudioOutputDeviceInfo dev)
    {
        var idleBg = dev.IsDefault
            ? new SolidColorBrush(_isDark ? Color.FromArgb(24, 255, 255, 255) : Color.FromArgb(14, 0, 0, 0))
            : Brushes.Transparent;
        var hoverBg = new SolidColorBrush(_isDark ? Color.FromArgb(20, 255, 255, 255) : Color.FromArgb(14, 0, 0, 0));

        bool isHeadphone = dev.Name.Contains("Head", StringComparison.OrdinalIgnoreCase)
            || dev.Name.Contains("Kulak", StringComparison.OrdinalIgnoreCase)
            || dev.Name.Contains("Pods", StringComparison.OrdinalIgnoreCase)
            || dev.Name.Contains("Buds", StringComparison.OrdinalIgnoreCase)
            || dev.Name.Contains("Hands-Free", StringComparison.OrdinalIgnoreCase);

        var dock = new DockPanel { LastChildFill = true };

        // Left active accent indicator bar (Windows 11 Fluent selection pill)
        var accentBar = new Border
        {
            Width = 3,
            Height = 16,
            CornerRadius = new CornerRadius(1.5),
            Margin = new Thickness(0, 0, 8, 0),
            Background = dev.IsDefault ? AccentBrush() : Brushes.Transparent,
            VerticalAlignment = VerticalAlignment.Center,
        };
        DockPanel.SetDock(accentBar, Dock.Left);
        dock.Children.Add(accentBar);

        var devIcon = new TextBlock
        {
            Text = isHeadphone ? "\uE7F6" : "\uE7F5",
            FontFamily = FluentIconFont,
            FontSize = 15,
            Foreground = dev.IsDefault ? AccentBrush() : PrimaryBrush(),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0),
        };
        DockPanel.SetDock(devIcon, Dock.Left);
        dock.Children.Add(devIcon);

        if (dev.IsDefault)
        {
            var check = new TextBlock
            {
                Text = "\uE73E",
                FontFamily = FluentIconFont,
                FontSize = 12,
                Foreground = AccentBrush(),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0),
            };
            DockPanel.SetDock(check, Dock.Right);
            dock.Children.Add(check);
        }

        dock.Children.Add(new TextBlock
        {
            Text = dev.Name,
            FontFamily = UiFont,
            FontSize = 12.5,
            FontWeight = dev.IsDefault ? FontWeights.SemiBold : FontWeights.Normal,
            Foreground = PrimaryBrush(),
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        });

        var border = new Border
        {
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(6, 8, 10, 8),
            Margin = new Thickness(0, 0, 0, 3),
            Background = idleBg,
            Child = dock,
        };

        var btn = new Button
        {
            Content = border,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Cursor = Cursors.Hand,
            Style = CleanButtonStyle,
        };
        btn.MouseEnter += (_, _) => { if (!dev.IsDefault) border.Background = hoverBg; };
        btn.MouseLeave += (_, _) => border.Background = idleBg;
        btn.Click += (_, _) =>
        {
            if (!dev.IsDefault && _controller.SystemStatus.SetDefaultAudioOutputDevice(dev.Id))
            {
                _controller.BroadcastSystemIfChanged(force: true);
                RenderAndPosition(animateEntrance: false);
            }
        };
        return btn;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // 4. DEDICATED BATTERY & WINDOWS POWER MODE PANEL
    // ─────────────────────────────────────────────────────────────────────────
    private void BuildBatteryPanel(SystemStatusDto sys)
    {
        var topDock = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };

        var iconBox = new TextBlock
        {
            Text = GetBatteryGlyph(sys.BatteryPercent, sys.BatteryCharging),
            FontFamily = FluentIconFont,
            FontSize = 28,
            Foreground = sys.BatteryPercent <= 20
                ? new SolidColorBrush(Color.FromRgb(244, 63, 94))
                : sys.BatteryCharging
                    ? new SolidColorBrush(Color.FromRgb(52, 211, 153))
                    : PrimaryBrush(),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 12, 0),
        };
        DockPanel.SetDock(iconBox, Dock.Left);
        topDock.Children.Add(iconBox);

        var pctBlock = new TextBlock
        {
            Text = $"{sys.BatteryPercent}%",
            FontFamily = DisplayFont,
            FontSize = 24,
            FontWeight = FontWeights.SemiBold,
            Foreground = PrimaryBrush(),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 12, 0),
        };
        DockPanel.SetDock(pctBlock, Dock.Left);
        topDock.Children.Add(pctBlock);

        var statusStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        statusStack.Children.Add(new TextBlock
        {
            Text = sys.BatteryCharging ? Loc.T("system.charging") : Loc.T("system.onBattery"),
            FontFamily = UiFont,
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = PrimaryBrush(),
        });
        statusStack.Children.Add(new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(sys.BatteryRemainingText) ? Loc.T("system.normalStatus") : sys.BatteryRemainingText,
            FontFamily = UiFont,
            FontSize = 11.5,
            Foreground = MutedBrush(),
        });
        topDock.Children.Add(statusStack);
        ContentHost.Children.Add(topDock);

        // Sleek battery meter
        var track = new Border
        {
            Height = 6,
            CornerRadius = new CornerRadius(3),
            Background = new SolidColorBrush(_isDark ? Color.FromArgb(30, 255, 255, 255) : Color.FromArgb(24, 0, 0, 0)),
            Margin = new Thickness(0, 0, 0, 14),
        };
        var fillBrush = sys.BatteryPercent <= 20
            ? new SolidColorBrush(Color.FromRgb(244, 63, 94))
            : sys.BatteryCharging
                ? new SolidColorBrush(Color.FromRgb(52, 211, 153))
                : AccentBrush();
        track.Child = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            Width = Math.Max(6, 300 * (sys.BatteryPercent / 100.0)),
            CornerRadius = new CornerRadius(3),
            Background = fillBrush,
        };
        ContentHost.Children.Add(track);

        // Windows 11 Power Mode selector (Efficiency / Balanced / Performance)
        ContentHost.Children.Add(new TextBlock
        {
            Text = Loc.T("flyout.powerMode"),
            FontFamily = UiFont,
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = MutedBrush(),
            Margin = new Thickness(2, 0, 0, 6),
        });

        string currentPowerMode = SystemStatusService.GetPowerMode();
        var modeGrid = new UniformGrid { Columns = 3, Margin = new Thickness(0, 0, 0, 12) };
        modeGrid.Children.Add(BuildPowerModeChip(Loc.T("flyout.powerEfficiency"), currentPowerMode == "efficiency", new Thickness(0, 0, 4, 0), () =>
        {
            SystemStatusService.SetPowerMode("efficiency");
            RenderAndPosition(animateEntrance: false);
        }));
        modeGrid.Children.Add(BuildPowerModeChip(Loc.T("flyout.powerBalanced"), currentPowerMode == "balanced", new Thickness(2, 0, 2, 0), () =>
        {
            SystemStatusService.SetPowerMode("balanced");
            RenderAndPosition(animateEntrance: false);
        }));
        modeGrid.Children.Add(BuildPowerModeChip(Loc.T("flyout.powerPerformance"), currentPowerMode == "performance", new Thickness(4, 0, 0, 0), () =>
        {
            SystemStatusService.SetPowerMode("performance");
            RenderAndPosition(animateEntrance: false);
        }));
        ContentHost.Children.Add(modeGrid);

        // Live Brightness Slider
        if (SystemStatusService.TryGetBrightness(out int brightness))
        {
            ContentHost.Children.Add(BuildFluentSliderRow(
                "\uE706",
                brightness,
                onValueChanged: ApplyBrightnessThrottled,
                onIconClick: null,
                onChevronClick: null));
        }

        // Footer: Power settings + Sleep + Lock
        var footerDock = new DockPanel();
        var powerBtns = new StackPanel { Orientation = Orientation.Horizontal };
        powerBtns.Children.Add(BuildIconButton("\uE708", Loc.T("flyout.sleepMode"), () =>
        {
            CloseFlyout();
            Win32Native.SetSuspendState(false, false, false);
        }));
        powerBtns.Children.Add(BuildIconButton("\uE72E", Loc.T("flyout.lockScreen"), () =>
        {
            CloseFlyout();
            Win32Native.LockWorkStation();
        }, marginLeft: 4));
        DockPanel.SetDock(powerBtns, Dock.Right);
        footerDock.Children.Add(powerBtns);
        footerDock.Children.Add(BuildFooterLink(Loc.T("flyout.powerSettings"), () => OpenUriAndClose("ms-settings:powersleep")));
        FooterHost.Children.Add(footerDock);
    }

    private UIElement BuildPowerModeChip(string label, bool selected, Thickness margin, Action onClick)
    {
        var idleBg = selected
            ? AccentBrush()
            : new SolidColorBrush(_isDark ? Color.FromArgb(24, 255, 255, 255) : Color.FromArgb(16, 0, 0, 0));
        var hoverBg = selected
            ? AccentHoverBrush()
            : new SolidColorBrush(_isDark ? Color.FromArgb(38, 255, 255, 255) : Color.FromArgb(26, 0, 0, 0));

        var border = new Border
        {
            Height = 32,
            CornerRadius = new CornerRadius(6),
            Margin = margin,
            Background = idleBg,
            Child = new TextBlock
            {
                Text = label,
                FontFamily = UiFont,
                FontSize = 11.5,
                FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = selected
                    ? (_isDark ? new SolidColorBrush(Color.FromRgb(18, 18, 18)) : Brushes.White)
                    : PrimaryBrush(),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        var btn = new Button
        {
            Content = border,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            Cursor = Cursors.Hand,
            Style = CleanButtonStyle,
        };
        btn.MouseEnter += (_, _) => border.Background = hoverBg;
        btn.MouseLeave += (_, _) => border.Background = idleBg;
        btn.Click += (_, _) => onClick();
        return btn;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // 5. DEDICATED CALENDAR & LIVE CLOCK PANEL
    // ─────────────────────────────────────────────────────────────────────────
    private void BuildCalendarPanel()
    {
        var now = DateTime.Now;
        var culture = Loc.Culture;
        _liveClockText = new TextBlock
        {
            Text = now.ToString("HH:mm:ss", culture),
            FontFamily = DisplayFont,
            FontSize = 26,
            FontWeight = FontWeights.SemiBold,
            Foreground = PrimaryBrush(),
        };
        ContentHost.Children.Add(_liveClockText);

        ContentHost.Children.Add(new TextBlock
        {
            Text = now.ToString("D", culture),
            FontFamily = UiFont,
            FontSize = 12,
            Foreground = MutedBrush(),
            Margin = new Thickness(0, 2, 0, 12),
        });

        ContentHost.Children.Add(BuildDivider(new Thickness(0, 0, 0, 10)));

        var navRow = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var navBtns = new StackPanel { Orientation = Orientation.Horizontal };
        navBtns.Children.Add(BuildIconButton("\uE76B", Loc.T("flyout.prevMonth"), () =>
        {
            _calendarMonth = _calendarMonth.AddMonths(-1);
            RenderAndPosition(animateEntrance: false);
        }));
        navBtns.Children.Add(BuildSmallActionPill(Loc.T("flyout.today"), accent: false, onClick: () =>
        {
            _calendarMonth = new DateTime(DateTime.Now.Year, DateTime.Now.Month, 1);
            RenderAndPosition(animateEntrance: false);
        }));
        navBtns.Children.Add(BuildIconButton("\uE76C", Loc.T("flyout.nextMonth"), () =>
        {
            _calendarMonth = _calendarMonth.AddMonths(1);
            RenderAndPosition(animateEntrance: false);
        }, marginLeft: 2));
        DockPanel.SetDock(navBtns, Dock.Right);
        navRow.Children.Add(navBtns);

        navRow.Children.Add(new TextBlock
        {
            Text = _calendarMonth.ToString("MMMM yyyy", culture),
            FontFamily = UiFont,
            FontSize = 13.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = PrimaryBrush(),
            VerticalAlignment = VerticalAlignment.Center,
        });
        ContentHost.Children.Add(navRow);

        var daysHeader = new UniformGrid { Columns = 7, Margin = new Thickness(0, 0, 0, 4) };
        string[] dayNames = Loc.GetShortWeekdayHeadersMondayFirst();
        foreach (string dn in dayNames)
        {
            daysHeader.Children.Add(new TextBlock
            {
                Text = dn,
                FontFamily = UiFont,
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = MutedBrush(),
                HorizontalAlignment = HorizontalAlignment.Center,
            });
        }
        ContentHost.Children.Add(daysHeader);

        var daysGrid = new UniformGrid { Columns = 7 };
        int offset = ((int)_calendarMonth.DayOfWeek + 6) % 7;
        int daysInMonth = DateTime.DaysInMonth(_calendarMonth.Year, _calendarMonth.Month);
        for (int i = 0; i < offset; i++) daysGrid.Children.Add(new Border { Height = 30 });

        for (int d = 1; d <= daysInMonth; d++)
        {
            bool isToday = _calendarMonth.Year == now.Year && _calendarMonth.Month == now.Month && d == now.Day;
            daysGrid.Children.Add(new Border
            {
                Width = 30,
                Height = 30,
                CornerRadius = new CornerRadius(15),
                Margin = new Thickness(0, 1, 0, 1),
                Background = isToday ? AccentBrush() : Brushes.Transparent,
                Child = new TextBlock
                {
                    Text = d.ToString(CultureInfo.InvariantCulture),
                    FontFamily = UiFont,
                    FontSize = 12,
                    FontWeight = isToday ? FontWeights.SemiBold : FontWeights.Normal,
                    Foreground = isToday
                        ? (_isDark ? new SolidColorBrush(Color.FromRgb(18, 18, 18)) : Brushes.White)
                        : PrimaryBrush(),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
            });
        }
        ContentHost.Children.Add(daysGrid);

        _liveTimerCountdownText = null;
        if (_controller.PinnedStore.Settings.IslandLiveTimer)
        {
            ContentHost.Children.Add(BuildDivider(new Thickness(0, 10, 0, 10)));

            var timerHeader = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            timerHeader.Children.Add(new TextBlock
            {
                Text = "\uE916",
                FontFamily = FluentIconFont,
                FontSize = 13,
                Foreground = PrimaryBrush(),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 7, 0),
            });
            timerHeader.Children.Add(new TextBlock
            {
                Text = Loc.T("timer.quickTitle"),
                FontFamily = UiFont,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = PrimaryBrush(),
                VerticalAlignment = VerticalAlignment.Center,
            });
            ContentHost.Children.Add(timerHeader);

            var activeTimer = _controller.IslandTimer.Current;
            if (!activeTimer.IsActive)
            {
                var presetGrid = new UniformGrid { Columns = 4 };
                int[] presets = { 1, 5, 15, 25 };
                for (int i = 0; i < presets.Length; i++)
                {
                    int mins = presets[i];
                    var margin = new Thickness(i == 0 ? 0 : 3, 0, i == presets.Length - 1 ? 0 : 3, 0);
                    presetGrid.Children.Add(BuildPowerModeChip(
                        Loc.T("timer.minShort", mins),
                        selected: false,
                        margin: margin,
                        onClick: () =>
                        {
                            _controller.IslandTimer.Start(TimeSpan.FromMinutes(mins));
                            CloseFlyout();
                        }));
                }
                ContentHost.Children.Add(presetGrid);
            }
            else
            {
                var activeCard = new Border
                {
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(10, 8, 10, 8),
                    Background = new SolidColorBrush(_isDark ? Color.FromArgb(22, 255, 255, 255) : Color.FromArgb(14, 0, 0, 0)),
                    BorderThickness = new Thickness(1),
                    BorderBrush = new SolidColorBrush(_isDark ? Color.FromArgb(26, 255, 255, 255) : Color.FromArgb(20, 0, 0, 0)),
                };
                var rowDock = new DockPanel { LastChildFill = true };

                var ts = TimeSpan.FromSeconds(Math.Max(0, activeTimer.RemainingSeconds));
                string formatted = ts.Hours > 0
                    ? $"{(int)ts.TotalHours}:{ts.Minutes:D2}:{ts.Seconds:D2}"
                    : $"{ts.Minutes}:{ts.Seconds:D2}";

                _liveTimerCountdownText = new TextBlock
                {
                    Text = activeTimer.IsFinished ? Loc.T("timer.finished") : formatted,
                    FontFamily = DisplayFont,
                    FontSize = 15,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = PrimaryBrush(),
                    VerticalAlignment = VerticalAlignment.Center,
                };
                DockPanel.SetDock(_liveTimerCountdownText, Dock.Left);
                rowDock.Children.Add(_liveTimerCountdownText);

                var btnRow = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                if (!activeTimer.IsFinished)
                {
                    btnRow.Children.Add(BuildSmallActionPill(
                        activeTimer.IsPaused ? Loc.T("timer.resume") : Loc.T("timer.pause"),
                        accent: false,
                        onClick: () =>
                        {
                            _controller.IslandTimer.TogglePause();
                            RenderAndPosition(animateEntrance: false);
                        }));
                    var addWrapper = BuildSmallActionPill(
                        Loc.T("timer.addOneMin"),
                        accent: false,
                        onClick: () =>
                        {
                            _controller.IslandTimer.AddMinutes(1);
                            RenderAndPosition(animateEntrance: false);
                        });
                    if (addWrapper is FrameworkElement fe) fe.Margin = new Thickness(6, 0, 0, 0);
                    btnRow.Children.Add(addWrapper);
                }
                var cancelWrapper = BuildSmallActionPill(
                    activeTimer.IsFinished ? Loc.T("timer.dismiss") : Loc.T("timer.cancel"),
                    accent: false,
                    onClick: () =>
                    {
                        _controller.IslandTimer.Cancel();
                        RenderAndPosition(animateEntrance: false);
                    });
                if (cancelWrapper is FrameworkElement cfe) cfe.Margin = new Thickness(6, 0, 0, 0);
                btnRow.Children.Add(cancelWrapper);

                rowDock.Children.Add(btnRow);
                activeCard.Child = rowDock;
                ContentHost.Children.Add(activeCard);
            }
        }

        var footerDock = new DockPanel();
        var settingsLink = BuildFooterLink(Loc.T("flyout.dateTimeSettings"), () => OpenUriAndClose("ms-settings:dateandtime"));
        DockPanel.SetDock(settingsLink, Dock.Right);
        footerDock.Children.Add(settingsLink);
        footerDock.Children.Add(BuildFooterLink(Loc.T("flyout.windowsNotifications"), () =>
        {
            CloseFlyout();
            Win32Native.SendKeyCombo(Win32Native.VK_LWIN, Win32Native.VK_N);
        }));
        FooterHost.Children.Add(footerDock);
    }

    // ─────────────────────────────────────────────────────────────────────────
    // 6. DEDICATED QUICK SEARCH PANEL
    // ─────────────────────────────────────────────────────────────────────────
    private void BuildSearchPanel()
    {
        EnsureSearchIndex();

        var searchIcon = new TextBlock
        {
            Text = "\uE721",
            FontFamily = FluentIconFont,
            FontSize = 13.5,
            Foreground = AccentBrush(),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(11, 0, 0, 0),
            IsHitTestVisible = false,
        };

        var searchBox = new TextBox
        {
            FontFamily = UiFont,
            FontSize = 13,
            Foreground = PrimaryBrush(),
            CaretBrush = PrimaryBrush(),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(34, 8, 10, 8),
            VerticalContentAlignment = VerticalAlignment.Center,
        };

        var placeholder = new TextBlock
        {
            Text = Loc.T("flyout.searchPlaceholder"),
            FontFamily = UiFont,
            FontSize = 12.5,
            Foreground = MutedBrush(),
            IsHitTestVisible = false,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(36, 0, 10, 0),
        };

        var inputBox = new Border
        {
            CornerRadius = new CornerRadius(18),
            Margin = new Thickness(0, 0, 0, 10),
            Background = new SolidColorBrush(_isDark ? Color.FromArgb(26, 255, 255, 255) : Color.FromArgb(16, 0, 0, 0)),
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(_isDark ? Color.FromArgb(34, 255, 255, 255) : Color.FromArgb(26, 0, 0, 0)),
        };
        var inputGrid = new Grid();
        inputGrid.Children.Add(searchIcon);
        inputGrid.Children.Add(searchBox);
        inputGrid.Children.Add(placeholder);
        inputBox.Child = inputGrid;
        ContentHost.Children.Add(inputBox);

        var resultsStack = new StackPanel();
        ContentHost.Children.Add(new ScrollViewer
        {
            Content = resultsStack,
            MaxHeight = 250,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        });

        List<SearchEntry> currentMatches = new();

        void RefreshResults(string query)
        {
            placeholder.Visibility = string.IsNullOrEmpty(query) ? Visibility.Visible : Visibility.Collapsed;
            resultsStack.Children.Clear();
            string q = query.Trim();
            var index = _cachedSearchIndex ?? new List<SearchEntry>();

            currentMatches = string.IsNullOrEmpty(q)
                ? index.Take(6).ToList()
                : index
                    .Where(e => e.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                        || e.Subtitle.Contains(q, StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(e => e.Name.StartsWith(q, StringComparison.OrdinalIgnoreCase))
                    .ThenBy(e => e.Name.Length)
                    .Take(7)
                    .ToList();

            if (currentMatches.Count == 0)
            {
                resultsStack.Children.Add(new TextBlock
                {
                    Text = Loc.T("flyout.searchNoResults"),
                    FontFamily = UiFont,
                    FontSize = 12,
                    Foreground = MutedBrush(),
                    Margin = new Thickness(6, 6, 6, 6),
                });
                return;
            }

            foreach (var entry in currentMatches)
            {
                resultsStack.Children.Add(BuildSearchRow(entry));
            }
        }

        searchBox.TextChanged += (_, _) => RefreshResults(searchBox.Text);
        searchBox.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                if (currentMatches.Count > 0) LaunchSearchEntry(currentMatches[0]);
                else
                {
                    CloseFlyout();
                    Win32Native.SendKeyCombo(Win32Native.VK_LWIN, Win32Native.VK_S);
                }
            }
        };

        RefreshResults(string.Empty);

        FooterHost.Children.Add(BuildFooterLink(Loc.T("flyout.searchOpenWindows"), () =>
        {
            CloseFlyout();
            Win32Native.SendKeyCombo(Win32Native.VK_LWIN, Win32Native.VK_S);
        }));

        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            searchBox.Focus();
            Keyboard.Focus(searchBox);
        }));
    }

    private UIElement BuildSearchRow(SearchEntry entry)
    {
        var hoverBg = new SolidColorBrush(_isDark ? Color.FromArgb(20, 255, 255, 255) : Color.FromArgb(14, 0, 0, 0));
        var dock = new DockPanel();

        // Frameless app / file / setting icon on the LEFT side (zero box background)
        UIElement leftIcon = BuildSearchEntryIcon(entry);
        DockPanel.SetDock(leftIcon, Dock.Left);
        dock.Children.Add(leftIcon);

        var sub = new TextBlock
        {
            Text = entry.Subtitle,
            FontFamily = UiFont,
            FontSize = 11,
            Foreground = MutedBrush(),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 0, 0),
        };
        DockPanel.SetDock(sub, Dock.Right);
        dock.Children.Add(sub);

        dock.Children.Add(new TextBlock
        {
            Text = entry.Name,
            FontFamily = UiFont,
            FontSize = 12.5,
            Foreground = PrimaryBrush(),
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        });

        var border = new Border
        {
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(8, 6, 10, 6),
            Background = Brushes.Transparent,
            Child = dock,
        };
        var btn = new Button
        {
            Content = border,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Cursor = Cursors.Hand,
            Style = CleanButtonStyle,
        };
        btn.MouseEnter += (_, _) => border.Background = hoverBg;
        btn.MouseLeave += (_, _) => border.Background = Brushes.Transparent;
        btn.Click += (_, _) => LaunchSearchEntry(entry);
        return btn;
    }

    private UIElement BuildSearchEntryIcon(SearchEntry entry)
    {
        var imgSource = GetSearchEntryIconSource(entry);
        if (imgSource != null)
        {
            var img = new Image
            {
                Source = imgSource,
                Width = 20,
                Height = 20,
                Stretch = Stretch.Uniform,
                Margin = new Thickness(0, 0, 10, 0),
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            return img;
        }

        string glyph = entry.FallbackGlyph ?? "\uE7C3";
        return new TextBlock
        {
            Text = glyph,
            Width = 20,
            TextAlignment = TextAlignment.Center,
            FontFamily = FluentIconFont,
            FontSize = 15,
            Foreground = entry.TargetPath.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase)
                ? AccentBrush()
                : PrimaryBrush(),
            Margin = new Thickness(0, 0, 10, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
    }

    private ImageSource? GetSearchEntryIconSource(SearchEntry entry)
    {
        if (entry.TargetPath.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (_searchIconCache.TryGetValue(entry.TargetPath, out var cached))
        {
            return cached;
        }

        ImageSource? extracted = null;
        try
        {
            string resolved = ResolveExecutablePath(entry.TargetPath);
            if (!string.IsNullOrWhiteSpace(resolved) && (File.Exists(resolved) || Directory.Exists(resolved)))
            {
                // Fetch raw base icon via SHGFI_SYSICONINDEX + SHIL_EXTRALARGE (48px) so Windows
                // NEVER paints the .lnk shortcut arrow overlay onto the icon!
                IntPtr idxRes = Win32Native.SHGetFileInfo(
                    resolved,
                    0,
                    out var idxShfi,
                    (uint)Marshal.SizeOf<Win32Native.SHFILEINFO>(),
                    Win32Native.SHGFI_SYSICONINDEX);

                if (idxRes != IntPtr.Zero)
                {
                    extracted = TryExtractCleanSystemIcon(idxShfi.iIcon);
                }

                if (extracted == null)
                {
                    IntPtr ok = Win32Native.SHGetFileInfo(
                        resolved,
                        0,
                        out var shfi,
                        (uint)Marshal.SizeOf<Win32Native.SHFILEINFO>(),
                        Win32Native.SHGFI_ICON | Win32Native.SHGFI_LARGEICON);
                    if (ok != IntPtr.Zero && shfi.hIcon != IntPtr.Zero)
                    {
                        try
                        {
                            var bmp = Imaging.CreateBitmapSourceFromHIcon(
                                shfi.hIcon,
                                Int32Rect.Empty,
                                BitmapSizeOptions.FromEmptyOptions());
                            bmp.Freeze();
                            extracted = bmp;
                        }
                        finally
                        {
                            Win32Native.DestroyIcon(shfi.hIcon);
                        }
                    }
                }
            }
        }
        catch
        {
            // Fall back cleanly to Fluent glyph
        }

        if (_searchIconCache.TryAdd(entry.TargetPath, extracted))
        {
            _searchIconCacheOrder.Enqueue(entry.TargetPath);
        }
        while (_searchIconCache.Count > MaxSearchIconCacheEntries
            && _searchIconCacheOrder.TryDequeue(out string? oldestPath))
        {
            _searchIconCache.Remove(oldestPath);
        }
        return extracted;
    }

    private static ImageSource? TryExtractCleanSystemIcon(int iconIndex)
    {
        Guid iid = typeof(Win32Native.IImageList).GUID;
        if (Win32Native.SHGetImageList(Win32Native.SHIL_EXTRALARGE, ref iid, out var imageList) != 0 || imageList == null)
        {
            return null;
        }

        IntPtr hIcon = IntPtr.Zero;
        try
        {
            if (imageList.GetIcon(iconIndex, Win32Native.ILD_TRANSPARENT, out hIcon) != 0 || hIcon == IntPtr.Zero)
            {
                return null;
            }

            var bmp = Imaging.CreateBitmapSourceFromHIcon(
                hIcon,
                Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            bmp.Freeze();
            return bmp;
        }
        finally
        {
            if (hIcon != IntPtr.Zero) Win32Native.DestroyIcon(hIcon);
            if (Marshal.IsComObject(imageList)) Marshal.ReleaseComObject(imageList);
        }
    }

    private static string ResolveExecutablePath(string target)
    {
        if (Path.IsPathRooted(target)) return target;
        string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        string inWin = Path.Combine(winDir, target);
        if (File.Exists(inWin)) return inWin;
        string inSys32 = Path.Combine(Environment.SystemDirectory, target);
        if (File.Exists(inSys32)) return inSys32;
        return target;
    }

    private void LaunchSearchEntry(SearchEntry entry)
    {
        CloseFlyout();
        try { Process.Start(new ProcessStartInfo { FileName = entry.TargetPath, UseShellExecute = true }); }
        catch { }
    }

    private void EnsureSearchIndex()
    {
        if (_cachedSearchIndex != null) return;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string catSetting = Loc.T("flyout.searchCategorySetting");
        string catSystem = Loc.T("flyout.searchCategorySystem");
        string catApp = Loc.T("flyout.searchCategoryApp");
        string catFolder = Loc.T("flyout.searchCategoryFolder");
        string catDesktop = Loc.T("flyout.searchCategoryDesktop");

        var entries = new List<SearchEntry>
        {
            new(Loc.T("flyout.searchItemWindowsSettings"), catSetting, "ms-settings:", "\uE713"),
            new(Loc.T("flyout.searchItemDisplaySettings"), catSetting, "ms-settings:display", "\uE7F4"),
            new(Loc.T("flyout.searchItemWifiSettings"), catSetting, "ms-settings:network-wifi", "\uE701"),
            new(Loc.T("flyout.searchItemBluetooth"), catSetting, "ms-settings:bluetooth", "\uE702"),
            new(Loc.T("flyout.searchItemSoundSettings"), catSetting, "ms-settings:sound", "\uE767"),
            new(Loc.T("flyout.searchItemPowerSettings"), catSetting, "ms-settings:powersleep", "\uE83F"),
            new(Loc.T("flyout.searchItemPersonalization"), catSetting, "ms-settings:personalization", "\uE771"),
            new(Loc.T("flyout.searchItemTaskManager"), catSystem, "taskmgr.exe", "\uE9D9"),
            new(Loc.T("system.fileExplorer"), catApp, "explorer.exe", "\uE8B7"),
            new(Loc.T("flyout.searchItemNotepad"), catApp, "notepad.exe", "\uE70B"),
            new(Loc.T("flyout.searchItemCalculator"), catApp, "calc.exe", "\uE8EF"),
        };
        foreach (var e in entries) seen.Add(e.Name);

        string[] startMenuRoots =
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu), "Programs"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs"),
        };
        foreach (string root in startMenuRoots)
        {
            if (!Directory.Exists(root)) continue;
            try
            {
                foreach (string file in Directory.EnumerateFiles(root, "*.lnk", SearchOption.AllDirectories))
                {
                    string name = Path.GetFileNameWithoutExtension(file);
                    if (string.IsNullOrWhiteSpace(name) || name.Contains("Uninstall", StringComparison.OrdinalIgnoreCase)) continue;
                    if (seen.Add(name)) entries.Add(new SearchEntry(name, catApp, file));
                }
            }
            catch { }
        }

        string desktopDir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        if (Directory.Exists(desktopDir))
        {
            try
            {
                foreach (string entryPath in Directory.EnumerateFileSystemEntries(desktopDir))
                {
                    string rawName = Path.GetFileName(entryPath);
                    if (string.IsNullOrWhiteSpace(rawName) || rawName.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                    bool isDir = Directory.Exists(entryPath);
                    string display = isDir ? rawName : Path.GetFileNameWithoutExtension(rawName);
                    if (string.IsNullOrWhiteSpace(display)) display = rawName;
                    if (seen.Add(display))
                    {
                        entries.Add(new SearchEntry(display, isDir ? catFolder : catDesktop, entryPath, isDir ? "\uE8B7" : "\uE7C3"));
                    }
                }
            }
            catch { }
        }

        _cachedSearchIndex = entries;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // 7. DEDICATED WINDOWS 11 SYSTEM TRAY OVERFLOW DRAWER (100% Dynamic)
    // ─────────────────────────────────────────────────────────────────────────
    private void BuildSystemTrayPanel()
    {
        var apps = _controller.TrayApps.GetRunningTrayApps();
        string? ownExePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(ownExePath))
        {
            ShellLogger.Error("System tray panel could not resolve the Sertach UI executable path.");
        }
        else
        {
            int ownPid = Environment.ProcessId;
            apps.Insert(0, new TrayAppEntry(
                "Sertach UI",
                "Sertach UI",
                "Sertach UI",
                ownExePath,
                new[] { "Sertach UI", "sertachUI" },
                ownPid,
                new List<int> { ownPid },
                null,
                true));
        }

        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var titleStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        titleStack.Children.Add(new TextBlock
        {
            Text = Loc.T("tray.title"),
            FontFamily = UiFont,
            FontSize = 13.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = PrimaryBrush(),
            VerticalAlignment = VerticalAlignment.Center,
        });
        if (apps.Count > 0)
        {
            titleStack.Children.Add(new TextBlock
            {
                Text = $"•  {apps.Count}",
                Margin = new Thickness(7, 0, 0, 0),
                FontFamily = UiFont,
                FontSize = 11.5,
                Foreground = MutedBrush(),
                VerticalAlignment = VerticalAlignment.Center,
            });
        }
        header.Children.Add(titleStack);
        ContentHost.Children.Add(header);

        if (apps.Count == 0)
        {
            ContentHost.Children.Add(new TextBlock
            {
                Text = Loc.T("tray.empty"),
                FontFamily = UiFont,
                FontSize = 12,
                Foreground = MutedBrush(),
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(8, 16, 8, 18),
            });
        }
        else
        {
            var grid = new WrapPanel { Orientation = Orientation.Horizontal };
            TrayAppEntry? selectedApp = null;

            foreach (var app in apps)
            {
                bool isSelected = !string.IsNullOrEmpty(_selectedTrayExePath)
                    && string.Equals(app.ExecutablePath, _selectedTrayExePath, StringComparison.OrdinalIgnoreCase);
                if (isSelected) selectedApp = app;
                grid.Children.Add(BuildTrayIconTile(app, isSelected));
            }

            ContentHost.Children.Add(new ScrollViewer
            {
                Content = grid,
                MaxHeight = 200,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            });

            // Inline Windows 11 Action Strip when user right-clicks any tray icon
            if (selectedApp != null)
            {
                ContentHost.Children.Add(BuildTraySelectedActionCard(selectedApp));
            }
        }

        var footerDock = new DockPanel();
        var hint = new TextBlock
        {
            Text = Loc.T("tray.rightClickHint"),
            FontFamily = UiFont,
            FontSize = 11,
            Foreground = MutedBrush(),
            VerticalAlignment = VerticalAlignment.Center,
        };
        DockPanel.SetDock(hint, Dock.Right);
        footerDock.Children.Add(hint);
        footerDock.Children.Add(BuildFooterLink(Loc.T("tray.traySettings"), () => OpenUriAndClose("ms-settings:taskbar")));
        FooterHost.Children.Add(footerDock);
    }

    private UIElement BuildTrayIconTile(TrayAppEntry app, bool isSelected)
    {
        var idleBg = isSelected
            ? new SolidColorBrush(_isDark ? Color.FromArgb(30, 255, 255, 255) : Color.FromArgb(20, 0, 0, 0))
            : Brushes.Transparent;
        var hoverBg = new SolidColorBrush(_isDark ? Color.FromArgb(24, 255, 255, 255) : Color.FromArgb(16, 0, 0, 0));
        var borderBrush = isSelected
            ? AccentBrush()
            : Brushes.Transparent;

        UIElement iconEl;
        var iconSrc = _controller.TrayApps.GetTrayAppIcon(app);
        if (iconSrc != null)
        {
            var img = new Image
            {
                Source = iconSrc,
                Width = 18,
                Height = 18,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            iconEl = img;
        }
        else
        {
            iconEl = new TextBlock
            {
                Text = "\uE737",
                FontFamily = FluentIconFont,
                FontSize = 14,
                Foreground = PrimaryBrush(),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
        }

        var tile = new Border
        {
            Width = 40,
            Height = 38,
            Margin = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Background = idleBg,
            BorderThickness = new Thickness(1),
            BorderBrush = borderBrush,
            Cursor = Cursors.Hand,
            ToolTip = app.Tooltip,
            Child = iconEl,
        };

        tile.MouseEnter += (_, _) => { if (!isSelected) tile.Background = hoverBg; };
        tile.MouseLeave += (_, _) => tile.Background = idleBg;
        tile.MouseLeftButtonUp += (_, _) =>
        {
            if (IsOwnTrayEntry(app))
            {
                CloseFlyout();
                _controller.OpenSettingsWindow(0);
                return;
            }

            Win32Native.GetCursorPos(out var clickPt);
            bool inverted = _controller.PinnedStore.Settings.InvertedLayout;
            bool isDark = _isDark;
            var statusRc = _controller.GetStatusBarPhysicalBounds();
            CloseFlyout();
            _ = HandleTrayLeftClickAsync(app, clickPt, inverted, isDark, statusRc);
        };
        tile.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            if (IsOwnTrayEntry(app))
            {
                _selectedTrayExePath = app.ExecutablePath;
                RenderAndPosition(animateEntrance: false);
                return;
            }

            Win32Native.GetCursorPos(out var clickPt);
            _ = HandleTrayRightClickAsync(app, clickPt);
        };
        return tile;
    }

    private static bool IsOwnTrayEntry(TrayAppEntry app) =>
        app.PrimaryPid == Environment.ProcessId;

    private async Task HandleTrayLeftClickAsync(
        TrayAppEntry app,
        Win32Native.POINT clickPt,
        bool inverted,
        bool isDark,
        Win32Native.RECT statusRc)
    {
        Win32Native.AllowSetForegroundWindow(Win32Native.ASFW_ANY);
        bool nativeOk = await _controller.TrayApps.TriggerNativeTrayInteractionAsync(
            app,
            rightClick: false,
            clickPt,
            inverted,
            isDark,
            statusRc);
        if (!nativeOk)
        {
            _controller.TrayApps.ActivateOrWakeApp(app);
        }
    }

    private async Task HandleTrayRightClickAsync(TrayAppEntry app, Win32Native.POINT clickPt)
    {
        // Grant Explorer and the target tray app foreground activation right from our active UI thread
        Win32Native.AllowSetForegroundWindow(Win32Native.ASFW_ANY);

        // Keep SystemTray drawer OPEN while the app's own real native Windows right-click menu opens on top!
        bool inverted = _controller.PinnedStore.Settings.InvertedLayout;
        bool isDark = _isDark;
        var statusRc = _controller.GetStatusBarPhysicalBounds();

        _selectedTrayExePath = null;
        _keepOpenForNativeTrayMenu = true;
        _activeNativeTrayMenuHwnd = IntPtr.Zero;
        _activeNativeTrayMenuRect = default;
        _keepOpenUntilUtc = DateTime.UtcNow.AddMilliseconds(2500);
        _deferredDeactivateTimer.Stop();
        _nativeTrayMenuWatchTimer.Start();

        bool nativeOpened = await _controller.TrayApps.TriggerNativeTrayInteractionAsync(
            app,
            rightClick: true,
            clickPt,
            inverted,
            isDark,
            statusRc,
            onPopupDetected: popupHwnd =>
            {
                // Called IMMEDIATELY in parallel the moment the native menu HWND appears (even while ShowContextMenu blocks!)
                Dispatcher.BeginInvoke(() =>
                {
                    if (_keepOpenForNativeTrayMenu)
                    {
                        _activeNativeTrayMenuHwnd = popupHwnd;
                        Win32Native.GetWindowRect(popupHwnd, out _activeNativeTrayMenuRect);
                        _keepOpenUntilUtc = DateTime.UtcNow.AddMinutes(5);
                    }
                });
            });

        await Dispatcher.InvokeAsync(() =>
        {
            if (nativeOpened)
            {
                if (_activeNativeTrayMenuHwnd == IntPtr.Zero && DateTime.UtcNow.AddMilliseconds(1200) < _keepOpenUntilUtc)
                {
                    _keepOpenUntilUtc = DateTime.UtcNow.AddMilliseconds(1200);
                }
                return;
            }

            // Graceful inline fallback ONLY when app has no live UIA NotifyItemIcon
            _keepOpenForNativeTrayMenu = false;
            _activeNativeTrayMenuHwnd = IntPtr.Zero;
            _nativeTrayMenuWatchTimer.Stop();
            if (IsVisible && _currentMode == StatusFlyoutMode.SystemTray)
            {
                _selectedTrayExePath = app.ExecutablePath;
                RenderAndPosition(animateEntrance: false);
            }
        });
    }

    private UIElement BuildTraySelectedActionCard(TrayAppEntry app)
    {
        var stack = new StackPanel();

        var topRow = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var dismissBtn = BuildIconButton("\uE711", Loc.T("common.hide"), () =>
        {
            _selectedTrayExePath = null;
            RenderAndPosition(animateEntrance: false);
        });
        DockPanel.SetDock(dismissBtn, Dock.Right);
        topRow.Children.Add(dismissBtn);

        var iconSrc = _controller.TrayApps.GetTrayAppIcon(app);
        if (iconSrc != null)
        {
            var img = new Image
            {
                Source = iconSrc,
                Width = 16,
                Height = 16,
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center,
            };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            DockPanel.SetDock(img, Dock.Left);
            topRow.Children.Add(img);
        }

        topRow.Children.Add(new TextBlock
        {
            Text = app.DisplayName,
            FontFamily = UiFont,
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = PrimaryBrush(),
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        });
        stack.Children.Add(topRow);

        var btnGrid = new UniformGrid { Columns = 2 };
        if (IsOwnTrayEntry(app))
        {
            btnGrid.Children.Add(BuildTrayMiniButton("\uE713", Loc.T("tray.sertachUISettings"), accent: true, danger: false, new Thickness(0, 0, 4, 0), () =>
            {
                CloseFlyout();
                _controller.OpenSettingsWindow(0);
            }));
            btnGrid.Children.Add(BuildTrayMiniButton(null, Loc.T("tray.exitRestore"), accent: false, danger: true, new Thickness(4, 0, 0, 0), () =>
            {
                CloseFlyout();
                _controller.RequestShutdown();
            }));
        }
        else
        {
            btnGrid.Children.Add(BuildTrayMiniButton("\uE8A7", Loc.T("common.open"), accent: true, danger: false, new Thickness(0, 0, 4, 0), () =>
            {
                CloseFlyout();
                _controller.TrayApps.ActivateOrWakeApp(app);
            }));
            btnGrid.Children.Add(BuildTrayMiniButton(null, Loc.T("common.close"), accent: false, danger: true, new Thickness(4, 0, 0, 0), () =>
            {
                TrayAppsService.CloseApp(app);
                _selectedTrayExePath = null;
                Dispatcher.InvokeAsync(async () =>
                {
                    await Task.Delay(300);
                    if (IsVisible && _currentMode == StatusFlyoutMode.SystemTray)
                    {
                        RenderAndPosition(animateEntrance: false);
                    }
                });
            }));
        }
        stack.Children.Add(btnGrid);

        return new Border
        {
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 8, 10, 10),
            Margin = new Thickness(0, 10, 0, 0),
            Background = new SolidColorBrush(_isDark ? Color.FromArgb(20, 255, 255, 255) : Color.FromArgb(14, 0, 0, 0)),
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(_isDark ? Color.FromArgb(20, 255, 255, 255) : Color.FromArgb(18, 0, 0, 0)),
            Child = stack,
        };
    }

    private UIElement BuildTrayMiniButton(string? glyph, string label, bool accent, bool danger, Thickness margin, Action onClick)
    {
        var idleBg = accent
            ? new SolidColorBrush(_isDark ? Color.FromArgb(26, 255, 255, 255) : Color.FromArgb(18, 0, 0, 0))
            : danger
                ? new SolidColorBrush(Color.FromRgb(196, 43, 28))
                : new SolidColorBrush(_isDark ? Color.FromArgb(24, 255, 255, 255) : Color.FromArgb(16, 0, 0, 0));
        var hoverBg = accent
            ? new SolidColorBrush(_isDark ? Color.FromArgb(42, 255, 255, 255) : Color.FromArgb(28, 0, 0, 0))
            : danger
                ? new SolidColorBrush(Color.FromRgb(220, 53, 42))
                : new SolidColorBrush(_isDark ? Color.FromArgb(38, 255, 255, 255) : Color.FromArgb(26, 0, 0, 0));
        var borderBrush = danger
            ? new SolidColorBrush(Color.FromArgb(48, 255, 255, 255))
            : new SolidColorBrush(_isDark ? Color.FromArgb(26, 255, 255, 255) : Color.FromArgb(22, 0, 0, 0));
        var fg = danger
            ? Brushes.White
            : PrimaryBrush();

        var inner = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (!string.IsNullOrEmpty(glyph))
        {
            inner.Children.Add(new TextBlock
            {
                Text = glyph,
                FontFamily = FluentIconFont,
                FontSize = danger ? 10.5 : 12,
                Foreground = fg,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0),
            });
        }
        inner.Children.Add(new TextBlock
        {
            Text = label,
            FontFamily = UiFont,
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = fg,
            VerticalAlignment = VerticalAlignment.Center,
        });

        var box = new Border
        {
            Height = 31,
            CornerRadius = new CornerRadius(6),
            Margin = margin,
            Background = idleBg,
            BorderThickness = new Thickness(1),
            BorderBrush = borderBrush,
            Child = inner,
        };
        var btn = new Button
        {
            Content = box,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            Cursor = Cursors.Hand,
            Style = CleanButtonStyle,
        };
        btn.MouseEnter += (_, _) => box.Background = hoverBg;
        btn.MouseLeave += (_, _) => box.Background = idleBg;
        btn.Click += (_, _) => onClick();
        return btn;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // AUTHENTIC WINDOWS 11 FLUENT BUILDING BLOCKS
    // ─────────────────────────────────────────────────────────────────────────
    private UIElement BuildWin11Tile(
        string glyph,
        string label,
        bool active,
        bool hasChevron,
        Thickness margin,
        Action onClick)
    {
        var idleBg = active
            ? AccentBrush()
            : new SolidColorBrush(_isDark ? Color.FromArgb(24, 255, 255, 255) : Color.FromArgb(16, 0, 0, 0));
        var hoverBg = active
            ? AccentHoverBrush()
            : new SolidColorBrush(_isDark ? Color.FromArgb(38, 255, 255, 255) : Color.FromArgb(26, 0, 0, 0));
        var iconFg = active
            ? (_isDark ? new SolidColorBrush(Color.FromRgb(18, 18, 18)) : Brushes.White)
            : PrimaryBrush();

        var pillGrid = new Grid();
        pillGrid.Children.Add(new TextBlock
        {
            Text = glyph,
            FontFamily = FluentIconFont,
            FontSize = 16,
            Foreground = iconFg,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = hasChevron ? new Thickness(0, 0, 18, 0) : new Thickness(0),
        });
        if (hasChevron)
        {
            pillGrid.Children.Add(new Border
            {
                Width = 1,
                Height = 20,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 28, 0),
                Background = active
                    ? new SolidColorBrush(_isDark ? Color.FromArgb(42, 0, 0, 0) : Color.FromArgb(56, 255, 255, 255))
                    : new SolidColorBrush(_isDark ? Color.FromArgb(24, 255, 255, 255) : Color.FromArgb(22, 0, 0, 0)),
            });
            pillGrid.Children.Add(new TextBlock
            {
                Text = "\uE76C",
                FontFamily = FluentIconFont,
                FontSize = 10,
                Foreground = iconFg,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0),
                Opacity = 0.85,
            });
        }

        var tilePill = new Border
        {
            Height = 46,
            CornerRadius = new CornerRadius(6),
            Background = idleBg,
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(_isDark ? Color.FromArgb(16, 255, 255, 255) : Color.FromArgb(14, 0, 0, 0)),
            Child = pillGrid,
        };

        var tileBtn = new Button
        {
            Content = tilePill,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Cursor = Cursors.Hand,
            Style = CleanButtonStyle,
        };
        tileBtn.MouseEnter += (_, _) => tilePill.Background = hoverBg;
        tileBtn.MouseLeave += (_, _) => tilePill.Background = idleBg;
        tileBtn.Click += (_, _) => onClick();

        var wrapper = new StackPanel { Margin = margin };
        wrapper.Children.Add(tileBtn);
        wrapper.Children.Add(new TextBlock
        {
            Text = label,
            Margin = new Thickness(0, 5, 0, 0),
            FontFamily = UiFont,
            FontSize = 11.5,
            Foreground = PrimaryBrush(),
            HorizontalAlignment = HorizontalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        return wrapper;
    }

    private UIElement BuildFluentSliderRow(
        string glyph,
        int initialValue,
        Action<int> onValueChanged,
        Action? onIconClick,
        Action? onChevronClick,
        bool reserveChevronSpace = false)
    {
        var dock = new DockPanel { Margin = new Thickness(0, 5, 0, 5) };

        if (onChevronClick != null)
        {
            var chevBtn = BuildIconButton("\uE76C", "Çıkış aygıtı seç", onChevronClick, marginLeft: 4);
            DockPanel.SetDock(chevBtn, Dock.Right);
            dock.Children.Add(chevBtn);
        }
        else if (reserveChevronSpace)
        {
            var spacer = new Border { Width = 30, Height = 30, Margin = new Thickness(4, 0, 0, 0) };
            DockPanel.SetDock(spacer, Dock.Right);
            dock.Children.Add(spacer);
        }

        var pctText = new TextBlock
        {
            Text = $"{initialValue}",
            Width = 26,
            TextAlignment = TextAlignment.Right,
            FontFamily = UiFont,
            FontSize = 11.5,
            Foreground = MutedBrush(),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(4, 0, 2, 0),
        };
        DockPanel.SetDock(pctText, Dock.Right);
        dock.Children.Add(pctText);

        UIElement leftIcon = onIconClick != null
            ? BuildIconButton(glyph, "Sessize al / aç", onIconClick)
            : new Border
            {
                Width = 30,
                Height = 30,
                Child = new TextBlock
                {
                    Text = glyph,
                    FontFamily = FluentIconFont,
                    FontSize = 15.5,
                    Foreground = PrimaryBrush(),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
            };
        DockPanel.SetDock(leftIcon, Dock.Left);
        dock.Children.Add(leftIcon);

        var slider = new Slider
        {
            Style = (Style)FindResource("Win11FluentSlider"),
            Minimum = 0,
            Maximum = 100,
            Value = Math.Clamp(initialValue, 0, 100),
            Foreground = AccentBrush(),
            BorderBrush = new SolidColorBrush(_isDark ? Color.FromArgb(62, 255, 255, 255) : Color.FromArgb(46, 0, 0, 0)),
            Background = new SolidColorBrush(_isDark ? Color.FromRgb(64, 64, 64) : Colors.White),
            Margin = new Thickness(6, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        slider.ValueChanged += (_, e) =>
        {
            int v = (int)Math.Round(e.NewValue);
            pctText.Text = $"{v}";
            onValueChanged(v);
        };
        dock.Children.Add(slider);

        return dock;
    }

    private UIElement BuildIconButton(
        string glyph,
        string tooltip,
        Action onClick,
        double marginLeft = 0,
        Action<TextBlock>? onIconCreated = null)
    {
        var hoverBg = new SolidColorBrush(_isDark ? Color.FromArgb(24, 255, 255, 255) : Color.FromArgb(16, 0, 0, 0));
        var icon = new TextBlock
        {
            Text = glyph,
            FontFamily = FluentIconFont,
            FontSize = 14,
            Foreground = PrimaryBrush(),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        onIconCreated?.Invoke(icon);
        var box = new Border
        {
            Width = 30,
            Height = 30,
            CornerRadius = new CornerRadius(6),
            Margin = new Thickness(marginLeft, 0, 0, 0),
            Background = Brushes.Transparent,
            Child = icon,
        };
        var btn = new Button
        {
            Content = box,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            ToolTip = tooltip,
            Cursor = Cursors.Hand,
            Style = CleanButtonStyle,
        };
        btn.MouseEnter += (_, _) => box.Background = hoverBg;
        btn.MouseLeave += (_, _) => box.Background = Brushes.Transparent;
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private UIElement BuildSmallActionPill(string text, bool accent, Action onClick)
    {
        var idleBg = accent
            ? AccentBrush()
            : new SolidColorBrush(_isDark ? Color.FromArgb(26, 255, 255, 255) : Color.FromArgb(16, 0, 0, 0));
        var hoverBg = accent
            ? AccentHoverBrush()
            : new SolidColorBrush(_isDark ? Color.FromArgb(40, 255, 255, 255) : Color.FromArgb(26, 0, 0, 0));

        var box = new Border
        {
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(10, 5, 10, 5),
            Margin = new Thickness(6, 0, 0, 0),
            Background = idleBg,
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = text,
                FontFamily = UiFont,
                FontSize = 11.5,
                FontWeight = accent ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = accent
                    ? (_isDark ? new SolidColorBrush(Color.FromRgb(18, 18, 18)) : Brushes.White)
                    : PrimaryBrush(),
            },
        };
        var btn = new Button
        {
            Content = box,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            Cursor = Cursors.Hand,
            Style = CleanButtonStyle,
        };
        btn.MouseEnter += (_, _) => box.Background = hoverBg;
        btn.MouseLeave += (_, _) => box.Background = idleBg;
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private UIElement BuildFooterPillButton(UIElement content, Action onClick)
    {
        var hoverBg = new SolidColorBrush(_isDark ? Color.FromArgb(22, 255, 255, 255) : Color.FromArgb(14, 0, 0, 0));
        var box = new Border
        {
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8, 5, 8, 5),
            Background = Brushes.Transparent,
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = content,
        };
        var btn = new Button
        {
            Content = box,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            Cursor = Cursors.Hand,
            Style = CleanButtonStyle,
        };
        btn.MouseEnter += (_, _) => box.Background = hoverBg;
        btn.MouseLeave += (_, _) => box.Background = Brushes.Transparent;
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private UIElement BuildFooterLink(string text, Action onClick) =>
        BuildFooterPillButton(new TextBlock
        {
            Text = text,
            FontFamily = UiFont,
            FontSize = 12,
            Foreground = PrimaryBrush(),
            VerticalAlignment = VerticalAlignment.Center,
        }, onClick);

    private Border BuildDivider(Thickness margin) => new()
    {
        Height = 1,
        Margin = margin,
        Background = new SolidColorBrush(_isDark ? Color.FromArgb(22, 255, 255, 255) : Color.FromArgb(18, 0, 0, 0)),
    };

    private void SwitchMode(StatusFlyoutMode next)
    {
        if (_currentMode == StatusFlyoutMode.Wifi && next != StatusFlyoutMode.Wifi)
        {
            ClearWifiPassword();
        }
        _currentMode = next;
        RenderAndPosition(animateEntrance: false);
    }

    private void ClearWifiPassword()
    {
        _wifiPasswordBox?.Clear();
        _wifiPasswordBox = null;
        _wifiPassword = string.Empty;
        _wifiPasswordSsid = null;
    }

    private static string GetWifiGlyph(int bars, bool connected)
    {
        if (!connected) return "\uF384"; // Official Windows 11 NetworkOffline (crossed globe)
        return bars switch
        {
            >= 3 => "\uE701",
            2 => "\uE874",
            1 => "\uE873",
            _ => "\uE872",
        };
    }

    private static string GetVolumeGlyph(int volume, bool muted)
    {
        if (muted || volume <= 0) return "\uE74F";
        if (volume < 33) return "\uE993";
        if (volume < 66) return "\uE994";
        return "\uE995";
    }

    private static readonly string[] BatteryGlyphs =
    {
        "\uE850", "\uE851", "\uE852", "\uE853", "\uE854",
        "\uE855", "\uE856", "\uE857", "\uE858", "\uE859", "\uE83F",
    };

    private static readonly string[] BatteryChargingGlyphs =
    {
        "\uE85A", "\uE85B", "\uE85C", "\uE85D", "\uE85E",
        "\uE85F", "\uE860", "\uE861", "\uE862", "\uE83E", "\uEA93",
    };

    private static string GetBatteryGlyph(int pct, bool charging)
    {
        int step = Math.Clamp((pct + 5) / 10, 0, 10);
        return charging ? BatteryChargingGlyphs[step] : BatteryGlyphs[step];
    }

    private SolidColorBrush PrimaryBrush() =>
        new(_isDark ? Color.FromArgb(245, 255, 255, 255) : Color.FromArgb(238, 24, 24, 24));

    private SolidColorBrush MutedBrush() =>
        new(_isDark ? Color.FromArgb(160, 255, 255, 255) : Color.FromArgb(142, 24, 24, 24));

    private SolidColorBrush AccentBrush() =>
        new(_isDark ? Color.FromRgb(96, 205, 255) : Color.FromRgb(0, 103, 192));

    private SolidColorBrush AccentHoverBrush() =>
        new(_isDark ? Color.FromRgb(122, 214, 255) : Color.FromRgb(22, 122, 214));

    private void ApplyBrightnessThrottled(int val)
    {
        var now = DateTime.UtcNow;
        if ((now - _lastBrightnessApplyUtc).TotalMilliseconds < 35) return;
        _lastBrightnessApplyUtc = now;
        SystemStatusService.SetBrightness(val);
    }

    private void OpenUriAndClose(string uri)
    {
        CloseFlyout();
        try { Process.Start(new ProcessStartInfo { FileName = uri, UseShellExecute = true }); }
        catch { }
    }

    private void ApplySurfaceTheme(bool isDark)
    {
        RootSurface.Background = new SolidColorBrush(isDark
            ? Color.FromArgb(196, 36, 36, 36)
            : Color.FromArgb(204, 243, 243, 243));
        FooterSurface.Background = new SolidColorBrush(isDark
            ? Color.FromArgb(224, 28, 28, 28)
            : Color.FromArgb(226, 234, 234, 234));
        FooterSurface.BorderBrush = new SolidColorBrush(isDark
            ? Color.FromArgb(22, 255, 255, 255)
            : Color.FromArgb(18, 0, 0, 0));
    }

    private void ApplyDwmChrome(bool isDark)
    {
        if (_hwnd == IntPtr.Zero) return;

        int darkMode = isDark ? 1 : 0;
        Win32Native.DwmSetWindowAttribute(_hwnd, Win32Native.DWMWA_USE_IMMERSIVE_DARK_MODE, ref darkMode, sizeof(int));

        int corner = Win32Native.DWMWCP_ROUND;
        Win32Native.DwmSetWindowAttribute(_hwnd, Win32Native.DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int));

        int backdrop = Win32Native.DWMSBT_TRANSIENTWINDOW;
        Win32Native.DwmSetWindowAttribute(_hwnd, Win32Native.DWMWA_SYSTEMBACKDROP_TYPE, ref backdrop, sizeof(int));

        int borderColor = isDark ? 0x003D3D3D : 0x00D6D6D6;
        Win32Native.DwmSetWindowAttribute(_hwnd, Win32Native.DWMWA_BORDER_COLOR, ref borderColor, sizeof(int));
    }

    private static Style CreateCleanButtonStyle()
    {
        var style = new Style(typeof(Button));
        var factory = new FrameworkElementFactory(typeof(ContentPresenter));
        var template = new ControlTemplate(typeof(Button)) { VisualTree = factory };
        style.Setters.Add(new Setter(TemplateProperty, template));
        return style;
    }
}
