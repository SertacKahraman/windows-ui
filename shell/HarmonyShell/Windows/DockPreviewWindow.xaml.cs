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
using Point = System.Windows.Point;

namespace HarmonyShell.Windows;

/// <summary>
/// Native Windows 11-style live taskbar preview strip powered by DwmRegisterThumbnail.
/// Uses AllowsTransparency="False" + Windows 11 DWMSBT_TRANSIENTWINDOW Acrylic + DWMWCP_ROUND corners
/// so real-time hardware-accelerated 60/120fps window thumbnails render natively, with a red close ("X")
/// button on the top-right of each window card.
/// </summary>
public partial class DockPreviewWindow : Window
{
    private sealed class ThumbnailSlot
    {
        public IntPtr SourceHwnd { get; init; }
        public Border SlotElement { get; init; } = null!;
        public IntPtr ThumbnailHandle { get; set; }
    }

    private readonly DispatcherTimer _leaveHideTimer;
    private readonly List<ThumbnailSlot> _slots = new();
    private IntPtr _hwnd;
    private bool _isDark = true;
    private bool _placeBelow;
    private double _lastAnchorDipX;
    private double _lastBarEdgeDipY;
    private string _activeAppName = string.Empty;
    private List<TrackedWindowInfo> _activeWindows = new();

    public event Action<IntPtr>? WindowActivateRequested;
    public event Action<IntPtr>? WindowCloseRequested;

    public DockPreviewWindow()
    {
        InitializeComponent();

        _leaveHideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(240) };
        _leaveHideTimer.Tick += (_, _) =>
        {
            _leaveHideTimer.Stop();
            if (!IsMouseOver)
            {
                HideImmediate();
            }
        };

        MouseEnter += (_, _) => _leaveHideTimer.Stop();

        MouseLeave += (_, _) =>
        {
            _leaveHideTimer.Interval = TimeSpan.FromMilliseconds(150);
            _leaveHideTimer.Stop();
            _leaveHideTimer.Start();
        };

        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;

            long ex = Win32Native.GetWindowLongPtr(_hwnd, Win32Native.GWL_EXSTYLE).ToInt64();
            Win32Native.SetWindowLongPtr(
                _hwnd,
                Win32Native.GWL_EXSTYLE,
                new IntPtr(ex | Win32Native.WS_EX_TOOLWINDOW | Win32Native.WS_EX_NOACTIVATE));

            if (HwndSource.FromHwnd(_hwnd)?.CompositionTarget != null)
            {
                HwndSource.FromHwnd(_hwnd)!.CompositionTarget!.BackgroundColor = Colors.Transparent;
            }

            var margins = new Win32Native.MARGINS(-1);
            Win32Native.DwmExtendFrameIntoClientArea(_hwnd, ref margins);

            ApplyDwmChrome(_isDark);
        };

        Closed += (_, _) => UnregisterAllThumbnails();
    }

    internal void ShowRunningAppPreviews(
        string appName,
        IReadOnlyList<TrackedWindowInfo> windows,
        double anchorDipX,
        double barEdgeDipY,
        bool isDark,
        bool placeBelow = false)
    {
        if (windows.Count == 0)
        {
            HideImmediate();
            return;
        }

        _leaveHideTimer.Stop();

        // Fast-path: already showing the exact same windows & theme — refresh thumbnail crops without tearing down DWM handles
        if (IsVisible
            && _isDark == isDark
            && _placeBelow == placeBelow
            && Math.Abs(_lastAnchorDipX - anchorDipX) < 2.0
            && _activeWindows.Count == windows.Count
            && _activeWindows.Select(w => w.Hwnd).SequenceEqual(windows.Select(w => w.Hwnd)))
        {
            RegisterAndPositionThumbnails();
            return;
        }

        _isDark = isDark;
        _placeBelow = placeBelow;
        _lastAnchorDipX = anchorDipX;
        _lastBarEdgeDipY = barEdgeDipY;
        _activeAppName = appName;
        _activeWindows = windows.ToList();

        RebuildAndDisplay();
    }

    public void RequestDelayedHide()
    {
        if (!IsVisible || IsMouseOver) return;
        _leaveHideTimer.Interval = TimeSpan.FromMilliseconds(240);
        _leaveHideTimer.Stop();
        _leaveHideTimer.Start();
    }

    public void HideImmediate()
    {
        _leaveHideTimer.Stop();
        UnregisterAllThumbnails();
        _activeWindows.Clear();
        if (IsVisible) Hide();
    }

    internal bool IsKeepingDockOpen(Win32Native.POINT cursorScreenPx)
    {
        if (!IsVisible || _hwnd == IntPtr.Zero) return false;
        if (!Win32Native.GetWindowRect(_hwnd, out var rc)) return false;

        bool insideX = cursorScreenPx.X >= rc.Left - 14 && cursorScreenPx.X <= rc.Right + 14;
        bool insideY = _placeBelow
            ? cursorScreenPx.Y <= rc.Bottom + 8
            : cursorScreenPx.Y >= rc.Top - 8;
        return insideX && insideY;
    }

    private void RebuildAndDisplay()
    {
        UnregisterAllThumbnails();
        CardsStrip.Children.Clear();

        if (_activeWindows.Count == 0)
        {
            HideImmediate();
            return;
        }

        ApplySurfaceTheme(_isDark);

        int count = _activeWindows.Count;
        var mon = MonitorService.GetTargetMonitor();
        double maxTotalWidth = Math.Max(280, mon.DipWidth - 32);
        // Balanced compact live preview cards with tight horizontal margins
        double perCardWidth = count <= 5
            ? 174
            : Math.Clamp((maxTotalWidth - 10 - (count - 1) * 4) / count, 132, 168);
        double thumbHeight = Math.Round((perCardWidth - 4) * 0.565);

        for (int i = 0; i < count; i++)
        {
            var win = _activeWindows[i];
            var (cardElement, slotBorder) = BuildPreviewCard(win, perCardWidth, thumbHeight, addLeftGap: i > 0);
            CardsStrip.Children.Add(cardElement);
            _slots.Add(new ThumbnailSlot
            {
                SourceHwnd = win.Hwnd,
                SlotElement = slotBorder,
            });
        }

        if (!IsVisible)
        {
            Show();
        }
        MonitorService.EnsureWindowOnTargetMonitor(this, mon);
        ApplyDwmChrome(_isDark);

        InvalidateMeasure();
        UpdateLayout();

        double w = ActualWidth > 0 ? ActualWidth : (perCardWidth * count + 12);
        double h = ActualHeight > 0 ? ActualHeight : (thumbHeight + 34);
        double minX = mon.DipLeft + 10;
        double minY = mon.DipTop + 10;

        Left = Math.Clamp(_lastAnchorDipX - w / 2.0, minX, Math.Max(minX, mon.DipRight - w - 10));
        Top = _placeBelow
            ? Math.Clamp(_lastBarEdgeDipY + 4, minY, Math.Max(minY, mon.DipBottom - h - 10))
            : Math.Max(minY, _lastBarEdgeDipY - h - 4);

        // Sync live DWM thumbnails immediately and once more after layout render pass
        RegisterAndPositionThumbnails();
        Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(RegisterAndPositionThumbnails));
    }

    private (UIElement Card, Border PreviewSlot) BuildPreviewCard(
        TrackedWindowInfo win,
        double cardWidth,
        double thumbHeight,
        bool addLeftGap)
    {
        var cardBgDefault = win.Focused
            ? new SolidColorBrush(_isDark ? Color.FromArgb(18, 255, 255, 255) : Color.FromArgb(14, 0, 0, 0))
            : Brushes.Transparent;
        var cardBgHover = new SolidColorBrush(_isDark
            ? Color.FromArgb(26, 255, 255, 255)
            : Color.FromArgb(18, 0, 0, 0));

        var cardBorderDefault = win.Focused
            ? new SolidColorBrush(_isDark ? Color.FromArgb(42, 255, 255, 255) : Color.FromArgb(32, 0, 0, 0))
            : new SolidColorBrush(Colors.Transparent);
        var cardBorderHover = new SolidColorBrush(_isDark
            ? Color.FromArgb(62, 255, 255, 255)
            : Color.FromArgb(46, 0, 0, 0));

        // Red Close ("X") button pinned to the RIGHT side of card header
        var redIdle = new SolidColorBrush(Color.FromRgb(217, 43, 58));   // #D92B3A crisp red
        var redHover = new SolidColorBrush(Color.FromRgb(242, 56, 72));  // #F23848 bright red hover

        var closeGlyph = new Path
        {
            Data = Geometry.Parse("M 0,0 L 6,6 M 6,0 L 0,6"),
            Stroke = Brushes.White,
            StrokeThickness = 1.4,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var closeBox = new Border
        {
            Width = 18,
            Height = 18,
            CornerRadius = new CornerRadius(4.5),
            Background = redIdle,
            Child = closeGlyph,
        };

        var closeBtn = new Button
        {
            Content = closeBox,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            Margin = new Thickness(5, 0, 0, 0),
            Cursor = Cursors.Hand,
            Style = CreateCleanButtonStyle(),
        };
        closeBtn.MouseEnter += (_, _) => closeBox.Background = redHover;
        closeBtn.MouseLeave += (_, _) => closeBox.Background = redIdle;
        closeBtn.Click += (_, e) =>
        {
            e.Handled = true;
            IntPtr hwndToClose = win.Hwnd;
            WindowCloseRequested?.Invoke(hwndToClose);
            _activeWindows.RemoveAll(w => w.Hwnd == hwndToClose);
            RebuildAndDisplay();
        };

        // Window title on the LEFT side of card header
        string displayTitle = string.IsNullOrWhiteSpace(win.Title) ? _activeAppName : win.Title;
        var titleBlock = new TextBlock
        {
            Text = displayTitle,
            FontFamily = new System.Windows.Media.FontFamily("Segoe UI Variable Text, Segoe UI"),
            FontSize = 11,
            FontWeight = win.Focused ? FontWeights.SemiBold : FontWeights.Medium,
            Foreground = new SolidColorBrush(_isDark
                ? Color.FromArgb(win.Minimized ? (byte)190 : (byte)245, 255, 255, 255)
                : Color.FromArgb(win.Minimized ? (byte)165 : (byte)238, 24, 24, 24)),
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var headerDock = new DockPanel
        {
            Height = 20,
            Margin = new Thickness(2, 0, 1, 4),
            LastChildFill = true,
        };
        DockPanel.SetDock(closeBtn, Dock.Right);
        headerDock.Children.Add(closeBtn);
        headerDock.Children.Add(titleBlock);

        // Live DWM thumbnail slot below header
        var previewSlot = new Border
        {
            Height = thumbHeight,
            CornerRadius = new CornerRadius(5),
            Background = new SolidColorBrush(_isDark
                ? Color.FromArgb(225, 18, 18, 18)
                : Color.FromArgb(220, 224, 224, 224)),
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(_isDark
                ? Color.FromArgb(22, 255, 255, 255)
                : Color.FromArgb(18, 0, 0, 0)),
        };

        var cardStack = new StackPanel();
        cardStack.Children.Add(headerDock);
        cardStack.Children.Add(previewSlot);

        var cardBorder = new Border
        {
            Width = cardWidth,
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(2, 3, 2, 3),
            Margin = addLeftGap ? new Thickness(4, 0, 0, 0) : new Thickness(0),
            Background = cardBgDefault,
            BorderThickness = new Thickness(1),
            BorderBrush = cardBorderDefault,
            Cursor = Cursors.Hand,
            Child = cardStack,
        };

        cardBorder.MouseEnter += (_, _) =>
        {
            cardBorder.Background = cardBgHover;
            cardBorder.BorderBrush = cardBorderHover;
        };
        cardBorder.MouseLeave += (_, _) =>
        {
            cardBorder.Background = cardBgDefault;
            cardBorder.BorderBrush = cardBorderDefault;
        };
        cardBorder.MouseLeftButtonUp += (_, e) =>
        {
            if (e.Handled) return;
            IntPtr hwndToFocus = win.Hwnd;
            HideImmediate();
            WindowActivateRequested?.Invoke(hwndToFocus);
        };

        return (cardBorder, previewSlot);
    }

    private void RegisterAndPositionThumbnails()
    {
        if (!IsVisible || _hwnd == IntPtr.Zero || _slots.Count == 0) return;

        var dpi = VisualTreeHelper.GetDpi(this);
        double scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
        double scaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;

        foreach (var slot in _slots)
        {
            if (slot.SourceHwnd == IntPtr.Zero || slot.SlotElement.ActualWidth <= 2 || slot.SlotElement.ActualHeight <= 2)
            {
                continue;
            }

            if (slot.ThumbnailHandle == IntPtr.Zero)
            {
                int hr = Win32Native.DwmRegisterThumbnail(_hwnd, slot.SourceHwnd, out IntPtr hThumb);
                if (hr != 0 || hThumb == IntPtr.Zero) continue;
                slot.ThumbnailHandle = hThumb;
            }

            Point originDip;
            try
            {
                originDip = slot.SlotElement.TransformToAncestor(this).Transform(new Point(0, 0));
            }
            catch
            {
                continue;
            }

            // Inset by 1 DIP inside the subtle slot border for crisp framing
            int slotLeft = (int)Math.Round((originDip.X + 1) * scaleX);
            int slotTop = (int)Math.Round((originDip.Y + 1) * scaleY);
            int slotW = Math.Max(4, (int)Math.Round((slot.SlotElement.ActualWidth - 2) * scaleX));
            int slotH = Math.Max(4, (int)Math.Round((slot.SlotElement.ActualHeight - 2) * scaleY));

            // Always fill the entire preview slot edge-to-edge (UniformToFill cover crop via rcSource)
            // so resizing a window narrower/shorter never shrinks the preview or leaves black bars.
            var destRect = new Win32Native.RECT
            {
                Left = slotLeft,
                Top = slotTop,
                Right = slotLeft + slotW,
                Bottom = slotTop + slotH,
            };

            uint flags = Win32Native.DWM_TNP_RECTDESTINATION
                | Win32Native.DWM_TNP_OPACITY
                | Win32Native.DWM_TNP_VISIBLE
                | Win32Native.DWM_TNP_SOURCECLIENTAREAONLY;
            Win32Native.RECT srcRect = default;

            if (Win32Native.DwmQueryThumbnailSourceSize(slot.ThumbnailHandle, out var srcSize) == 0
                && srcSize.x > 0 && srcSize.y > 0)
            {
                double slotAspect = (double)slotW / slotH;
                double srcAspect = (double)srcSize.x / srcSize.y;

                int cropX = 0;
                int cropY = 0;
                int cropW = srcSize.x;
                int cropH = srcSize.y;

                if (srcAspect < slotAspect)
                {
                    // Source window is narrower/taller than preview slot: keep full width, anchor top so tabs/header stay visible
                    cropH = Math.Clamp((int)Math.Round(srcSize.x / slotAspect), 1, srcSize.y);
                    cropY = 0;
                }
                else if (srcAspect > slotAspect)
                {
                    // Source window is wider/shorter than preview slot: keep full height, center horizontally
                    cropW = Math.Clamp((int)Math.Round(srcSize.y * slotAspect), 1, srcSize.x);
                    cropX = Math.Max(0, (srcSize.x - cropW) / 2);
                }

                srcRect = new Win32Native.RECT
                {
                    Left = cropX,
                    Top = cropY,
                    Right = cropX + cropW,
                    Bottom = cropY + cropH,
                };
                flags |= Win32Native.DWM_TNP_RECTSOURCE;
            }

            var props = new Win32Native.DWM_THUMBNAIL_PROPERTIES
            {
                dwFlags = flags,
                rcDestination = destRect,
                rcSource = srcRect,
                opacity = 255,
                fVisible = true,
                fSourceClientAreaOnly = false,
            };

            Win32Native.DwmUpdateThumbnailProperties(slot.ThumbnailHandle, ref props);
        }
    }

    private void UnregisterAllThumbnails()
    {
        foreach (var slot in _slots)
        {
            if (slot.ThumbnailHandle != IntPtr.Zero)
            {
                Win32Native.DwmUnregisterThumbnail(slot.ThumbnailHandle);
                slot.ThumbnailHandle = IntPtr.Zero;
            }
        }
        _slots.Clear();
    }

    private void ApplySurfaceTheme(bool isDark)
    {
        // Translucent Windows 11 Wi-Fi / Search Acrylic tint layered over DWMSBT_TRANSIENTWINDOW
        RootSurface.Background = new SolidColorBrush(isDark
            ? Color.FromArgb(168, 36, 36, 36)
            : Color.FromArgb(175, 243, 243, 243));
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

        // Subtle Windows 11 flyout border hairline (COLORREF = 0x00BBGGRR)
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
