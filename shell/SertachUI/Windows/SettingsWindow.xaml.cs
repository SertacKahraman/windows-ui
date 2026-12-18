using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using SertachUI.Native;
using SertachUI.Services;
using Brushes = System.Windows.Media.Brushes;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using Cursors = System.Windows.Input.Cursors;
using FontFamily = System.Windows.Media.FontFamily;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Orientation = System.Windows.Controls.Orientation;

namespace SertachUI.Windows;

/// <summary>
/// Pure native WPF Windows 11 Fluent Settings window (zero extra WebView2 processes, Mica backdrop,
/// DWMWCP_ROUND corners, 0% idle CPU when closed, real HKCU\...\Run autostart & live JSON i18n).
/// </summary>
public partial class SettingsWindow : Window
{
    private enum SettingsTab
    {
        General = 0,
        Appearance = 1,
        DockDesktop = 2,
        About = 3,
    }

    private static readonly FontFamily UiFont = new("Segoe UI Variable Text, Segoe UI");
    private static readonly FontFamily DisplayFont = new("Segoe UI Variable Display, Segoe UI");
    private static readonly FontFamily FluentIconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    private static readonly FontFamily MonoFont = new("Cascadia Mono, Consolas");
    private static readonly Style CleanButtonStyle = CreateCleanButtonStyle();

    private readonly ShellController _controller;
    private readonly DispatcherTimer _telemetryTimer;

    private IntPtr _hwnd;
    private SettingsTab _activeTab = SettingsTab.General;
    private bool _isDark = true;
    private bool _languagePickerExpanded;
    private TextBlock? _ramMetricText;
    private TextBlock? _dockMetricText;
    private TextBlock? _desktopMetricText;
    private TextBlock? _uptimeMetricText;
    private string? _statusToastText;

    internal SettingsWindow(ShellController controller, int initialTabIndex = 0)
    {
        InitializeComponent();
        _controller = controller;
        _activeTab = Enum.IsDefined(typeof(SettingsTab), initialTabIndex)
            ? (SettingsTab)initialTabIndex
            : SettingsTab.General;

        _telemetryTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
        _telemetryTimer.Tick += (_, _) => UpdateTelemetryMetrics();

        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            if (HwndSource.FromHwnd(_hwnd)?.CompositionTarget != null)
            {
                HwndSource.FromHwnd(_hwnd)!.CompositionTarget!.BackgroundColor = Colors.Transparent;
            }
            var margins = new Win32Native.MARGINS(-1);
            Win32Native.DwmExtendFrameIntoClientArea(_hwnd, ref margins);
            ApplyWindowThemeAndChrome();
        };

        Closed += (_, _) =>
        {
            _telemetryTimer.Stop();
        };

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                Close();
            }
        };

        RefreshView();
    }

    public void SelectTab(int tabIndex)
    {
        if (Enum.IsDefined(typeof(SettingsTab), tabIndex))
        {
            _activeTab = (SettingsTab)tabIndex;
            RefreshView();
        }
    }

    public void RefreshView()
    {
        _isDark = ResolveWindowDarkTheme();
        FlowDirection = Loc.IsRtl ? System.Windows.FlowDirection.RightToLeft : System.Windows.FlowDirection.LeftToRight;
        Title = Loc.T("settings.title");
        TitleText.Text = Loc.T("settings.title");
        NavSectionHeading.Text = Loc.T("settings.title");
        SidebarStatusText.Text = Loc.T("settings.sidebarStatus");
        MinimizeBtn.ToolTip = Loc.T("common.minimize");
        CloseBtn.ToolTip = Loc.T("common.close");
        ApplyWindowThemeAndChrome();
        BuildNavRail();
        BuildActivePage();
    }

    private bool ResolveWindowDarkTheme()
    {
        string theme = _controller.PinnedStore.Settings.Theme ?? "adaptive";
        if (theme.Equals("light", StringComparison.OrdinalIgnoreCase)) return false;
        if (theme.Equals("dark", StringComparison.OrdinalIgnoreCase)) return true;
        return !SystemStatusService.ReadSystemUsesLightTheme();
    }

    private void ApplyWindowThemeAndChrome()
    {
        RootBackdrop.Background = new SolidColorBrush(_isDark
            ? Color.FromArgb(246, 22, 23, 28)
            : Color.FromArgb(248, 242, 245, 250));
        RootBackdrop.BorderBrush = new SolidColorBrush(_isDark
            ? Color.FromArgb(32, 255, 255, 255)
            : Color.FromArgb(24, 0, 0, 0));

        SidebarPane.Background = new SolidColorBrush(_isDark
            ? Color.FromArgb(250, 18, 19, 24)
            : Color.FromArgb(242, 237, 240, 246));
        SidebarPane.BorderBrush = new SolidColorBrush(_isDark
            ? Color.FromArgb(20, 255, 255, 255)
            : Color.FromArgb(20, 0, 0, 0));

        ContentPane.Background = new SolidColorBrush(_isDark
            ? Color.FromArgb(238, 22, 23, 28)
            : Color.FromArgb(232, 247, 248, 251));
        ContentPane.BorderBrush = new SolidColorBrush(_isDark
            ? Color.FromArgb(16, 255, 255, 255)
            : Color.FromArgb(18, 0, 0, 0));

        SidebarFooter.Background = new SolidColorBrush(_isDark
            ? Color.FromArgb(14, 255, 255, 255)
            : Color.FromArgb(172, 255, 255, 255));
        SidebarFooter.BorderBrush = new SolidColorBrush(_isDark
            ? Color.FromArgb(24, 255, 255, 255)
            : Color.FromArgb(20, 0, 0, 0));

        TitleText.Foreground = PrimaryBrush();
        NavSectionHeading.Foreground = MutedBrush();
        SidebarStatusText.Foreground = MutedBrush();
        MinimizeBtn.Foreground = PrimaryBrush();
        CloseBtn.Foreground = PrimaryBrush();
        BrandBadge.Background = AccentBrush();

        MinimizeBtn.MouseEnter -= Minimize_MouseEnter;
        MinimizeBtn.MouseLeave -= Minimize_MouseLeave;
        MinimizeBtn.MouseEnter += Minimize_MouseEnter;
        MinimizeBtn.MouseLeave += Minimize_MouseLeave;

        if (_hwnd == IntPtr.Zero) return;

        int darkMode = _isDark ? 1 : 0;
        Win32Native.DwmSetWindowAttribute(_hwnd, Win32Native.DWMWA_USE_IMMERSIVE_DARK_MODE, ref darkMode, sizeof(int));

        int corner = Win32Native.DWMWCP_ROUND;
        Win32Native.DwmSetWindowAttribute(_hwnd, Win32Native.DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int));

        int borderColor = _isDark ? 0x003D3D3D : 0x00D4D4D4;
        Win32Native.DwmSetWindowAttribute(_hwnd, Win32Native.DWMWA_BORDER_COLOR, ref borderColor, sizeof(int));

        int mica = Win32Native.DWMSBT_MAINWINDOW;
        if (Win32Native.DwmSetWindowAttribute(_hwnd, Win32Native.DWMWA_SYSTEMBACKDROP_TYPE, ref mica, sizeof(int)) != 0)
        {
            int acrylic = Win32Native.DWMSBT_TRANSIENTWINDOW;
            Win32Native.DwmSetWindowAttribute(_hwnd, Win32Native.DWMWA_SYSTEMBACKDROP_TYPE, ref acrylic, sizeof(int));
        }
    }

    private void Minimize_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        MinimizeBtn.Background = new SolidColorBrush(_isDark ? Color.FromArgb(24, 255, 255, 255) : Color.FromArgb(18, 0, 0, 0));
    }

    private void Minimize_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        MinimizeBtn.Background = Brushes.Transparent;
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            try { DragMove(); } catch { }
        }
    }

    private void MinimizeBtn_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void CloseBtn_Click(object sender, RoutedEventArgs e) => Close();

    // ─────────────────────────────────────────────────────────────────────────
    // LEFT NAVIGATION RAIL
    // ─────────────────────────────────────────────────────────────────────────
    private void BuildNavRail()
    {
        NavRailHost.Children.Clear();

        (SettingsTab Tab, string Glyph, string Label)[] items =
        {
            (SettingsTab.General, "\uE713", Loc.T("settings.tab.general")),
            (SettingsTab.Appearance, "\uE771", Loc.T("settings.tab.appearance")),
            (SettingsTab.DockDesktop, "\uE7F4", Loc.T("settings.tab.dockDesktop")),
            (SettingsTab.About, "\uE946", Loc.T("settings.tab.about")),
        };

        foreach (var item in items)
        {
            bool selected = item.Tab == _activeTab;
            var idleBg = selected
                ? new SolidColorBrush(_isDark ? Color.FromArgb(24, 255, 255, 255) : Color.FromArgb(210, 255, 255, 255))
                : Brushes.Transparent;
            var hoverBg = new SolidColorBrush(_isDark ? Color.FromArgb(14, 255, 255, 255) : Color.FromArgb(180, 255, 255, 255));

            var grid = new Grid { Height = 42 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            if (selected)
            {
                var indicator = new Border
                {
                    Width = 3,
                    Height = 20,
                    CornerRadius = new CornerRadius(2),
                    Background = AccentBrush(),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                Grid.SetColumn(indicator, 0);
                grid.Children.Add(indicator);
            }

            var glyph = new TextBlock
            {
                Text = item.Glyph,
                FontFamily = FluentIconFont,
                FontSize = 15,
                Foreground = selected ? AccentBrush() : PrimaryBrush(),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            var iconTile = new Border
            {
                Width = 30,
                Height = 30,
                CornerRadius = new CornerRadius(9),
                Background = selected
                    ? new SolidColorBrush(_isDark ? Color.FromArgb(32, 96, 205, 255) : Color.FromArgb(28, 0, 103, 192))
                    : Brushes.Transparent,
                Child = glyph,
            };
            Grid.SetColumn(iconTile, 1);
            grid.Children.Add(iconTile);

            var label = new TextBlock
            {
                Text = item.Label,
                FontFamily = UiFont,
                FontSize = 13,
                FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = selected ? PrimaryBrush() : MutedBrush(),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 8, 0),
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            Grid.SetColumn(label, 2);
            grid.Children.Add(label);

            var border = new Border
            {
                CornerRadius = new CornerRadius(10),
                Margin = new Thickness(0, 0, 0, 4),
                Padding = new Thickness(4, 0, 8, 0),
                Background = idleBg,
                Child = grid,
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
            btn.MouseEnter += (_, _) => { if (!selected) border.Background = hoverBg; };
            btn.MouseLeave += (_, _) => border.Background = idleBg;
            btn.Click += (_, _) =>
            {
                if (_activeTab != item.Tab)
                {
                    _activeTab = item.Tab;
                    _statusToastText = null;
                    ContentScroll.ScrollToTop();
                    BuildNavRail();
                    BuildActivePage();
                }
            };

            NavRailHost.Children.Add(btn);
        }
    }

    private void BuildActivePage()
    {
        _telemetryTimer.Stop();
        _ramMetricText = null;
        _dockMetricText = null;
        _desktopMetricText = null;
        _uptimeMetricText = null;
        PageContentHost.Children.Clear();

        switch (_activeTab)
        {
            case SettingsTab.General:
                BuildGeneralPage();
                break;
            case SettingsTab.Appearance:
                BuildAppearancePage();
                break;
            case SettingsTab.DockDesktop:
                BuildDockDesktopPage();
                break;
            case SettingsTab.About:
                BuildAboutPage();
                UpdateTelemetryMetrics();
                _telemetryTimer.Start();
                break;
        }
    }

    // ─────────────────────────────────────────────────────────────────────────
    // TAB 1: GENERAL & STARTUP (with Live Multi-Language Picker)
    // ─────────────────────────────────────────────────────────────────────────
    private void BuildGeneralPage()
    {
        AddPageHeader(
            Loc.T("settings.tab.general"),
            Loc.T("settings.general.subtitle"));

        // 1. Live Multi-Language Selector Card
        PageContentHost.Children.Add(BuildLanguageSelectorCard());

        // 2. Real Windows Autostart Toggle
        bool autostartOn = AutostartService.IsEnabled();
        string? exePath = AutostartService.GetCurrentExecutablePath();
        PageContentHost.Children.Add(BuildToggleCard(
            "\uE7E8",
            Loc.T("settings.autostart.title"),
            autostartOn ? Loc.T("settings.autostart.subOn") : Loc.T("settings.autostart.subOff"),
            autostartOn,
            nextVal =>
            {
                bool ok = AutostartService.SetEnabled(nextVal);
                _statusToastText = ok
                    ? (nextVal ? Loc.T("settings.autostart.toastOn") : Loc.T("settings.autostart.toastOff"))
                    : Loc.T("settings.autostart.toastErr");
                BuildActivePage();
            },
            badgeText: autostartOn && !string.IsNullOrWhiteSpace(exePath) ? System.IO.Path.GetFileName(exePath) : null));

        // 3. Windows Taskbar Guard Toggle
        bool taskbarHidden = _controller.TaskbarGuard.IsTaskbarHidden;
        PageContentHost.Children.Add(BuildToggleCard(
            "\uE7F4",
            Loc.T("settings.taskbar.title"),
            Loc.T("settings.taskbar.subtitle"),
            taskbarHidden,
            nextVal =>
            {
                _controller.SetWindowsTaskbarHidden(nextVal);
                BuildActivePage();
            }));

        // 4. Emergency Recovery Card
        AddSectionLabel(Loc.T("settings.recovery.section"));

        var recoveryStack = new StackPanel();
        var topRow = new DockPanel { LastChildFill = true };
        var kbdPill = new Border
        {
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(9, 4, 9, 4),
            VerticalAlignment = VerticalAlignment.Center,
            Background = new SolidColorBrush(_isDark ? Color.FromArgb(24, 255, 255, 255) : Color.FromArgb(16, 0, 0, 0)),
            BorderThickness = new Thickness(1),
            BorderBrush = CardBorderBrush(),
            Child = new TextBlock
            {
                Text = "Ctrl + Alt + Shift + R",
                FontFamily = MonoFont,
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = AccentBrush(),
            },
        };
        DockPanel.SetDock(kbdPill, Dock.Right);
        topRow.Children.Add(kbdPill);
        topRow.Children.Add(BuildIconAndTextHeader(
            "\uE7BA",
            Loc.T("settings.recovery.title"),
            Loc.T("settings.recovery.subtitle")));
        recoveryStack.Children.Add(topRow);

        var btnRow = new WrapPanel { Margin = new Thickness(34, 12, 0, 0) };
        btnRow.Children.Add(BuildActionButton(Loc.T("settings.recovery.restoreBtn"), accent: false, danger: false, onClick: () =>
        {
            _controller.RestoreWindowsShellElements();
            _statusToastText = Loc.T("settings.recovery.restoreToast");
            BuildActivePage();
        }));
        btnRow.Children.Add(BuildActionButton(Loc.T("settings.recovery.exitBtn"), accent: false, danger: true, marginLeft: 8, onClick: () =>
        {
            Close();
            _controller.RequestShutdown();
        }));
        recoveryStack.Children.Add(btnRow);

        PageContentHost.Children.Add(WrapCard(recoveryStack));
        AddStatusBannerIfAny();
    }

    private Border BuildLanguageSelectorCard()
    {
        string currentSetting = _controller.PinnedStore.Settings.Language ?? "auto";
        bool isAuto = currentSetting.Equals("auto", StringComparison.OrdinalIgnoreCase);
        var packs = Loc.AvailableLanguages;
        var currentPack = packs.FirstOrDefault(p => string.Equals(p.Code, Loc.CurrentCode, StringComparison.OrdinalIgnoreCase));
        string activeLabel = isAuto
            ? Loc.GetSystemAutoDisplayName()
            : (currentPack?.NativeName ?? Loc.CurrentCode);

        var stack = new StackPanel();

        // Top clickable header row with Fluent selector pill
        var topDock = new DockPanel { LastChildFill = true };

        var pillIdleBg = new SolidColorBrush(_isDark ? Color.FromArgb(24, 255, 255, 255) : Color.FromArgb(210, 255, 255, 255));
        var pillHoverBg = new SolidColorBrush(_isDark ? Color.FromArgb(38, 255, 255, 255) : Color.FromArgb(245, 255, 255, 255));
        var pillInner = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        pillInner.Children.Add(new TextBlock
        {
            Text = activeLabel,
            FontFamily = UiFont,
            FontSize = 12.5,
            FontWeight = FontWeights.Medium,
            Foreground = PrimaryBrush(),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0),
        });
        pillInner.Children.Add(new TextBlock
        {
            Text = _languagePickerExpanded ? "\uE70E" : "\uE70D",
            FontFamily = FluentIconFont,
            FontSize = 10,
            Foreground = MutedBrush(),
            VerticalAlignment = VerticalAlignment.Center,
        });
        var selectorPill = new Border
        {
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(12, 6, 10, 6),
            Background = pillIdleBg,
            BorderThickness = new Thickness(1),
            BorderBrush = _languagePickerExpanded ? AccentBrush() : CardBorderBrush(),
            VerticalAlignment = VerticalAlignment.Center,
            Child = pillInner,
        };
        var toggleBtn = new Button
        {
            Content = selectorPill,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            Cursor = Cursors.Hand,
            Style = CleanButtonStyle,
        };
        toggleBtn.MouseEnter += (_, _) => selectorPill.Background = pillHoverBg;
        toggleBtn.MouseLeave += (_, _) => selectorPill.Background = pillIdleBg;
        toggleBtn.Click += (_, _) =>
        {
            _languagePickerExpanded = !_languagePickerExpanded;
            BuildActivePage();
        };

        DockPanel.SetDock(toggleBtn, Dock.Right);
        topDock.Children.Add(toggleBtn);
        topDock.Children.Add(BuildIconAndTextHeader(
            "\uE774",
            Loc.T("settings.lang.title"),
            Loc.T("settings.lang.subtitle")));
        stack.Children.Add(topDock);

        if (_languagePickerExpanded)
        {
            stack.Children.Add(new Border
            {
                Height = 1,
                Margin = new Thickness(0, 12, 0, 10),
                Background = CardBorderBrush(),
            });

            var optionsWrap = new WrapPanel { Orientation = Orientation.Horizontal };

            // "Automatic (Windows Language)" chip first
            optionsWrap.Children.Add(BuildLanguageChip(
                Loc.GetSystemAutoDisplayName(),
                sub: null,
                selected: isAuto,
                onClick: () =>
                {
                    _controller.SetLanguage("auto");
                    _languagePickerExpanded = false;
                    RefreshView();
                }));

            // All built-in & user-contributed JSON locale packs
            foreach (var pack in packs)
            {
                bool selected = !isAuto && string.Equals(currentSetting, pack.Code, StringComparison.OrdinalIgnoreCase);
                string? sub = pack.IsCustom
                    ? $"{pack.Code} • JSON"
                    : (!string.Equals(pack.NativeName, pack.EnglishName, StringComparison.OrdinalIgnoreCase) ? pack.EnglishName : null);

                optionsWrap.Children.Add(BuildLanguageChip(
                    pack.NativeName,
                    sub,
                    selected,
                    onClick: () =>
                    {
                        _controller.SetLanguage(pack.Code);
                        _languagePickerExpanded = false;
                        RefreshView();
                    }));
            }

            stack.Children.Add(optionsWrap);

            // Extensible community locale pack folder + reload + Windows OS language link
            var folderActions = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            folderActions.Children.Add(BuildActionButton(Loc.T("settings.lang.openFolder"), accent: false, danger: false, onClick: () =>
            {
                try { Directory.CreateDirectory(Loc.UserLocalesDirectory); } catch { }
                OpenPathSafe(Loc.UserLocalesDirectory);
            }));
            folderActions.Children.Add(BuildActionButton(Loc.T("settings.lang.reload"), accent: false, danger: false, marginLeft: 8, onClick: () =>
            {
                int count = _controller.ReloadLanguagePacks();
                _statusToastText = Loc.T("settings.lang.reloadedToast", count);
                RefreshView();
            }));
            folderActions.Children.Add(BuildActionButton(Loc.T("settings.lang.windowsLangBtn"), accent: false, danger: false, marginLeft: 8, onClick: () =>
            {
                try
                {
                    Process.Start(new ProcessStartInfo { FileName = "ms-settings:regionlanguage", UseShellExecute = true });
                }
                catch { }
            }));
            stack.Children.Add(folderActions);
        }

        return WrapCard(stack);
    }

    private UIElement BuildLanguageChip(string title, string? sub, bool selected, Action onClick)
    {
        var idleBg = selected
            ? new SolidColorBrush(_isDark ? Color.FromArgb(30, 96, 205, 255) : Color.FromArgb(24, 0, 103, 192))
            : new SolidColorBrush(_isDark ? Color.FromArgb(14, 255, 255, 255) : Color.FromArgb(160, 255, 255, 255));
        var hoverBg = selected
            ? new SolidColorBrush(_isDark ? Color.FromArgb(40, 96, 205, 255) : Color.FromArgb(32, 0, 103, 192))
            : new SolidColorBrush(_isDark ? Color.FromArgb(26, 255, 255, 255) : Color.FromArgb(230, 255, 255, 255));

        var inner = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (selected)
        {
            inner.Children.Add(new TextBlock
            {
                Text = "\uE73E",
                FontFamily = FluentIconFont,
                FontSize = 11,
                Foreground = AccentBrush(),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0),
            });
        }
        inner.Children.Add(new TextBlock
        {
            Text = title,
            FontFamily = UiFont,
            FontSize = 12,
            FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal,
            Foreground = PrimaryBrush(),
            VerticalAlignment = VerticalAlignment.Center,
        });
        if (!string.IsNullOrWhiteSpace(sub))
        {
            inner.Children.Add(new TextBlock
            {
                Text = $" ({sub})",
                FontFamily = UiFont,
                FontSize = 11,
                Foreground = MutedBrush(),
                VerticalAlignment = VerticalAlignment.Center,
            });
        }

        var border = new Border
        {
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10, 6, 10, 6),
            Margin = new Thickness(0, 0, 6, 6),
            Background = idleBg,
            BorderThickness = new Thickness(selected ? 1.5 : 1),
            BorderBrush = selected ? AccentBrush() : CardBorderBrush(),
            Child = inner,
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
    // TAB 2: APPEARANCE & LAYOUT
    // ─────────────────────────────────────────────────────────────────────────
    private void BuildAppearancePage()
    {
        AddPageHeader(
            Loc.T("settings.tab.appearance"),
            Loc.T("settings.appearance.subtitle"));

        var settings = _controller.PinnedStore.Settings;

        AddSectionLabel(Loc.T("settings.monitor.section"));
        PageContentHost.Children.Add(BuildTargetMonitorCard());

        AddSectionLabel(Loc.T("settings.layout.section"));
        var layoutGrid = new UniformGrid { Columns = 2, Margin = new Thickness(0, 0, 0, 14) };
        layoutGrid.Children.Add(BuildLayoutPreviewCard(
            title: Loc.T("settings.layout.standardTitle"),
            subtitle: Loc.T("settings.layout.standardDesc"),
            invertedPreview: false,
            selected: !settings.InvertedLayout,
            margin: new Thickness(0, 0, 5, 0),
            onClick: () =>
            {
                _controller.SetInvertedLayout(false);
                RefreshView();
            }));
        layoutGrid.Children.Add(BuildLayoutPreviewCard(
            title: Loc.T("settings.layout.invertedTitle"),
            subtitle: Loc.T("settings.layout.invertedDesc"),
            invertedPreview: true,
            selected: settings.InvertedLayout,
            margin: new Thickness(5, 0, 0, 0),
            onClick: () =>
            {
                _controller.SetInvertedLayout(true);
                RefreshView();
            }));
        PageContentHost.Children.Add(layoutGrid);

        AddSectionLabel(Loc.T("settings.theme.section"));
        string currentTheme = settings.Theme ?? "adaptive";
        var themeGrid = new UniformGrid { Columns = 2, Margin = new Thickness(0, 0, 0, 14) };
        (string Key, string Glyph, string Title, string Desc)[] themes =
        {
            ("adaptive", "\uE706", Loc.T("menu.themeAdaptive"), Loc.T("settings.theme.adaptiveDesc")),
            ("scrim", "\uE790", Loc.T("menu.themeScrim"), Loc.T("settings.theme.scrimDesc")),
            ("dark", "\uE708", Loc.T("menu.themeDark"), Loc.T("settings.theme.darkDesc")),
            ("light", "\uE706", Loc.T("menu.themeLight"), Loc.T("settings.theme.lightDesc")),
        };
        for (int i = 0; i < themes.Length; i++)
        {
            var t = themes[i];
            var m = new Thickness(i % 2 == 0 ? 0 : 5, 0, i % 2 == 0 ? 5 : 0, 8);
            themeGrid.Children.Add(BuildSelectableTile(
                t.Glyph,
                t.Title,
                t.Desc,
                string.Equals(currentTheme, t.Key, StringComparison.OrdinalIgnoreCase),
                m,
                () =>
                {
                    _controller.SetThemeMode(t.Key);
                    RefreshView();
                }));
        }
        PageContentHost.Children.Add(themeGrid);

        AddSectionLabel(Loc.T("settings.icons.section"));
        string currentIconStyle = settings.IconStyle ?? "original";
        var iconGrid = new UniformGrid { Columns = 3, Margin = new Thickness(0, 0, 0, 12) };
        (string Key, string Glyph, string Title)[] iconStyles =
        {
            ("original", "\uE71D", Loc.T("menu.iconOriginal")),
            ("light-tile", "\uE771", Loc.T("menu.iconLightTile")),
            ("dark-tile", "\uE708", Loc.T("menu.iconDarkTile")),
        };
        for (int i = 0; i < iconStyles.Length; i++)
        {
            var s = iconStyles[i];
            var m = new Thickness(i == 0 ? 0 : 4, 0, i == 2 ? 0 : 4, 0);
            iconGrid.Children.Add(BuildCompactChoiceChip(
                s.Glyph,
                s.Title,
                string.Equals(currentIconStyle, s.Key, StringComparison.OrdinalIgnoreCase),
                m,
                () =>
                {
                    _controller.SetIconStyle(s.Key);
                    BuildActivePage();
                }));
        }
        PageContentHost.Children.Add(iconGrid);

        PageContentHost.Children.Add(BuildToggleCard(
            "\uE8A3",
            Loc.T("settings.magnification.title"),
            Loc.T("settings.magnification.subtitle"),
            settings.DockMagnification,
            nextVal =>
            {
                _controller.SetDockMagnification(nextVal);
                BuildActivePage();
            }));

        AddSectionLabel(Loc.T("settings.hud.section"));
        PageContentHost.Children.Add(BuildToggleCard(
            "\uE95E",
            Loc.T("settings.hud.masterTitle"),
            Loc.T("settings.hud.masterDesc"),
            settings.IslandHudEnabled,
            nextVal =>
            {
                _controller.UpdateIslandHudSettings(s => s.IslandHudEnabled = nextVal);
                BuildActivePage();
            }));

        if (settings.IslandHudEnabled)
        {
            PageContentHost.Children.Add(BuildToggleCard(
                "\uE767",
                Loc.T("settings.hud.volBrightTitle"),
                Loc.T("settings.hud.volBrightDesc"),
                settings.IslandHudVolumeBrightness,
                nextVal =>
                {
                    _controller.UpdateIslandHudSettings(s => s.IslandHudVolumeBrightness = nextVal);
                    BuildActivePage();
                }));

            PageContentHost.Children.Add(BuildToggleCard(
                "\uE83F",
                Loc.T("settings.hud.powerDevicesTitle"),
                Loc.T("settings.hud.powerDevicesDesc"),
                settings.IslandHudPowerDevices,
                nextVal =>
                {
                    _controller.UpdateIslandHudSettings(s => s.IslandHudPowerDevices = nextVal);
                    BuildActivePage();
                }));

            PageContentHost.Children.Add(BuildToggleCard(
                "\uE77F",
                Loc.T("settings.hud.clipboardTitle"),
                Loc.T("settings.hud.clipboardDesc"),
                settings.IslandHudClipboard,
                nextVal =>
                {
                    _controller.UpdateIslandHudSettings(s => s.IslandHudClipboard = nextVal);
                    BuildActivePage();
                }));

            PageContentHost.Children.Add(BuildToggleCard(
                "\uE765",
                Loc.T("settings.hud.capsTitle"),
                Loc.T("settings.hud.capsDesc"),
                settings.IslandHudCapsLock,
                nextVal =>
                {
                    _controller.UpdateIslandHudSettings(s => s.IslandHudCapsLock = nextVal);
                    BuildActivePage();
                }));
        }

        AddSectionLabel(Loc.T("settings.live.section"));
        PageContentHost.Children.Add(BuildToggleCard(
            "\uE896",
            Loc.T("settings.live.downloadsTitle"),
            Loc.T("settings.live.downloadsDesc"),
            settings.IslandLiveDownloads,
            nextVal =>
            {
                _controller.UpdateIslandHudSettings(s => s.IslandLiveDownloads = nextVal);
                BuildActivePage();
            }));

        PageContentHost.Children.Add(BuildToggleCard(
            "\uE916",
            Loc.T("settings.live.timerTitle"),
            Loc.T("settings.live.timerDesc"),
            settings.IslandLiveTimer,
            nextVal =>
            {
                _controller.UpdateIslandHudSettings(s => s.IslandLiveTimer = nextVal);
                BuildActivePage();
            }));
    }

    private Border BuildTargetMonitorCard()
    {
        var monitors = _controller.Monitors.Monitors;
        string pref = _controller.PinnedStore.Settings.TargetMonitorDevice ?? MonitorService.PrimaryDeviceToken;
        bool isAutoPrimary = string.Equals(pref, MonitorService.PrimaryDeviceToken, StringComparison.OrdinalIgnoreCase);

        var stack = new StackPanel();

        // Header row with Windows Display Settings quick button
        var headerRow = new DockPanel { LastChildFill = true };
        var winDispBtn = BuildActionButton(
            Loc.T("settings.monitor.windowsDisplayBtn"),
            accent: false,
            danger: false,
            onClick: () =>
            {
                try
                {
                    Process.Start(new ProcessStartInfo { FileName = "ms-settings:display", UseShellExecute = true });
                }
                catch
                {
                    // Ignore launch failure
                }
            });
        winDispBtn.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(winDispBtn, Dock.Right);
        headerRow.Children.Add(winDispBtn);
        headerRow.Children.Add(BuildIconAndTextHeader(
            "\uE7F4",
            Loc.T("settings.monitor.title"),
            Loc.T("settings.monitor.subtitle")));
        stack.Children.Add(headerRow);

        // Display choice pills (Primary Auto + every connected physical display with live res & DPI)
        var wrap = new WrapPanel { Margin = new Thickness(34, 12, 0, 0) };

        var primaryMon = monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors.FirstOrDefault();
        string primaryMeta = primaryMon != null
            ? $"{primaryMon.Bounds.Width}×{primaryMon.Bounds.Height} · {primaryMon.ScalePercent}%"
            : string.Empty;

        wrap.Children.Add(BuildLanguageChip(
            Loc.T("settings.monitor.primaryAuto"),
            primaryMeta,
            selected: isAutoPrimary,
            onClick: () =>
            {
                _controller.SetTargetMonitor(MonitorService.PrimaryDeviceToken);
                BuildActivePage();
            }));

        foreach (var mon in monitors)
        {
            string baseName = string.IsNullOrWhiteSpace(mon.FriendlyName)
                ? Loc.T("settings.monitor.displayN", mon.Index)
                : $"{Loc.T("settings.monitor.displayN", mon.Index)} — {mon.FriendlyName}";
            string meta = mon.IsPrimary
                ? $"{Loc.T("settings.monitor.primaryBadge")} · {mon.Bounds.Width}×{mon.Bounds.Height} · {mon.ScalePercent}%"
                : $"{mon.Bounds.Width}×{mon.Bounds.Height} · {mon.ScalePercent}%";
            bool selected = !isAutoPrimary
                && string.Equals(pref, mon.DeviceName, StringComparison.OrdinalIgnoreCase);

            string deviceToken = mon.DeviceName;
            wrap.Children.Add(BuildLanguageChip(
                baseName,
                meta,
                selected: selected,
                onClick: () =>
                {
                    _controller.SetTargetMonitor(deviceToken);
                    BuildActivePage();
                }));
        }

        stack.Children.Add(wrap);
        var card = WrapCard(stack);
        card.Margin = new Thickness(0, 0, 0, 14);
        return card;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // TAB 3: DOCK & DESKTOP
    // ─────────────────────────────────────────────────────────────────────────
    private void BuildDockDesktopPage()
    {
        AddPageHeader(
            Loc.T("settings.tab.dockDesktop"),
            Loc.T("settings.dockDesktop.subtitle"));

        var settings = _controller.PinnedStore.Settings;
        string currentDockMode = settings.DockMode ?? "intellihide";

        AddSectionLabel(Loc.T("settings.dockMode.section"));
        (string Key, string Glyph, string Title, string Desc)[] dockModes =
        {
            ("intellihide", "\uE740", Loc.T("settings.dockMode.intelliTitle"), Loc.T("settings.dockMode.intelliDesc")),
            ("autohide", "\uED1A", Loc.T("settings.dockMode.autoTitle"), Loc.T("settings.dockMode.autoDesc")),
            ("always", "\uE718", Loc.T("settings.dockMode.alwaysTitle"), Loc.T("settings.dockMode.alwaysDesc")),
        };
        foreach (var dm in dockModes)
        {
            PageContentHost.Children.Add(BuildRadioRowCard(
                dm.Glyph,
                dm.Title,
                dm.Desc,
                string.Equals(currentDockMode, dm.Key, StringComparison.OrdinalIgnoreCase),
                () =>
                {
                    _controller.SetDockMode(dm.Key);
                    BuildActivePage();
                }));
        }

        AddSectionLabel(Loc.T("settings.desktop.section"));

        PageContentHost.Children.Add(BuildToggleCard(
            "\uE8B7",
            Loc.T("settings.desktop.iconsTitle"),
            Loc.T("settings.desktop.iconsDesc"),
            settings.ShowDesktopIcons,
            nextVal =>
            {
                _controller.SetShowDesktopIcons(nextVal);
                BuildActivePage();
            }));

        PageContentHost.Children.Add(BuildToggleCard(
            "\uE787",
            Loc.T("settings.desktop.widgetsTitle"),
            Loc.T("settings.desktop.widgetsDesc"),
            settings.ShowDesktopWidgets,
            nextVal =>
            {
                _controller.SetShowDesktopWidgets(nextVal);
                BuildActivePage();
            }));

        if (settings.ShowDesktopWidgets)
        {
            int activeCount = settings.ActiveWidgets?.Count ?? 5;
            AddSectionLabel(Loc.T("settings.widgets.section"));

            // Unified Widget Library & Preferences Card (24-widget catalog)
            var libStack = new StackPanel();
            var headerRow = new DockPanel { LastChildFill = true };
            var openGalleryBtn = BuildActionButton(
                Loc.T("settings.widgets.openLibraryBtn"),
                accent: true,
                danger: false,
                onClick: () =>
                {
                    _controller.OpenWidgetGallery();
                    Close();
                });
            openGalleryBtn.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(openGalleryBtn, Dock.Right);
            headerRow.Children.Add(openGalleryBtn);
            headerRow.Children.Add(BuildIconAndTextHeader(
                "\uE74C",
                Loc.T("settings.widgets.libraryTitle", activeCount, 24),
                Loc.T("settings.widgets.libraryDesc")));
            libStack.Children.Add(headerRow);

            var chipsWrap = new WrapPanel { Margin = new Thickness(34, 12, 0, 0) };
            bool isFahrenheit = string.Equals(settings.WeatherUnit, "f", StringComparison.OrdinalIgnoreCase);

            chipsWrap.Children.Add(BuildLanguageChip(
                "°C",
                null,
                selected: !isFahrenheit,
                onClick: () =>
                {
                    _controller.UpdateWidgetSettings(s => s.WeatherUnit = "c");
                    BuildActivePage();
                }));
            chipsWrap.Children.Add(BuildLanguageChip(
                "°F",
                null,
                selected: isFahrenheit,
                onClick: () =>
                {
                    _controller.UpdateWidgetSettings(s => s.WeatherUnit = "f");
                    BuildActivePage();
                }));
            libStack.Children.Add(chipsWrap);

            var widgetBtns = new WrapPanel { Margin = new Thickness(34, 6, 0, 0) };
            widgetBtns.Children.Add(BuildActionButton(Loc.T("settings.widgets.pickPhotosBtn"), accent: false, danger: false, onClick: () =>
            {
                _controller.PickWidgetPhotos();
            }));
            widgetBtns.Children.Add(BuildActionButton(Loc.T("settings.widgets.pickFolderBtn"), accent: false, danger: false, marginLeft: 8, onClick: () =>
            {
                _controller.PickWidgetPhotoFolder();
            }));
            if (settings.WidgetPhotoPaths is { Count: > 0 })
            {
                widgetBtns.Children.Add(BuildActionButton(Loc.T("settings.widgets.clearPhotosBtn"), accent: false, danger: false, marginLeft: 8, onClick: () =>
                {
                    _controller.ClearWidgetPhotos();
                    BuildActivePage();
                }));
            }
            widgetBtns.Children.Add(BuildActionButton(Loc.T("settings.widgets.resetPosBtn"), accent: false, danger: false, marginLeft: 8, onClick: () =>
            {
                _controller.ResetWidgetPositions();
                _statusToastText = Loc.T("settings.widgets.resetToast");
                BuildActivePage();
            }));
            libStack.Children.Add(widgetBtns);

            var libCard = WrapCard(libStack);
            libCard.Margin = new Thickness(0, 0, 0, 14);
            PageContentHost.Children.Add(libCard);
        }

        var layoutCard = new StackPanel();
        layoutCard.Children.Add(BuildIconAndTextHeader(
            "\uE8CB",
            Loc.T("settings.desktop.layoutTitle"),
            Loc.T("settings.desktop.layoutDesc")));

        var actions = new WrapPanel { Margin = new Thickness(34, 12, 0, 0) };
        actions.Children.Add(BuildActionButton(Loc.T("settings.desktop.resetBtn"), accent: false, danger: false, onClick: () =>
        {
            _controller.DesktopItems.ResetLayout();
            _statusToastText = Loc.T("settings.desktop.resetToast");
            BuildActivePage();
        }));
        actions.Children.Add(BuildActionButton(Loc.T("settings.desktop.sortNameBtn"), accent: false, danger: false, marginLeft: 8, onClick: () =>
        {
            _controller.DesktopItems.SortDesktop("name");
            _statusToastText = Loc.T("settings.desktop.sortNameToast");
            BuildActivePage();
        }));
        actions.Children.Add(BuildActionButton(Loc.T("settings.desktop.sortKindBtn"), accent: false, danger: false, marginLeft: 8, onClick: () =>
        {
            _controller.DesktopItems.SortDesktop("kind");
            _statusToastText = Loc.T("settings.desktop.sortKindToast");
            BuildActivePage();
        }));
        actions.Children.Add(BuildActionButton(Loc.T("settings.desktop.sortDateBtn"), accent: false, danger: false, marginLeft: 8, onClick: () =>
        {
            _controller.DesktopItems.SortDesktop("date");
            _statusToastText = Loc.T("settings.desktop.sortDateToast");
            BuildActivePage();
        }));
        layoutCard.Children.Add(actions);
        PageContentHost.Children.Add(WrapCard(layoutCard));

        AddStatusBannerIfAny();
    }

    // ─────────────────────────────────────────────────────────────────────────
    // TAB 4: ABOUT & DIAGNOSTICS
    // ─────────────────────────────────────────────────────────────────────────
    private void BuildAboutPage()
    {
        AddPageHeader(
            Loc.T("settings.tab.about"),
            Loc.T("settings.about.subtitle"));

        var heroDock = new DockPanel { LastChildFill = true };
        var heroBadge = new Border
        {
            Width = 44,
            Height = 44,
            CornerRadius = new CornerRadius(10),
            Background = AccentBrush(),
            Margin = new Thickness(0, 0, 14, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = "\uE7F4",
                FontFamily = FluentIconFont,
                FontSize = 20,
                Foreground = _isDark ? new SolidColorBrush(Color.FromRgb(18, 18, 18)) : Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        DockPanel.SetDock(heroBadge, Dock.Left);
        heroDock.Children.Add(heroBadge);

        var heroText = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        heroText.Children.Add(new TextBlock
        {
            Text = "Sertach UI",
            FontFamily = DisplayFont,
            FontSize = 16,
            FontWeight = FontWeights.SemiBold,
            Foreground = PrimaryBrush(),
        });
        heroText.Children.Add(new TextBlock
        {
            Text = Loc.T("settings.about.heroSub", RuntimeInformation.FrameworkDescription),
            FontFamily = UiFont,
            FontSize = 12,
            Foreground = MutedBrush(),
            Margin = new Thickness(0, 2, 0, 0),
        });
        heroDock.Children.Add(heroText);
        PageContentHost.Children.Add(WrapCard(heroDock));

        AddSectionLabel(Loc.T("settings.about.liveSection"));
        var metricGrid = new UniformGrid { Columns = 4, Margin = new Thickness(0, 0, 0, 12) };
        metricGrid.Children.Add(BuildMetricTile(Loc.T("settings.about.metricRam"), out _ramMetricText, new Thickness(0, 0, 4, 0)));
        metricGrid.Children.Add(BuildMetricTile(Loc.T("settings.about.metricDock"), out _dockMetricText, new Thickness(4, 0, 4, 0)));
        metricGrid.Children.Add(BuildMetricTile(Loc.T("settings.about.metricDesktop"), out _desktopMetricText, new Thickness(4, 0, 4, 0)));
        metricGrid.Children.Add(BuildMetricTile(Loc.T("settings.about.metricUptime"), out _uptimeMetricText, new Thickness(4, 0, 0, 0)));
        PageContentHost.Children.Add(metricGrid);

        AddSectionLabel(Loc.T("settings.about.filesSection"));
        var diagStack = new StackPanel();
        diagStack.Children.Add(BuildInfoRow(Loc.T("settings.about.configDir"), _controller.PinnedStore.DataDirectory));
        diagStack.Children.Add(BuildInfoRow(Loc.T("settings.about.localesDir"), Loc.UserLocalesDirectory));
        diagStack.Children.Add(BuildInfoRow(Loc.T("settings.about.logFile"), ShellLogger.LogFilePath));

        var btnRow = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        btnRow.Children.Add(BuildActionButton(Loc.T("settings.about.openConfigBtn"), accent: false, danger: false, onClick: () =>
        {
            OpenPathSafe(_controller.PinnedStore.DataDirectory);
        }));
        btnRow.Children.Add(BuildActionButton(Loc.T("settings.about.openLogBtn"), accent: false, danger: false, marginLeft: 8, onClick: () =>
        {
            OpenPathSafe(ShellLogger.LogFilePath);
        }));
        btnRow.Children.Add(BuildActionButton(Loc.T("settings.about.restartBtn"), accent: true, danger: false, marginLeft: 8, onClick: () =>
        {
            Close();
            _controller.RestartApplication();
        }));
        btnRow.Children.Add(BuildActionButton(Loc.T("settings.about.exitBtn"), accent: false, danger: true, marginLeft: 8, onClick: () =>
        {
            Close();
            _controller.RequestShutdown();
        }));
        diagStack.Children.Add(btnRow);
        PageContentHost.Children.Add(WrapCard(diagStack));
    }

    private void UpdateTelemetryMetrics()
    {
        if (!IsVisible || _activeTab != SettingsTab.About) return;
        try
        {
            using var proc = Process.GetCurrentProcess();
            double ramMb = proc.WorkingSet64 / (1024.0 * 1024.0);
            var uptime = DateTime.Now - proc.StartTime;
            string uptimeText = uptime.TotalHours >= 1
                ? Loc.T("settings.about.uptimeHM", (int)uptime.TotalHours, uptime.Minutes)
                : uptime.TotalMinutes >= 1
                    ? Loc.T("settings.about.uptimeMS", (int)uptime.TotalMinutes, uptime.Seconds)
                    : Loc.T("settings.about.uptimeS", Math.Max(0, (int)uptime.TotalSeconds));

            if (_ramMetricText != null) _ramMetricText.Text = $"{ramMb:0} MB";
            if (_dockMetricText != null) _dockMetricText.Text = _controller.WindowTracker.CurrentApps.Count.ToString();
            if (_desktopMetricText != null) _desktopMetricText.Text = _controller.DesktopItems.CurrentItems.Count.ToString();
            if (_uptimeMetricText != null) _uptimeMetricText.Text = uptimeText;
        }
        catch
        {
            // Ignore transient metric read error
        }
    }

    // ─────────────────────────────────────────────────────────────────────────
    // FLUENT UI BUILDERS
    // ─────────────────────────────────────────────────────────────────────────
    private void AddPageHeader(string title, string subtitle)
    {
        PageContentHost.Children.Add(new TextBlock
        {
            Text = title,
            FontFamily = DisplayFont,
            FontSize = 24,
            FontWeight = FontWeights.SemiBold,
            Foreground = PrimaryBrush(),
        });
        PageContentHost.Children.Add(new TextBlock
        {
            Text = subtitle,
            FontFamily = UiFont,
            FontSize = 13,
            Foreground = MutedBrush(),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 5, 0, 20),
        });
    }

    private void AddSectionLabel(string text)
    {
        PageContentHost.Children.Add(new TextBlock
        {
            Text = text,
            FontFamily = UiFont,
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = MutedBrush(),
            Margin = new Thickness(2, 10, 0, 10),
        });
    }

    private void AddStatusBannerIfAny()
    {
        if (string.IsNullOrWhiteSpace(_statusToastText)) return;
        PageContentHost.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(11),
            Padding = new Thickness(14, 11, 14, 11),
            Margin = new Thickness(0, 8, 0, 0),
            Background = new SolidColorBrush(_isDark ? Color.FromArgb(26, 96, 205, 255) : Color.FromArgb(22, 0, 103, 192)),
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(_isDark ? Color.FromArgb(60, 96, 205, 255) : Color.FromArgb(50, 0, 103, 192)),
            Child = new TextBlock
            {
                Text = _statusToastText,
                FontFamily = UiFont,
                FontSize = 12,
                Foreground = PrimaryBrush(),
                TextWrapping = TextWrapping.Wrap,
            },
        });
    }

    private Border WrapCard(UIElement child)
    {
        return new Border
        {
            CornerRadius = new CornerRadius(13),
            Padding = new Thickness(17, 15, 17, 15),
            Margin = new Thickness(0, 0, 0, 10),
            Background = CardBrush(),
            BorderThickness = new Thickness(1),
            BorderBrush = CardBorderBrush(),
            Child = child,
        };
    }

    private UIElement BuildIconAndTextHeader(string glyph, string title, string subtitle, string? badgeText = null)
    {
        var dock = new DockPanel { LastChildFill = true };
        var iconGlyph = new TextBlock
        {
            Text = glyph,
            FontFamily = FluentIconFont,
            FontSize = 16,
            Foreground = AccentBrush(),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        var icon = new Border
        {
            Width = 34,
            Height = 34,
            CornerRadius = new CornerRadius(10),
            Background = new SolidColorBrush(_isDark
                ? Color.FromArgb(25, 96, 205, 255)
                : Color.FromArgb(22, 0, 103, 192)),
            Margin = new Thickness(0, 0, 12, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = iconGlyph,
        };
        DockPanel.SetDock(icon, Dock.Left);
        dock.Children.Add(icon);

        var textStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        titleRow.Children.Add(new TextBlock
        {
            Text = title,
            FontFamily = UiFont,
            FontSize = 13.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = PrimaryBrush(),
            VerticalAlignment = VerticalAlignment.Center,
        });
        if (!string.IsNullOrWhiteSpace(badgeText))
        {
            titleRow.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(6, 1.5, 6, 1.5),
                Margin = new Thickness(8, 0, 0, 0),
                Background = new SolidColorBrush(_isDark ? Color.FromArgb(24, 96, 205, 255) : Color.FromArgb(20, 0, 103, 192)),
                Child = new TextBlock
                {
                    Text = badgeText,
                    FontFamily = MonoFont,
                    FontSize = 10.5,
                    Foreground = AccentBrush(),
                },
            });
        }
        textStack.Children.Add(titleRow);
        textStack.Children.Add(new TextBlock
        {
            Text = subtitle,
            FontFamily = UiFont,
            FontSize = 12,
            Foreground = MutedBrush(),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 12, 0),
        });
        dock.Children.Add(textStack);
        return dock;
    }

    private Border BuildToggleCard(
        string glyph,
        string title,
        string subtitle,
        bool isOn,
        Action<bool> onToggle,
        string? badgeText = null)
    {
        var dock = new DockPanel { LastChildFill = true };
        var toggleStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        toggleStack.Children.Add(new TextBlock
        {
            Text = isOn ? Loc.T("common.on") : Loc.T("common.off"),
            FontFamily = UiFont,
            FontSize = 12,
            Foreground = MutedBrush(),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0),
        });
        toggleStack.Children.Add(BuildWin11ToggleSwitch(isOn, onToggle));
        DockPanel.SetDock(toggleStack, Dock.Right);
        dock.Children.Add(toggleStack);
        dock.Children.Add(BuildIconAndTextHeader(glyph, title, subtitle, badgeText));
        return WrapCard(dock);
    }

    private UIElement BuildWin11ToggleSwitch(bool isOn, Action<bool> onToggle)
    {
        var track = new Border
        {
            Width = 40,
            Height = 20,
            CornerRadius = new CornerRadius(10),
            Background = isOn ? AccentBrush() : Brushes.Transparent,
            BorderThickness = new Thickness(1),
            BorderBrush = isOn
                ? AccentBrush()
                : new SolidColorBrush(_isDark ? Color.FromArgb(145, 255, 255, 255) : Color.FromArgb(140, 0, 0, 0)),
            Padding = new Thickness(3),
            VerticalAlignment = VerticalAlignment.Center,
        };
        track.Child = new Ellipse
        {
            Width = 12,
            Height = 12,
            Fill = isOn
                ? (_isDark ? new SolidColorBrush(Color.FromRgb(18, 18, 18)) : Brushes.White)
                : new SolidColorBrush(_isDark ? Color.FromArgb(200, 255, 255, 255) : Color.FromArgb(180, 0, 0, 0)),
            HorizontalAlignment = isOn ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var btn = new Button
        {
            Content = track,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            Cursor = Cursors.Hand,
            Style = CleanButtonStyle,
        };
        btn.Click += (_, _) => onToggle(!isOn);
        return btn;
    }

    private UIElement BuildLayoutPreviewCard(
        string title,
        string subtitle,
        bool invertedPreview,
        bool selected,
        Thickness margin,
        Action onClick)
    {
        var screenFrame = new Border
        {
            Height = 76,
            CornerRadius = new CornerRadius(6),
            Margin = new Thickness(0, 0, 0, 10),
            Background = new SolidColorBrush(_isDark ? Color.FromArgb(55, 10, 18, 30) : Color.FromArgb(30, 0, 103, 192)),
            BorderThickness = new Thickness(1),
            BorderBrush = CardBorderBrush(),
            Padding = new Thickness(6),
        };
        var previewGrid = new Grid();

        var statusBar = new Border
        {
            Height = 7,
            CornerRadius = new CornerRadius(2),
            Background = new SolidColorBrush(_isDark ? Color.FromArgb(110, 255, 255, 255) : Color.FromArgb(90, 0, 0, 0)),
            VerticalAlignment = invertedPreview ? VerticalAlignment.Bottom : VerticalAlignment.Top,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        var island = new Border
        {
            Width = 34,
            Height = 8,
            CornerRadius = invertedPreview ? new CornerRadius(4, 4, 0, 0) : new CornerRadius(0, 0, 4, 4),
            Background = new SolidColorBrush(Color.FromRgb(20, 20, 22)),
            VerticalAlignment = invertedPreview ? VerticalAlignment.Bottom : VerticalAlignment.Top,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        var dockPill = new Border
        {
            Width = 96,
            Height = 14,
            CornerRadius = new CornerRadius(5),
            Background = selected ? AccentBrush() : new SolidColorBrush(_isDark ? Color.FromArgb(130, 255, 255, 255) : Color.FromArgb(110, 0, 0, 0)),
            VerticalAlignment = invertedPreview ? VerticalAlignment.Top : VerticalAlignment.Bottom,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 2, 0, 2),
        };

        previewGrid.Children.Add(statusBar);
        previewGrid.Children.Add(island);
        previewGrid.Children.Add(dockPill);
        screenFrame.Child = previewGrid;

        var content = new StackPanel();
        content.Children.Add(screenFrame);

        var titleDock = new DockPanel();
        if (selected)
        {
            var check = new TextBlock
            {
                Text = "\uE73E",
                FontFamily = FluentIconFont,
                FontSize = 13,
                Foreground = AccentBrush(),
                VerticalAlignment = VerticalAlignment.Center,
            };
            DockPanel.SetDock(check, Dock.Right);
            titleDock.Children.Add(check);
        }
        titleDock.Children.Add(new TextBlock
        {
            Text = title,
            FontFamily = UiFont,
            FontSize = 13.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = PrimaryBrush(),
        });
        content.Children.Add(titleDock);

        content.Children.Add(new TextBlock
        {
            Text = subtitle,
            FontFamily = UiFont,
            FontSize = 11.5,
            Foreground = MutedBrush(),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 3, 0, 0),
        });

        return BuildSelectableContainer(content, selected, margin, onClick);
    }

    private UIElement BuildSelectableTile(
        string glyph,
        string title,
        string desc,
        bool selected,
        Thickness margin,
        Action onClick)
    {
        var stack = new StackPanel();
        var topDock = new DockPanel();
        if (selected)
        {
            var check = new TextBlock
            {
                Text = "\uE73E",
                FontFamily = FluentIconFont,
                FontSize = 12.5,
                Foreground = AccentBrush(),
                VerticalAlignment = VerticalAlignment.Center,
            };
            DockPanel.SetDock(check, Dock.Right);
            topDock.Children.Add(check);
        }
        var headerRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        headerRow.Children.Add(new TextBlock
        {
            Text = glyph,
            FontFamily = FluentIconFont,
            FontSize = 14,
            Foreground = selected ? AccentBrush() : PrimaryBrush(),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0),
        });
        headerRow.Children.Add(new TextBlock
        {
            Text = title,
            FontFamily = UiFont,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = PrimaryBrush(),
            VerticalAlignment = VerticalAlignment.Center,
        });
        topDock.Children.Add(headerRow);
        stack.Children.Add(topDock);

        stack.Children.Add(new TextBlock
        {
            Text = desc,
            FontFamily = UiFont,
            FontSize = 11.5,
            Foreground = MutedBrush(),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 0),
        });

        return BuildSelectableContainer(stack, selected, margin, onClick);
    }

    private UIElement BuildCompactChoiceChip(
        string glyph,
        string title,
        bool selected,
        Thickness margin,
        Action onClick)
    {
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        row.Children.Add(new TextBlock
        {
            Text = glyph,
            FontFamily = FluentIconFont,
            FontSize = 14,
            Foreground = selected ? AccentBrush() : PrimaryBrush(),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0),
        });
        row.Children.Add(new TextBlock
        {
            Text = title,
            FontFamily = UiFont,
            FontSize = 12.5,
            FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal,
            Foreground = PrimaryBrush(),
            VerticalAlignment = VerticalAlignment.Center,
        });

        return BuildSelectableContainer(row, selected, margin, onClick, padding: new Thickness(12, 11, 12, 11));
    }

    private UIElement BuildRadioRowCard(
        string glyph,
        string title,
        string desc,
        bool selected,
        Action onClick)
    {
        var dock = new DockPanel { LastChildFill = true };

        var radioOuter = new Border
        {
            Width = 18,
            Height = 18,
            CornerRadius = new CornerRadius(9),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 0, 0),
            BorderThickness = new Thickness(selected ? 5 : 1.5),
            BorderBrush = selected
                ? AccentBrush()
                : new SolidColorBrush(_isDark ? Color.FromArgb(140, 255, 255, 255) : Color.FromArgb(120, 0, 0, 0)),
            Background = selected
                ? (_isDark ? new SolidColorBrush(Color.FromRgb(22, 22, 24)) : Brushes.White)
                : Brushes.Transparent,
        };
        DockPanel.SetDock(radioOuter, Dock.Right);
        dock.Children.Add(radioOuter);
        dock.Children.Add(BuildIconAndTextHeader(glyph, title, desc));

        return BuildSelectableContainer(dock, selected, new Thickness(0, 0, 0, 8), onClick, padding: new Thickness(16, 13, 16, 13));
    }

    private UIElement BuildSelectableContainer(
        UIElement child,
        bool selected,
        Thickness margin,
        Action onClick,
        Thickness? padding = null)
    {
        var idleBg = selected
            ? new SolidColorBrush(_isDark ? Color.FromArgb(24, 96, 205, 255) : Color.FromArgb(28, 0, 103, 192))
            : CardBrush();
        var hoverBg = selected
            ? new SolidColorBrush(_isDark ? Color.FromArgb(34, 96, 205, 255) : Color.FromArgb(40, 0, 103, 192))
            : new SolidColorBrush(_isDark ? Color.FromArgb(18, 255, 255, 255) : Color.FromArgb(236, 255, 255, 255));

        var border = new Border
        {
            CornerRadius = new CornerRadius(12),
            Padding = padding ?? new Thickness(16, 14, 16, 14),
            Margin = margin,
            Background = idleBg,
            BorderThickness = new Thickness(1),
            BorderBrush = selected
                ? new SolidColorBrush(_isDark ? Color.FromArgb(84, 96, 205, 255) : Color.FromArgb(64, 0, 103, 192))
                : CardBorderBrush(),
            Child = child,
        };

        var btn = new Button
        {
            Content = border,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
            Cursor = Cursors.Hand,
            Style = CleanButtonStyle,
        };
        btn.MouseEnter += (_, _) => border.Background = hoverBg;
        btn.MouseLeave += (_, _) => border.Background = idleBg;
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private Border BuildMetricTile(string label, out TextBlock valueBlock, Thickness margin)
    {
        valueBlock = new TextBlock
        {
            Text = "—",
            FontFamily = DisplayFont,
            FontSize = 18,
            FontWeight = FontWeights.SemiBold,
            Foreground = PrimaryBrush(),
        };
        var stack = new StackPanel();
        stack.Children.Add(valueBlock);
        stack.Children.Add(new TextBlock
        {
            Text = label,
            FontFamily = UiFont,
            FontSize = 11.5,
            Foreground = MutedBrush(),
            Margin = new Thickness(0, 2, 0, 0),
        });

        return new Border
        {
            CornerRadius = new CornerRadius(11),
            Padding = new Thickness(12, 11, 12, 11),
            Margin = margin,
            Background = CardBrush(),
            BorderThickness = new Thickness(1),
            BorderBrush = CardBorderBrush(),
            Child = stack,
        };
    }

    private UIElement BuildInfoRow(string label, string value)
    {
        var stack = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        stack.Children.Add(new TextBlock
        {
            Text = label,
            FontFamily = UiFont,
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = MutedBrush(),
        });
        stack.Children.Add(new TextBlock
        {
            Text = value,
            FontFamily = MonoFont,
            FontSize = 11.5,
            Foreground = PrimaryBrush(),
            TextTrimming = TextTrimming.CharacterEllipsis,
            ToolTip = value,
            Margin = new Thickness(0, 2, 0, 0),
        });
        return stack;
    }

    private Button BuildActionButton(
        string text,
        bool accent,
        bool danger,
        Action onClick,
        double marginLeft = 0)
    {
        SolidColorBrush idleBg;
        SolidColorBrush hoverBg;
        SolidColorBrush borderBrush;
        System.Windows.Media.Brush fg;

        if (danger)
        {
            idleBg = new SolidColorBrush(Color.FromRgb(196, 43, 28));
            hoverBg = new SolidColorBrush(Color.FromRgb(174, 36, 22));
            borderBrush = new SolidColorBrush(Color.FromArgb(55, 255, 255, 255));
            fg = Brushes.White;
        }
        else if (accent)
        {
            idleBg = AccentBrush();
            hoverBg = new SolidColorBrush(_isDark ? Color.FromRgb(82, 195, 248) : Color.FromRgb(0, 92, 174));
            borderBrush = Brushes.Transparent;
            fg = _isDark ? new SolidColorBrush(Color.FromRgb(18, 18, 18)) : Brushes.White;
        }
        else
        {
            idleBg = new SolidColorBrush(_isDark ? Color.FromArgb(24, 255, 255, 255) : Color.FromArgb(200, 255, 255, 255));
            hoverBg = new SolidColorBrush(_isDark ? Color.FromArgb(38, 255, 255, 255) : Color.FromArgb(245, 255, 255, 255));
            borderBrush = CardBorderBrush();
            fg = PrimaryBrush();
        }

        var border = new Border
        {
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(15, 9, 15, 9),
            Background = idleBg,
            BorderThickness = new Thickness(1),
            BorderBrush = borderBrush,
            Child = new TextBlock
            {
                Text = text,
                FontFamily = UiFont,
                FontSize = 13,
                FontWeight = (accent || danger) ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = fg,
            },
        };

        var btn = new Button
        {
            Content = border,
            Margin = new Thickness(marginLeft, 0, 0, 6),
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

    private static void OpenPathSafe(string path)
    {
        try
        {
            if (Directory.Exists(path) || File.Exists(path))
            {
                Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
            }
        }
        catch
        {
            // Ignore shell launch failures
        }
    }

    // ─────────────────────────────────────────────────────────────────────────
    // THEME BRUSHES
    // ─────────────────────────────────────────────────────────────────────────
    private SolidColorBrush PrimaryBrush() => new(_isDark ? Color.FromArgb(244, 245, 246, 250) : Color.FromRgb(27, 30, 38));
    private SolidColorBrush MutedBrush() => new(_isDark ? Color.FromArgb(152, 205, 207, 216) : Color.FromRgb(98, 103, 116));
    private SolidColorBrush AccentBrush() => new(_isDark ? Color.FromRgb(96, 205, 255) : Color.FromRgb(0, 103, 192));
    private SolidColorBrush CardBrush() => new(_isDark ? Color.FromArgb(13, 255, 255, 255) : Color.FromArgb(244, 255, 255, 255));
    private SolidColorBrush CardBorderBrush() => new(_isDark ? Color.FromArgb(22, 255, 255, 255) : Color.FromArgb(24, 0, 0, 0));

    private static Style CreateCleanButtonStyle()
    {
        var style = new Style(typeof(Button));
        style.Setters.Add(new Setter(FocusVisualStyleProperty, null));
        var template = new ControlTemplate(typeof(Button));
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Stretch);
        presenter.SetValue(VerticalAlignmentProperty, VerticalAlignment.Stretch);
        template.VisualTree = presenter;
        style.Setters.Add(new Setter(TemplateProperty, template));
        return style;
    }
}
