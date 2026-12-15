using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using HarmonyShell.Native;
using HarmonyShell.Services;
using Brushes = System.Windows.Media.Brushes;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using Cursors = System.Windows.Input.Cursors;
using Orientation = System.Windows.Controls.Orientation;

namespace HarmonyShell.Windows;

public partial class TooltipHudWindow : Window
{
    private readonly DispatcherTimer _autoHideTimer;
    private readonly DispatcherTimer _leaveHideTimer;
    private IntPtr _hwnd;
    private bool _isInteractive;
    private bool _isDark = true;
    private double _lastAnchorDipX;
    private double _lastBarEdgeDipY;
    private bool _lastPlaceBelow;
    private string _activeAppName = string.Empty;
    private List<TrackedWindowInfo> _activeWindows = new();

    public event Action<IntPtr>? WindowActivateRequested;
    public event Action<IntPtr>? WindowCloseRequested;

    public bool IsInteractive => _isInteractive;

    public TooltipHudWindow()
    {
        InitializeComponent();

        _autoHideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1250) };
        _autoHideTimer.Tick += (_, _) =>
        {
            _autoHideTimer.Stop();
            HideImmediate();
        };

        _leaveHideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
        _leaveHideTimer.Tick += (_, _) =>
        {
            _leaveHideTimer.Stop();
            if (!IsMouseOver)
            {
                HideImmediate();
            }
        };

        MouseEnter += (_, _) =>
        {
            _leaveHideTimer.Stop();
        };

        MouseLeave += (_, _) =>
        {
            if (_isInteractive)
            {
                _leaveHideTimer.Interval = TimeSpan.FromMilliseconds(150);
                _leaveHideTimer.Stop();
                _leaveHideTimer.Start();
            }
        };

        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            long ex = Win32Native.GetWindowLongPtr(_hwnd, Win32Native.GWL_EXSTYLE).ToInt64();
            Win32Native.SetWindowLongPtr(
                _hwnd,
                Win32Native.GWL_EXSTYLE,
                new IntPtr(ex | Win32Native.WS_EX_TOOLWINDOW | Win32Native.WS_EX_NOACTIVATE));
        };
    }

    /// <summary>
    /// Simple non-interactive tooltip (pinned non-running shortcut or top-bar icon). No dot.
    /// </summary>
    public void ShowAppTooltip(
        string text,
        double anchorDipX,
        double barEdgeDipY,
        bool isDark,
        bool placeBelow = false)
    {
        _autoHideTimer.Stop();
        _leaveHideTimer.Stop();
        _isInteractive = false;
        IsHitTestVisible = false;
        _activeWindows.Clear();

        ApplyTheme(isDark);
        PillBorder.Padding = new Thickness(11, 6, 11, 6);
        PillBorder.CornerRadius = new CornerRadius(11);

        AppWindowsPanel.Visibility = Visibility.Collapsed;
        SimpleHudPanel.Visibility = Visibility.Visible;
        VolumeBarTrack.Visibility = Visibility.Collapsed;
        SecondaryText.Visibility = Visibility.Collapsed;
        PrimaryText.Text = text;

        PositionAndShow(anchorDipX, barEdgeDipY, placeBelow, gapDip: placeBelow ? 6 : 6);
    }

    /// <summary>
    /// Interactive dock hover panel for a running app:
    /// - Single window: [ X ]  Window Title (no dot)
    /// - Multiple windows: App Name + count header, followed by each open window row with its own left [ X ] button.
    /// </summary>
    internal void ShowRunningAppPanel(
        string appName,
        IReadOnlyList<TrackedWindowInfo> windows,
        double anchorDipX,
        double barEdgeDipY,
        bool isDark)
    {
        if (windows.Count == 0)
        {
            ShowAppTooltip(appName, anchorDipX, barEdgeDipY, isDark, placeBelow: false);
            return;
        }

        _autoHideTimer.Stop();
        _leaveHideTimer.Stop();
        _isInteractive = true;
        IsHitTestVisible = true;
        _isDark = isDark;
        _lastAnchorDipX = anchorDipX;
        _lastBarEdgeDipY = barEdgeDipY;
        _lastPlaceBelow = false;
        _activeAppName = appName;
        _activeWindows = windows.ToList();

        RenderActiveWindowsPanel();
    }

    private void RenderActiveWindowsPanel()
    {
        if (_activeWindows.Count == 0)
        {
            HideImmediate();
            return;
        }

        ApplyTheme(_isDark);
        SimpleHudPanel.Visibility = Visibility.Collapsed;
        AppWindowsPanel.Visibility = Visibility.Visible;
        WindowListStack.Children.Clear();

        bool multi = _activeWindows.Count > 1;
        PillBorder.CornerRadius = new CornerRadius(multi ? 13 : 11);
        PillBorder.Padding = multi
            ? new Thickness(6, 6, 6, 6)
            : new Thickness(5, 4, 10, 4);

        if (multi)
        {
            AppHeaderPanel.Visibility = Visibility.Visible;
            AppHeaderDivider.Visibility = Visibility.Visible;
            AppHeaderTitle.Text = _activeAppName;
            AppHeaderCount.Text = Loc.T("common.windowsCount", _activeWindows.Count);
        }
        else
        {
            AppHeaderPanel.Visibility = Visibility.Collapsed;
            AppHeaderDivider.Visibility = Visibility.Collapsed;
        }

        for (int i = 0; i < _activeWindows.Count; i++)
        {
            var win = _activeWindows[i];
            WindowListStack.Children.Add(BuildWindowRow(win, multi, i > 0));
        }

        PositionAndShow(_lastAnchorDipX, _lastBarEdgeDipY, _lastPlaceBelow, gapDip: 4);
    }

    private UIElement BuildWindowRow(TrackedWindowInfo win, bool multi, bool addTopMargin)
    {
        var rowBgDefault = Brushes.Transparent;
        var rowBgHover = new SolidColorBrush(_isDark
            ? Color.FromArgb(22, 255, 255, 255)
            : Color.FromArgb(16, 0, 0, 0));

        var titleColor = win.Minimized
            ? new SolidColorBrush(_isDark ? Color.FromArgb(170, 255, 255, 255) : Color.FromArgb(150, 24, 24, 24))
            : new SolidColorBrush(_isDark ? Color.FromArgb(245, 255, 255, 255) : Color.FromArgb(240, 24, 24, 24));

        // Left close ("X") button
        var closeIcon = new Path
        {
            Data = Geometry.Parse("M 0,0 L 7,7 M 7,0 L 0,7"),
            Stroke = new SolidColorBrush(_isDark ? Color.FromArgb(180, 255, 255, 255) : Color.FromArgb(165, 24, 24, 24)),
            StrokeThickness = 1.45,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var closeBorder = new Border
        {
            Width = 22,
            Height = 22,
            CornerRadius = new CornerRadius(6),
            Background = Brushes.Transparent,
            Child = closeIcon,
        };

        var closeBtn = new Button
        {
            Content = closeBorder,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            Margin = new Thickness(0, 0, 6, 0),
            Cursor = Cursors.Hand,
            Style = CreateCleanButtonStyle(),
        };

        closeBtn.MouseEnter += (_, _) =>
        {
            closeBorder.Background = new SolidColorBrush(Color.FromArgb(220, 232, 17, 35));
            closeIcon.Stroke = Brushes.White;
        };
        closeBtn.MouseLeave += (_, _) =>
        {
            closeBorder.Background = Brushes.Transparent;
            closeIcon.Stroke = new SolidColorBrush(_isDark ? Color.FromArgb(180, 255, 255, 255) : Color.FromArgb(165, 24, 24, 24));
        };
        closeBtn.Click += (_, e) =>
        {
            e.Handled = true;
            IntPtr hwndToClose = win.Hwnd;
            WindowCloseRequested?.Invoke(hwndToClose);
            _activeWindows.RemoveAll(w => w.Hwnd == hwndToClose);
            RenderActiveWindowsPanel();
        };

        // Window title text
        string displayTitle = string.IsNullOrWhiteSpace(win.Title) ? _activeAppName : win.Title;
        var titleBlock = new TextBlock
        {
            Text = displayTitle,
            FontFamily = new System.Windows.Media.FontFamily("Segoe UI Variable Text, Segoe UI"),
            FontSize = 12,
            FontWeight = (!multi || win.Focused) ? FontWeights.Medium : FontWeights.Normal,
            Foreground = titleColor,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = multi ? 236 : 220,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var titleBtn = new Button
        {
            Content = titleBlock,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(1, 2, 2, 2),
            HorizontalContentAlignment = System.Windows.HorizontalAlignment.Left,
            Cursor = Cursors.Hand,
            Style = CreateCleanButtonStyle(),
        };
        titleBtn.Click += (_, e) =>
        {
            e.Handled = true;
            IntPtr hwndToFocus = win.Hwnd;
            HideImmediate();
            WindowActivateRequested?.Invoke(hwndToFocus);
        };

        var rowGrid = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(closeBtn, Dock.Left);
        rowGrid.Children.Add(closeBtn);
        rowGrid.Children.Add(titleBtn);

        var rowContainer = new Border
        {
            CornerRadius = new CornerRadius(8),
            Padding = multi ? new Thickness(3, 3, 6, 3) : new Thickness(0, 0, 2, 0),
            Margin = addTopMargin ? new Thickness(0, 2, 0, 0) : new Thickness(0),
            Background = rowBgDefault,
            MinWidth = multi ? 226 : 0,
            Child = rowGrid,
        };

        if (multi)
        {
            rowContainer.MouseEnter += (_, _) => rowContainer.Background = rowBgHover;
            rowContainer.MouseLeave += (_, _) => rowContainer.Background = rowBgDefault;
        }

        return rowContainer;
    }

    public void ShowVolumeHud(
        int volume,
        bool muted,
        double anchorDipX,
        double barEdgeDipY,
        bool isDark,
        bool placeBelow = false)
    {
        _leaveHideTimer.Stop();
        _isInteractive = false;
        IsHitTestVisible = false;
        _activeWindows.Clear();

        ApplyTheme(isDark);
        PillBorder.Padding = new Thickness(11, 6, 11, 6);
        PillBorder.CornerRadius = new CornerRadius(11);

        AppWindowsPanel.Visibility = Visibility.Collapsed;
        SimpleHudPanel.Visibility = Visibility.Visible;
        PrimaryText.Text = muted ? Loc.T("system.muted") : Loc.T("system.volume");
        VolumeBarTrack.Visibility = Visibility.Visible;
        VolumeBarFill.Width = Math.Clamp(muted ? 0 : volume, 0, 100) * 0.62;
        SecondaryText.Text = muted ? "0%" : $"{volume}%";
        SecondaryText.Visibility = Visibility.Visible;

        PositionAndShow(anchorDipX, barEdgeDipY, placeBelow, gapDip: 6);

        _autoHideTimer.Stop();
        _autoHideTimer.Start();
    }

    /// <summary>
    /// Called when the pointer leaves a dock/topbar icon: gives a smooth hover bridge for interactive
    /// app panels so the user can glide up onto the X button or multi-window list.
    /// </summary>
    public void RequestDelayedHide()
    {
        if (!IsVisible) return;
        if (_isInteractive)
        {
            if (IsMouseOver) return;
            _leaveHideTimer.Interval = TimeSpan.FromMilliseconds(240);
            _leaveHideTimer.Stop();
            _leaveHideTimer.Start();
        }
        else
        {
            _leaveHideTimer.Interval = TimeSpan.FromMilliseconds(55);
            _leaveHideTimer.Stop();
            _leaveHideTimer.Start();
        }
    }

    public void HideImmediate()
    {
        _autoHideTimer.Stop();
        _leaveHideTimer.Stop();
        _isInteractive = false;
        _activeWindows.Clear();
        if (IsVisible) Hide();
    }

    /// <summary>
    /// Tells IntelliHide to keep the bottom dock revealed while the user is moving between
    /// the dock icon and this interactive hover panel.
    /// </summary>
    internal bool IsKeepingDockOpen(Win32Native.POINT cursorScreenPx)
    {
        if (!IsVisible || !_isInteractive || _hwnd == IntPtr.Zero) return false;
        if (!Win32Native.GetWindowRect(_hwnd, out var rc)) return false;

        bool insideX = cursorScreenPx.X >= rc.Left - 14 && cursorScreenPx.X <= rc.Right + 14;
        bool insideY = _lastPlaceBelow
            ? cursorScreenPx.Y <= rc.Bottom + 8
            : cursorScreenPx.Y >= rc.Top - 8;
        return insideX && insideY;
    }

    private void ApplyTheme(bool isDark)
    {
        if (isDark)
        {
            // Authentic Windows 11 Wi-Fi / Search panel neutral dark charcoal (#242424)
            PillBorder.Background = new SolidColorBrush(Color.FromArgb(240, 36, 36, 36));
            PillBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(26, 255, 255, 255));
            PrimaryText.Foreground = new SolidColorBrush(Color.FromArgb(245, 255, 255, 255));
            SecondaryText.Foreground = new SolidColorBrush(Color.FromArgb(180, 255, 255, 255));
            AppHeaderTitle.Foreground = new SolidColorBrush(Color.FromArgb(165, 255, 255, 255));
            AppHeaderCount.Foreground = new SolidColorBrush(Color.FromArgb(135, 255, 255, 255));
            AppHeaderDivider.Background = new SolidColorBrush(Color.FromArgb(22, 255, 255, 255));
            VolumeBarTrack.Background = new SolidColorBrush(Color.FromArgb(46, 255, 255, 255));
        }
        else
        {
            // Authentic Windows 11 Wi-Fi / Search panel light surface (#F3F3F3)
            PillBorder.Background = new SolidColorBrush(Color.FromArgb(242, 243, 243, 243));
            PillBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(24, 0, 0, 0));
            PrimaryText.Foreground = new SolidColorBrush(Color.FromArgb(238, 24, 24, 24));
            SecondaryText.Foreground = new SolidColorBrush(Color.FromArgb(158, 24, 24, 24));
            AppHeaderTitle.Foreground = new SolidColorBrush(Color.FromArgb(155, 24, 24, 24));
            AppHeaderCount.Foreground = new SolidColorBrush(Color.FromArgb(130, 24, 24, 24));
            AppHeaderDivider.Background = new SolidColorBrush(Color.FromArgb(20, 0, 0, 0));
            VolumeBarTrack.Background = new SolidColorBrush(Color.FromArgb(28, 0, 0, 0));
        }
    }

    private void PositionAndShow(double anchorDipX, double barEdgeDipY, bool placeBelow, double gapDip)
    {
        var mon = MonitorService.GetTargetMonitor();
        if (!IsVisible)
        {
            Show();
        }
        MonitorService.EnsureWindowOnTargetMonitor(this, mon);
        InvalidateMeasure();
        UpdateLayout();

        double w = ActualWidth > 0 ? ActualWidth : 140;
        double h = ActualHeight > 0 ? ActualHeight : 32;
        double minX = mon.DipLeft + 10;
        double minY = mon.DipTop + 10;

        Left = Math.Clamp(anchorDipX - w / 2.0, minX, Math.Max(minX, mon.DipRight - w - 10));
        Top = placeBelow
            ? Math.Clamp(barEdgeDipY + gapDip, minY, Math.Max(minY, mon.DipBottom - h - 10))
            : Math.Max(minY, barEdgeDipY - h - gapDip);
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
