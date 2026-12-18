using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using SertachUI.Native;
using SertachUI.Services;
using Brushes = System.Windows.Media.Brushes;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace SertachUI.Windows;

public sealed class FlyoutMenuAction
{
    public string Label { get; init; } = string.Empty;
    public string? Badge { get; init; }
    public bool IsDanger { get; init; }
    public bool IsSeparatorBefore { get; init; }
    public Action OnClick { get; init; } = static () => { };
}

public partial class FlyoutMenuWindow : Window
{
    private readonly DispatcherTimer _deferredHideTimer;

    public Func<bool>? ShouldDeferDeactivateClose { get; set; }

    public FlyoutMenuWindow()
    {
        InitializeComponent();

        _deferredHideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
        _deferredHideTimer.Tick += (_, _) =>
        {
            _deferredHideTimer.Stop();
            if (IsVisible && !IsActive) Hide();
        };

        SourceInitialized += (_, _) =>
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            long ex = Win32Native.GetWindowLongPtr(hwnd, Win32Native.GWL_EXSTYLE).ToInt64();
            Win32Native.SetWindowLongPtr(hwnd, Win32Native.GWL_EXSTYLE, new IntPtr(ex | Win32Native.WS_EX_TOOLWINDOW));
        };

        Deactivated += (_, _) =>
        {
            if (!IsVisible) return;
            if (ShouldDeferDeactivateClose != null && ShouldDeferDeactivateClose())
            {
                _deferredHideTimer.Stop();
                _deferredHideTimer.Start();
                return;
            }
            _deferredHideTimer.Stop();
            Hide();
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                _deferredHideTimer.Stop();
                Hide();
            }
        };
    }

    public void OpenMenu(
        string header,
        string? headerBadge,
        IReadOnlyList<FlyoutMenuAction> actions,
        double anchorDipX,
        double barEdgeDipY,
        bool isDark,
        bool openBelow = false,
        bool alignLeft = false)
    {
        _deferredHideTimer.Stop();
        MenuStack.Children.Clear();
        ApplyTheme(isDark);

        // Header row
        var headerGrid = new DockPanel
        {
            LastChildFill = false,
            Margin = new Thickness(9, 5, 9, 6),
        };
        var titleBlock = new TextBlock
        {
            Text = header,
            FontFamily = new System.Windows.Media.FontFamily("Segoe UI Variable Text, Segoe UI"),
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(isDark ? Color.FromArgb(155, 255, 255, 255) : Color.FromArgb(145, 15, 23, 42)),
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = 170,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
            TextAlignment = TextAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
        };
        DockPanel.SetDock(titleBlock, Dock.Left);
        headerGrid.Children.Add(titleBlock);

        if (!string.IsNullOrEmpty(headerBadge))
        {
            var badgeBorder = new Border
            {
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(6, 1.5, 6, 1.5),
                Background = new SolidColorBrush(Color.FromArgb(38, 52, 211, 153)),
                HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
                Child = new TextBlock
                {
                    Text = headerBadge,
                    FontSize = 10,
                    FontWeight = FontWeights.Medium,
                    Foreground = new SolidColorBrush(Color.FromRgb(52, 211, 153)),
                },
            };
            DockPanel.SetDock(badgeBorder, Dock.Right);
            headerGrid.Children.Add(badgeBorder);
        }
        MenuStack.Children.Add(headerGrid);

        foreach (var item in actions)
        {
            if (item.IsSeparatorBefore)
            {
                MenuStack.Children.Add(new Border
                {
                    Height = 1,
                    Margin = new Thickness(6, 4, 6, 4),
                    Background = new SolidColorBrush(isDark ? Color.FromArgb(22, 255, 255, 255) : Color.FromArgb(20, 0, 0, 0)),
                });
            }

            MenuStack.Children.Add(BuildMenuItemButton(item, isDark));
        }

        var mon = MonitorService.GetTargetMonitor();
        Show();
        MonitorService.EnsureWindowOnTargetMonitor(this, mon);
        UpdateLayout();

        double w = ActualWidth > 0 ? ActualWidth : 230;
        double h = ActualHeight > 0 ? ActualHeight : 160;
        double minX = mon.DipLeft + 10;
        double minY = mon.DipTop + 10;

        double targetLeft = alignLeft ? anchorDipX : anchorDipX - w / 2.0;
        Left = Math.Clamp(targetLeft, minX, Math.Max(minX, mon.DipRight - w - 10));
        Top = openBelow
            ? Math.Clamp(barEdgeDipY + 5, minY, Math.Max(minY, mon.DipBottom - h - 10))
            : Math.Max(minY, barEdgeDipY - h - 8);
        Activate();
    }

    private Button BuildMenuItemButton(FlyoutMenuAction item, bool isDark)
    {
        var fg = item.IsDanger
            ? new SolidColorBrush(Color.FromRgb(251, 113, 133))
            : new SolidColorBrush(isDark ? Color.FromArgb(238, 255, 255, 255) : Color.FromArgb(232, 15, 23, 42));

        var hoverBg = item.IsDanger
            ? new SolidColorBrush(Color.FromArgb(38, 244, 63, 94))
            : new SolidColorBrush(isDark ? Color.FromArgb(18, 255, 255, 255) : Color.FromArgb(14, 0, 0, 0));

        var row = new DockPanel { LastChildFill = true };
        if (!string.IsNullOrEmpty(item.Badge))
        {
            var badge = new TextBlock
            {
                Text = item.Badge,
                FontSize = 11,
                Margin = new Thickness(12, 0, 0, 0),
                Foreground = new SolidColorBrush(isDark ? Color.FromArgb(140, 255, 255, 255) : Color.FromArgb(135, 15, 23, 42)),
                VerticalAlignment = VerticalAlignment.Center,
            };
            DockPanel.SetDock(badge, Dock.Right);
            row.Children.Add(badge);
        }

        row.Children.Add(new TextBlock
        {
            Text = item.Label,
            FontFamily = new System.Windows.Media.FontFamily("Segoe UI Variable Text, Segoe UI"),
            FontSize = 12.5,
            Foreground = fg,
            VerticalAlignment = VerticalAlignment.Center,
        });

        var border = new Border
        {
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(10, 7, 10, 7),
            Background = Brushes.Transparent,
            Child = row,
        };

        var btn = new Button
        {
            Content = border,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            HorizontalContentAlignment = System.Windows.HorizontalAlignment.Stretch,
            Cursor = System.Windows.Input.Cursors.Hand,
            Style = CreateCleanButtonStyle(),
        };

        btn.MouseEnter += (_, _) => border.Background = hoverBg;
        btn.MouseLeave += (_, _) => border.Background = Brushes.Transparent;
        btn.Click += (_, _) =>
        {
            Hide();
            item.OnClick();
        };

        return btn;
    }

    private static Style CreateCleanButtonStyle()
    {
        var style = new Style(typeof(Button));
        var factory = new FrameworkElementFactory(typeof(ContentPresenter));
        var template = new ControlTemplate(typeof(Button)) { VisualTree = factory };
        style.Setters.Add(new Setter(TemplateProperty, template));
        return style;
    }

    private void ApplyTheme(bool isDark)
    {
        if (isDark)
        {
            // Authentic Windows 11 Quick Settings (Wi-Fi) & Search Dark Acrylic charcoal (#242424)
            CardBorder.Background = new SolidColorBrush(Color.FromArgb(236, 36, 36, 36));
            CardBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(24, 255, 255, 255));
        }
        else
        {
            // Authentic Windows 11 Quick Settings (Wi-Fi) & Search Light Acrylic surface (#F3F3F3)
            CardBorder.Background = new SolidColorBrush(Color.FromArgb(240, 243, 243, 243));
            CardBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(22, 0, 0, 0));
        }
    }
}
