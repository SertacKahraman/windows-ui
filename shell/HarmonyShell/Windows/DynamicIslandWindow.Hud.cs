using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using HarmonyShell.Services;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using FontFamily = System.Windows.Media.FontFamily;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Point = System.Windows.Point;
using VerticalAlignment = System.Windows.VerticalAlignment;

namespace HarmonyShell.Windows;

/// <summary>
/// Animated Dynamic Island system HUD layer (volume, brightness, battery, audio devices, USB,
/// network, clipboard, Caps Lock). Morphs out of the matte notch with a spring, updates level
/// HUDs in place, and morphs back to the idle notch / live media pill when finished.
/// </summary>
public partial class DynamicIslandWindow
{
    private const double HudHeight = 46;

    private static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    private static readonly Color HudGreen = Color.FromRgb(52, 199, 89);
    private static readonly Color HudOrange = Color.FromRgb(255, 159, 10);
    private static readonly Color HudRed = Color.FromRgb(255, 69, 58);
    private static readonly Color HudBlue = Color.FromRgb(100, 181, 255);
    private static readonly Color HudGold = Color.FromRgb(255, 214, 102);

    private readonly DispatcherTimer _hudDismissTimer = new() { Interval = TimeSpan.FromMilliseconds(2000) };
    private readonly List<Action> _hudCleanup = new();

    private bool _hudActive;
    private bool _hudHovered;
    private IslandHudNotification? _hudCurrent;

    // In-place level HUD (volume / brightness) & Caps Lock keycap references
    private ScaleTransform? _hudBarScale;
    private Border? _hudBarFill;
    private TextBlock? _hudPercentText;
    private TextBlock? _hudLevelGlyph;
    private RotateTransform? _hudSunRotate;
    private Grid? _hudBarHost;

    private TranslateTransform? _hudCapsKeyPressShift;
    private ScaleTransform? _hudCapsKeyPressScale;
    private Border? _hudCapsKeyFlash;
    private Ellipse? _hudCapsLed;
    private DropShadowEffect? _hudCapsLedGlow;
    private System.Windows.Shapes.Path? _hudCapsArrowPath;
    private System.Windows.Shapes.Path? _hudCapsBarPath;

    private CornerRadius GetHudRadius() =>
        _isInverted ? new CornerRadius(23, 23, 0, 0) : new CornerRadius(0, 0, 23, 23);

    private static double GetHudWidth(IslandHudKind kind) => kind switch
    {
        IslandHudKind.CapsLock => 206,
        IslandHudKind.Volume or IslandHudKind.Brightness => 304,
        _ => 322,
    };

    private static bool SupportsInPlaceUpdate(IslandHudKind kind) =>
        kind is IslandHudKind.Volume or IslandHudKind.Brightness or IslandHudKind.CapsLock;

    private void InitializeHud()
    {
        _hudDismissTimer.Tick += (_, _) =>
        {
            _hudDismissTimer.Stop();
            if (_hudHovered) return;
            DismissHud();
        };

        IslandCard.MouseLeave += (_, _) =>
        {
            if (!_hudHovered) return;
            _hudHovered = false;
            if (_hudActive) RestartHudTimer(900);
        };
    }

    /// <summary>Shows (or updates in place) an animated system HUD inside the Dynamic Island.</summary>
    internal void ShowHud(IslandHudNotification n)
    {
        if (_isFullscreenHidden || !IsVisible) return;
        if (_isExpanded) return; // never interrupt the user while interacting with the expanded media card

        bool inPlace = _hudActive && _hudCurrent != null && _hudCurrent.Kind == n.Kind && SupportsInPlaceUpdate(n.Kind);
        _hudCurrent = n;

        if (inPlace)
        {
            UpdateLevelHudInPlace(n);
            RestartHudTimer(n.DurationMs);
            return;
        }

        bool wasActive = _hudActive;
        _hudActive = true;
        HudContent.Cursor = n.OnClickAction != null
            ? System.Windows.Input.Cursors.Hand
            : System.Windows.Input.Cursors.Arrow;
        SetClickThrough(false);
        EnsureTopmostWithoutActivating();

        var spring = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.28 };
        AnimateCardGeometry(GetHudWidth(n.Kind), HudHeight, GetHudRadius(), TimeSpan.FromMilliseconds(wasActive ? 240 : 330), spring);

        if (!wasActive)
        {
            IslandShadow.Visibility = Visibility.Visible;
            IslandShadow.BeginAnimation(OpacityProperty, new DoubleAnimation(IslandShadow.Opacity, 0.72, TimeSpan.FromMilliseconds(180))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            });
            FadeOutElement(IdleContent, 70);
            FadeOutElement(CompactContent, 80);
            FadeOutElement(LiveCompactContent, 80);
            BuildHudVisuals(n);
            RevealHudContent(beginDelayMs: 85);
        }
        else
        {
            // Quick cross-fade between different HUD kinds
            var fade = new DoubleAnimation(HudContent.Opacity, 0, TimeSpan.FromMilliseconds(85));
            fade.Completed += (_, _) =>
            {
                if (!_hudActive || !ReferenceEquals(_hudCurrent, n)) return;
                BuildHudVisuals(n);
                RevealHudContent(beginDelayMs: 0);
            };
            HudContent.BeginAnimation(OpacityProperty, fade);
        }

        RestartHudTimer(n.DurationMs);
    }

    private void RestartHudTimer(int durationMs)
    {
        _hudDismissTimer.Stop();
        _hudDismissTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(700, durationMs));
        _hudDismissTimer.Start();
    }

    private void RevealHudContent(int beginDelayMs)
    {
        HudContent.Visibility = Visibility.Visible;
        var ease = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.35 };
        HudContent.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(170))
        {
            BeginTime = TimeSpan.FromMilliseconds(beginDelayMs),
        });
        HudContentScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.86, 1, TimeSpan.FromMilliseconds(300))
        {
            BeginTime = TimeSpan.FromMilliseconds(beginDelayMs),
            EasingFunction = ease,
        });
        HudContentScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.86, 1, TimeSpan.FromMilliseconds(300))
        {
            BeginTime = TimeSpan.FromMilliseconds(beginDelayMs),
            EasingFunction = ease,
        });
    }

    internal void DismissHud()
    {
        _hudDismissTimer.Stop();
        if (!_hudActive) return;
        _hudActive = false;
        _hudHovered = false;
        _hudCurrent = null;

        var fade = new DoubleAnimation(HudContent.Opacity, 0, TimeSpan.FromMilliseconds(110));
        fade.Completed += (_, _) =>
        {
            if (_hudActive) return;
            HudContent.Visibility = Visibility.Collapsed;
            RunHudCleanup();
        };
        HudContent.BeginAnimation(OpacityProperty, fade);
        HudContentScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, 0.9, TimeSpan.FromMilliseconds(130)));
        HudContentScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, 0.9, TimeSpan.FromMilliseconds(130)));
        FadeOutElement(IslandShadow, 120);

        SyncRestingActivityVisual(animated: true);
    }

    /// <summary>Instantly clears any HUD (used by fullscreen hide, layout flips, and media expansion).</summary>
    private void ResetHudStateImmediate()
    {
        _hudDismissTimer.Stop();
        _hudActive = false;
        _hudHovered = false;
        _hudCurrent = null;
        HudContent.BeginAnimation(OpacityProperty, null);
        HudContent.Opacity = 0;
        HudContent.Visibility = Visibility.Collapsed;
        RunHudCleanup();
    }

    private void OnHudClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        var action = _hudCurrent?.OnClickAction;
        DismissHud();
        action?.Invoke();
    }

    private void OnHudHoverEnter()
    {
        _hudHovered = true;
        _hudDismissTimer.Stop();
    }

    private void RunHudCleanup()
    {
        foreach (var stop in _hudCleanup)
        {
            try { stop(); } catch { /* ignore */ }
        }
        _hudCleanup.Clear();

        HudIconHost.Children.Clear();
        HudRightHost.Children.Clear();
        if (_hudBarHost != null)
        {
            HudTextStack.Children.Remove(_hudBarHost);
            _hudBarHost = null;
        }
        _hudBarScale = null;
        _hudBarFill = null;
        _hudPercentText = null;
        _hudLevelGlyph = null;
        _hudSunRotate = null;
        _hudCapsKeyPressShift = null;
        _hudCapsKeyPressScale = null;
        _hudCapsKeyFlash = null;
        _hudCapsLed = null;
        _hudCapsLedGlow = null;
        _hudCapsArrowPath = null;
        _hudCapsBarPath = null;
        HudContent.HorizontalAlignment = HorizontalAlignment.Stretch;
        HudTextStack.Margin = new Thickness(11, 0, 10, 0);
        HudTitleText.MaxWidth = double.PositiveInfinity;
        HudSubtitleText.MaxWidth = double.PositiveInfinity;
        HudTitleText.Foreground = new SolidColorBrush(Color.FromArgb(0xF7, 0xFF, 0xFF, 0xFF));
    }

    // ─────────────────────────────────────────────────────────────────────
    // Visual builders
    // ─────────────────────────────────────────────────────────────────────

    private void BuildHudVisuals(IslandHudNotification n)
    {
        RunHudCleanup();

        HudTitleText.Text = MediaSessionService.SanitizeSingleLine(n.Title);
        string cleanSub = MediaSessionService.SanitizeSingleLine(n.Subtitle);
        bool hasSub = !string.IsNullOrWhiteSpace(cleanSub);
        HudSubtitleText.Text = cleanSub;
        HudSubtitleText.Visibility = hasSub ? Visibility.Visible : Visibility.Collapsed;

        switch (n.Kind)
        {
            case IslandHudKind.Volume:
                BuildVolumeHud(n);
                break;
            case IslandHudKind.Brightness:
                BuildBrightnessHud(n);
                break;
            case IslandHudKind.BatteryCharging:
            case IslandHudKind.BatteryFull:
            case IslandHudKind.BatteryDischarging:
            case IslandHudKind.BatteryLow:
                BuildBatteryHud(n);
                break;
            case IslandHudKind.AudioDevice:
                BuildAudioDeviceHud(n);
                break;
            case IslandHudKind.UsbConnected:
            case IslandHudKind.UsbRemoved:
                BuildUsbHud(n);
                break;
            case IslandHudKind.WifiConnected:
            case IslandHudKind.WifiDisconnected:
                BuildNetworkHud(n);
                break;
            case IslandHudKind.ClipboardImage:
            case IslandHudKind.ClipboardText:
            case IslandHudKind.ClipboardFiles:
                BuildClipboardHud(n);
                break;
            case IslandHudKind.CapsLock:
                BuildCapsLockHud(n);
                break;
            case IslandHudKind.DownloadComplete:
                BuildDownloadCompleteHud(n);
                break;
        }

        if (HudRightHost.Children.Count == 0 && _hudBarHost == null)
        {
            HudContent.HorizontalAlignment = HorizontalAlignment.Center;
            HudTextStack.Margin = new Thickness(10, 0, 2, 0);
            double maxTextW = Math.Max(80, GetHudWidth(n.Kind) - 72);
            HudTitleText.MaxWidth = maxTextW;
            HudSubtitleText.MaxWidth = maxTextW;
        }
        else
        {
            HudContent.HorizontalAlignment = HorizontalAlignment.Stretch;
            HudTextStack.Margin = new Thickness(11, 0, 10, 0);
            HudTitleText.MaxWidth = double.PositiveInfinity;
            HudSubtitleText.MaxWidth = double.PositiveInfinity;
        }
    }

    private static TextBlock MakeGlyph(string glyph, double size, Color color)
    {
        return new TextBlock
        {
            Text = glyph,
            FontFamily = IconFont,
            FontSize = size,
            Foreground = new SolidColorBrush(color),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            RenderTransformOrigin = new Point(0.5, 0.5),
        };
    }

    private void PopIn(UIElement el, double from = 0.4, int delayMs = 0, double amplitude = 0.5, int durationMs = 380)
    {
        var st = new ScaleTransform(from, from);
        if (el.RenderTransform is TransformGroup group)
        {
            group.Children.Insert(0, st);
        }
        else if (el.RenderTransform == null || el.RenderTransform == Transform.Identity)
        {
            el.RenderTransform = st;
        }
        else
        {
            var tg = new TransformGroup();
            tg.Children.Add(st);
            tg.Children.Add(el.RenderTransform);
            el.RenderTransform = tg;
        }
        el.RenderTransformOrigin = new Point(0.5, 0.5);

        var ease = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = amplitude };
        var anim = new DoubleAnimation(from, 1, TimeSpan.FromMilliseconds(durationMs))
        {
            BeginTime = TimeSpan.FromMilliseconds(delayMs),
            EasingFunction = ease,
        };
        st.BeginAnimation(ScaleTransform.ScaleXProperty, anim);
        st.BeginAnimation(ScaleTransform.ScaleYProperty, anim);
    }

    private void TrackRepeating(UIElement el, DependencyProperty prop, AnimationTimeline anim)
    {
        el.BeginAnimation(prop, anim);
        _hudCleanup.Add(() => el.BeginAnimation(prop, null));
    }

    private void TrackRepeating(Animatable target, DependencyProperty prop, AnimationTimeline anim)
    {
        target.BeginAnimation(prop, anim);
        _hudCleanup.Add(() => target.BeginAnimation(prop, null));
    }

    private void AddLevelBar(Brush fillBrush, double ratio)
    {
        var host = new Grid { Height = 6, Margin = new Thickness(0, 5, 0, 0) };
        host.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(3),
            Background = new SolidColorBrush(Color.FromArgb(0x2E, 0xFF, 0xFF, 0xFF)),
        });

        var scale = new ScaleTransform(0, 1);
        var fill = new Border
        {
            CornerRadius = new CornerRadius(3),
            Background = fillBrush,
            RenderTransformOrigin = new Point(0, 0.5),
            RenderTransform = scale,
        };
        host.Children.Add(fill);

        HudTextStack.Children.Add(host);
        _hudBarHost = host;
        _hudBarScale = scale;
        _hudBarFill = fill;
        AnimateBarTo(ratio, 300);
    }

    private void AnimateBarTo(double ratio, int durationMs)
    {
        if (_hudBarScale == null) return;
        double target = Math.Clamp(ratio, 0, 1);
        _hudBarScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(target, TimeSpan.FromMilliseconds(durationMs))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        });
    }

    private TextBlock AddPercentText(int percent, Color? color = null)
    {
        var tb = new TextBlock
        {
            Text = $"{percent}",
            FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI"),
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(color ?? Color.FromArgb(0xF2, 0xFF, 0xFF, 0xFF)),
            MinWidth = 30,
            TextAlignment = TextAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        };
        HudRightHost.Children.Add(tb);
        return tb;
    }

    private static string VolumeGlyphFor(int pct, bool muted)
    {
        if (muted) return "\uE74F";
        if (pct <= 0) return "\uE992";
        if (pct < 34) return "\uE993";
        if (pct < 67) return "\uE994";
        return "\uE995";
    }

    // ── Volume ───────────────────────────────────────────────────────────
    private void BuildVolumeHud(IslandHudNotification n)
    {
        int pct = n.Percent ?? 0;
        bool muted = n.Flag;
        HudSubtitleText.Visibility = Visibility.Collapsed;

        var glyph = MakeGlyph(VolumeGlyphFor(pct, muted), 19, muted ? HudRed : Colors.White);
        glyph.RenderTransform = new TranslateTransform();
        HudIconHost.Children.Add(glyph);
        _hudLevelGlyph = glyph;
        PopIn(glyph, 0.55);
        if (muted) ShakeElement(glyph);

        AddLevelBar(new SolidColorBrush(muted ? Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF) : Colors.White), muted ? 0 : pct / 100.0);
        _hudPercentText = AddPercentText(pct, muted ? Color.FromArgb(0x88, 0xFF, 0xFF, 0xFF) : null);
    }

    private void ShakeElement(FrameworkElement el)
    {
        TranslateTransform? tt = el.RenderTransform as TranslateTransform;
        if (tt == null && el.RenderTransform is TransformGroup tg)
        {
            tt = tg.Children.OfType<TranslateTransform>().FirstOrDefault();
        }
        if (tt == null) return;

        var kf = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(380) };
        double[] xs = { 0, -3.5, 3.5, -2.5, 2.5, -1, 0 };
        for (int i = 0; i < xs.Length; i++)
        {
            kf.KeyFrames.Add(new EasingDoubleKeyFrame(xs[i], KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(i * 380.0 / (xs.Length - 1)))));
        }
        tt.BeginAnimation(TranslateTransform.XProperty, kf);
    }

    // ── Brightness ───────────────────────────────────────────────────────
    private void BuildBrightnessHud(IslandHudNotification n)
    {
        int pct = n.Percent ?? 0;
        HudSubtitleText.Visibility = Visibility.Collapsed;

        var rotate = new RotateTransform(0);
        var sun = MakeGlyph("\uE706", 19, HudGold);
        sun.RenderTransform = rotate;
        sun.Effect = new DropShadowEffect { Color = HudGold, BlurRadius = 10, ShadowDepth = 0, Opacity = 0.55 };
        HudIconHost.Children.Add(sun);
        _hudLevelGlyph = sun;
        _hudSunRotate = rotate;

        PopIn(sun, 0.5);
        rotate.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(-60, 0, TimeSpan.FromMilliseconds(650))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        });

        var gold = new LinearGradientBrush(Color.FromRgb(255, 196, 60), Colors.White, 0);
        AddLevelBar(gold, pct / 100.0);
        _hudPercentText = AddPercentText(pct);
    }

    private void UpdateLevelHudInPlace(IslandHudNotification n)
    {
        int pct = n.Percent ?? 0;
        HudTitleText.Text = n.Title;

        if (n.Kind == IslandHudKind.Volume)
        {
            bool muted = n.Flag;
            if (_hudLevelGlyph != null)
            {
                string nextGlyph = VolumeGlyphFor(pct, muted);
                bool glyphChanged = _hudLevelGlyph.Text != nextGlyph;
                _hudLevelGlyph.Text = nextGlyph;
                _hudLevelGlyph.Foreground = new SolidColorBrush(muted ? HudRed : Colors.White);
                if (muted && glyphChanged) ShakeElement(_hudLevelGlyph);
                else if (glyphChanged) PopIn(_hudLevelGlyph, 0.82, amplitude: 0.6, durationMs: 260);
            }
            if (_hudBarFill != null)
            {
                _hudBarFill.Background = new SolidColorBrush(muted ? Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF) : Colors.White);
            }
            AnimateBarTo(muted ? 0 : pct / 100.0, 160);
            if (_hudPercentText != null)
            {
                _hudPercentText.Text = $"{pct}";
                _hudPercentText.Foreground = new SolidColorBrush(muted ? Color.FromArgb(0x88, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0xF2, 0xFF, 0xFF, 0xFF));
            }
        }
        else if (n.Kind == IslandHudKind.Brightness)
        {
            AnimateBarTo(pct / 100.0, 160);
            if (_hudPercentText != null) _hudPercentText.Text = $"{pct}";
            if (_hudSunRotate != null)
            {
                double cur = _hudSunRotate.Angle;
                _hudSunRotate.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(cur, cur + 30, TimeSpan.FromMilliseconds(260))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                });
            }
        }
        else if (n.Kind == IslandHudKind.CapsLock)
        {
            AnimateCapsLockState(n.Flag, isInitial: false);
        }
    }

    // ── Battery ──────────────────────────────────────────────────────────
    private void BuildBatteryHud(IslandHudNotification n)
    {
        int pct = Math.Clamp(n.Percent ?? 0, 0, 100);
        bool charging = n.Kind is IslandHudKind.BatteryCharging or IslandHudKind.BatteryFull;
        bool low = n.Kind == IslandHudKind.BatteryLow;

        Color fillColor = charging
            ? HudGreen
            : low
                ? (pct <= 10 ? HudRed : HudOrange)
                : (pct <= 20 ? HudOrange : Colors.White);

        var root = new Grid { Width = 30, Height = 30 };

        var body = new Border
        {
            Width = 25,
            Height = 13,
            CornerRadius = new CornerRadius(3.8),
            BorderThickness = new Thickness(1.4),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0xD8, 0xFF, 0xFF, 0xFF)),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(1, 0, 0, 0),
            Padding = new Thickness(1.6),
        };
        var fillScale = new ScaleTransform(0, 1);
        var fill = new Border
        {
            CornerRadius = new CornerRadius(2),
            Background = new SolidColorBrush(fillColor),
            RenderTransformOrigin = new Point(0, 0.5),
            RenderTransform = fillScale,
        };
        body.Child = fill;
        root.Children.Add(body);

        root.Children.Add(new Border
        {
            Width = 2.2,
            Height = 5,
            CornerRadius = new CornerRadius(0, 1.2, 1.2, 0),
            Background = new SolidColorBrush(Color.FromArgb(0xC8, 0xFF, 0xFF, 0xFF)),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(26.6, 0, 0, 0),
        });

        HudIconHost.Children.Add(root);

        // "Filling battery" animation from empty to actual level
        fillScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(charging ? 0.05 : pct / 100.0 + 0.15, Math.Max(0.06, pct / 100.0), TimeSpan.FromMilliseconds(charging ? 900 : 500))
        {
            BeginTime = TimeSpan.FromMilliseconds(120),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        });

        if (charging)
        {
            var bolt = MakeGlyph("\uE945", 11.5, Colors.White);
            bolt.Margin = new Thickness(0, 0, 3, 0);
            var glow = new DropShadowEffect { Color = HudGreen, BlurRadius = 12, ShadowDepth = 0, Opacity = 0.9 };
            bolt.Effect = glow;
            root.Children.Add(bolt);
            PopIn(bolt, 0.1, delayMs: 160, amplitude: 0.9, durationMs: 460);

            TrackRepeating(glow, DropShadowEffect.OpacityProperty, new DoubleAnimation(0.95, 0.25, TimeSpan.FromMilliseconds(620))
            {
                AutoReverse = true,
                RepeatBehavior = new RepeatBehavior(3),
            });
        }
        else if (low)
        {
            HudTitleText.Foreground = new SolidColorBrush(pct <= 10 ? HudRed : HudOrange);
            TrackRepeating(root, OpacityProperty, new DoubleAnimation(1, 0.38, TimeSpan.FromMilliseconds(700))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
            });
        }
        else
        {
            PopIn(root, 0.7, amplitude: 0.4);
        }

        AddPercentText(pct, charging ? HudGreen : (low ? fillColor : null)).Text = $"{pct}%";
        HudSubtitleText.Visibility = low && !string.IsNullOrWhiteSpace(n.Subtitle) ? Visibility.Visible : Visibility.Collapsed;
    }

    // ── Bluetooth / Audio device ─────────────────────────────────────────
    private void BuildAudioDeviceHud(IslandHudNotification n)
    {
        bool headset = n.Flag;
        Color accent = headset ? HudBlue : Colors.White;

        for (int i = 0; i < 2; i++)
        {
            var ring = new Ellipse
            {
                Width = 30,
                Height = 30,
                Stroke = new SolidColorBrush(accent),
                StrokeThickness = 1.4,
                Opacity = 0,
                RenderTransformOrigin = new Point(0.5, 0.5),
            };
            var rs = new ScaleTransform(0.5, 0.5);
            ring.RenderTransform = rs;
            HudIconHost.Children.Add(ring);

            var begin = TimeSpan.FromMilliseconds(180 + i * 420);
            var scaleAnim = new DoubleAnimation(0.55, 1.75, TimeSpan.FromMilliseconds(1050))
            {
                BeginTime = begin,
                RepeatBehavior = new RepeatBehavior(2),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            };
            TrackRepeating(rs, ScaleTransform.ScaleXProperty, scaleAnim);
            TrackRepeating(rs, ScaleTransform.ScaleYProperty, scaleAnim);
            TrackRepeating(ring, OpacityProperty, new DoubleAnimation(0.85, 0, TimeSpan.FromMilliseconds(1050))
            {
                BeginTime = begin,
                RepeatBehavior = new RepeatBehavior(2),
            });
        }

        var icon = MakeGlyph(headset ? "\uE7F6" : "\uE7F5", 18, accent);
        HudIconHost.Children.Add(icon);
        PopIn(icon, 0.3, amplitude: 0.7);

        if (headset)
        {
            var bt = MakeGlyph("\uE702", 13, HudBlue);
            HudRightHost.Children.Add(bt);
            PopIn(bt, 0.2, delayMs: 260, amplitude: 0.8);
        }
    }

    // ── USB drive ────────────────────────────────────────────────────────
    private void BuildUsbHud(IslandHudNotification n)
    {
        bool connected = n.Kind == IslandHudKind.UsbConnected;
        var icon = MakeGlyph("\uE88E", 18, Colors.White);
        var tt = new TranslateTransform(0, connected ? -12 : 0);
        icon.RenderTransform = tt;
        HudIconHost.Children.Add(icon);

        if (connected)
        {
            tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-12, 0, TimeSpan.FromMilliseconds(460))
            {
                BeginTime = TimeSpan.FromMilliseconds(80),
                EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.6 },
            });
            icon.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)) { BeginTime = TimeSpan.FromMilliseconds(80) });

            if (!string.IsNullOrWhiteSpace(n.ActionLabel))
            {
                var pill = new Border
                {
                    CornerRadius = new CornerRadius(11),
                    Padding = new Thickness(12, 3.5, 12, 4),
                    Background = new SolidColorBrush(Color.FromArgb(0x2C, 0xFF, 0xFF, 0xFF)),
                    Child = new TextBlock
                    {
                        Text = n.ActionLabel,
                        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"),
                        FontSize = 11.5,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = Brushes.White,
                    },
                };
                pill.MouseEnter += (_, _) => pill.Background = new SolidColorBrush(Color.FromArgb(0x48, 0xFF, 0xFF, 0xFF));
                pill.MouseLeave += (_, _) => pill.Background = new SolidColorBrush(Color.FromArgb(0x2C, 0xFF, 0xFF, 0xFF));
                HudRightHost.Children.Add(pill);
                PopIn(pill, 0.6, delayMs: 220, amplitude: 0.5);
            }
        }
        else
        {
            tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, -9, TimeSpan.FromMilliseconds(520))
            {
                BeginTime = TimeSpan.FromMilliseconds(180),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn },
            });
            icon.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0.35, TimeSpan.FromMilliseconds(520)) { BeginTime = TimeSpan.FromMilliseconds(180) });
        }
    }

    // ── Wi-Fi / Ethernet ─────────────────────────────────────────────────
    private void BuildNetworkHud(IslandHudNotification n)
    {
        bool connected = n.Kind == IslandHudKind.WifiConnected;
        bool ethernet = n.Flag;

        if (connected && ethernet)
        {
            var eth = MakeGlyph("\uE839", 18, Colors.White);
            HudIconHost.Children.Add(eth);
            PopIn(eth, 0.3, amplitude: 0.6);
            AddStatusDot(HudGreen, 260);
            return;
        }

        if (connected)
        {
            // Wi-Fi arcs light up sequentially from the dot outward
            string[] layers = { "\uE872", "\uE873", "\uE874", "\uE701" };
            for (int i = 0; i < layers.Length; i++)
            {
                var g = MakeGlyph(layers[i], 18, Colors.White);
                g.Opacity = 0;
                HudIconHost.Children.Add(g);
                g.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160))
                {
                    BeginTime = TimeSpan.FromMilliseconds(100 + i * 130),
                });
            }
            AddStatusDot(HudGreen, 680);
            return;
        }

        // Disconnected: dimmed Wi-Fi with an animated red slash
        HudTitleText.Foreground = new SolidColorBrush(Color.FromRgb(255, 140, 130));
        var dim = MakeGlyph("\uE701", 18, Color.FromArgb(0x70, 0xFF, 0xFF, 0xFF));
        HudIconHost.Children.Add(dim);
        var slash = new Line
        {
            X1 = 7,
            Y1 = 23,
            X2 = 23,
            Y2 = 7,
            Stroke = new SolidColorBrush(HudRed),
            StrokeThickness = 2,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeDashArray = new DoubleCollection { 12, 12 },
            StrokeDashOffset = 12,
        };
        HudIconHost.Children.Add(slash);
        slash.BeginAnimation(Shape.StrokeDashOffsetProperty, new DoubleAnimation(12, 0, TimeSpan.FromMilliseconds(320))
        {
            BeginTime = TimeSpan.FromMilliseconds(160),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        });
        ShakeHost();
    }

    private void ShakeHost()
    {
        var tt = new TranslateTransform();
        HudIconHost.RenderTransform = tt;
        var kf = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(380), BeginTime = TimeSpan.FromMilliseconds(420) };
        double[] xs = { 0, -3, 3, -2, 2, 0 };
        for (int i = 0; i < xs.Length; i++)
        {
            kf.KeyFrames.Add(new LinearDoubleKeyFrame(xs[i], KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(i * 76))));
        }
        tt.BeginAnimation(TranslateTransform.XProperty, kf);
        _hudCleanup.Add(() => HudIconHost.RenderTransform = Transform.Identity);
    }

    private void AddStatusDot(Color color, int delayMs)
    {
        var dot = new Ellipse
        {
            Width = 8,
            Height = 8,
            Fill = new SolidColorBrush(color),
            Effect = new DropShadowEffect { Color = color, BlurRadius = 8, ShadowDepth = 0, Opacity = 0.8 },
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 2, 0),
        };
        HudRightHost.Children.Add(dot);
        PopIn(dot, 0, delayMs: delayMs, amplitude: 1.0, durationMs: 360);
    }

    // ── Clipboard / Screenshot ───────────────────────────────────────────
    private void BuildClipboardHud(IslandHudNotification n)
    {
        if (n.Kind == IslandHudKind.ClipboardImage && n.PreviewThumbnail != null)
        {
            var thumb = new Border
            {
                Width = 30,
                Height = 30,
                CornerRadius = new CornerRadius(7),
                BorderThickness = new Thickness(1),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)),
                Background = new ImageBrush(n.PreviewThumbnail) { Stretch = Stretch.UniformToFill },
                RenderTransformOrigin = new Point(0.5, 0.5),
            };
            var rot = new RotateTransform(-10);
            thumb.RenderTransform = rot;
            HudIconHost.Children.Add(thumb);
            PopIn(thumb, 0.45, amplitude: 0.6, durationMs: 420);
            rot.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(-10, 0, TimeSpan.FromMilliseconds(420))
            {
                EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.5 },
            });
        }
        else
        {
            var icon = MakeGlyph(n.Kind == IslandHudKind.ClipboardFiles ? "\uE8B7" : "\uE8C8", 17, Colors.White);
            HudIconHost.Children.Add(icon);
            PopIn(icon, 0.4, amplitude: 0.6);
        }

        HudRightHost.Children.Add(BuildAnimatedCheck(delayMs: 200));
    }

    private Grid BuildAnimatedCheck(int delayMs)
    {
        var host = new Grid { Width = 21, Height = 21 };
        var circle = new Ellipse { Fill = new SolidColorBrush(HudGreen) };
        host.Children.Add(circle);
        var check = new Path
        {
            Data = Geometry.Parse("M6,10.8 L9.2,13.8 L15.2,7.4"),
            Stroke = Brushes.White,
            StrokeThickness = 2.1,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            StrokeDashArray = new DoubleCollection { 7, 7 },
            StrokeDashOffset = 7,
        };
        host.Children.Add(check);

        PopIn(host, 0, delayMs: delayMs, amplitude: 0.8, durationMs: 340);
        check.BeginAnimation(Shape.StrokeDashOffsetProperty, new DoubleAnimation(7, 0, TimeSpan.FromMilliseconds(280))
        {
            BeginTime = TimeSpan.FromMilliseconds(delayMs + 190),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        });
        return host;
    }

    // ── Caps Lock (realistic monochrome 3D pressing keycap) ────────────────
    private void BuildCapsLockHud(IslandHudNotification n)
    {
        bool on = n.Flag;
        HudSubtitleText.Visibility = Visibility.Collapsed;

        // 32x29 monochrome 3D keycap (stationary bottom skirt + movable top cap face)
        var keyContainer = new Grid
        {
            Width = 30,
            Height = 28,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };

        // Stationary lower keycap skirt / shadow lip
        keyContainer.Children.Add(new Border
        {
            Width = 30,
            Height = 25,
            CornerRadius = new CornerRadius(6.5),
            Background = new SolidColorBrush(Color.FromRgb(0x13, 0x15, 0x18)),
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x2A, 0xFF, 0xFF, 0xFF)),
            VerticalAlignment = VerticalAlignment.Bottom,
        });

        var pressScale = new ScaleTransform(1, 1);
        var pressShift = new TranslateTransform(0, 0);
        var capTransforms = new TransformGroup();
        capTransforms.Children.Add(pressScale);
        capTransforms.Children.Add(pressShift);

        var capFace = new Border
        {
            Width = 30,
            Height = 22.5,
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x4C, 0xFF, 0xFF, 0xFF)),
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 0.5, 0, 0),
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = capTransforms,
            Background = new LinearGradientBrush(
                Color.FromRgb(0x36, 0x39, 0x42),
                Color.FromRgb(0x24, 0x27, 0x2D),
                90),
        };

        var capInner = new Grid();

        // Subtle click highlight flash overlay
        var keyFlash = new Border
        {
            CornerRadius = new CornerRadius(5.5),
            Background = new SolidColorBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF)),
            Opacity = 0,
            IsHitTestVisible = false,
        };
        capInner.Children.Add(keyFlash);

        // Tiny top-left keycap LED (bright green when ON, dim matte when OFF)
        var ledGlow = new DropShadowEffect
        {
            Color = HudGreen,
            BlurRadius = 6,
            ShadowDepth = 0,
            Opacity = on ? 0 : 0.95,
        };
        var led = new Ellipse
        {
            Width = 4,
            Height = 4,
            Margin = new Thickness(4, 3.5, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Fill = new SolidColorBrush(on ? Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF) : HudGreen),
            Effect = ledGlow,
        };
        capInner.Children.Add(led);

        // Crisp centered Caps Lock arrow + base bar (beside the LED)
        var arrowPath = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M7,2.0 L11.8,7.2 L9.0,7.2 L9.0,9.8 L5.0,9.8 L5.0,7.2 L2.2,7.2 Z"),
            Fill = Brushes.White,
        };
        var barPath = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M4.8,11.4 L9.2,11.4"),
            Stroke = Brushes.White,
            StrokeThickness = 1.6,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
        };
        var iconCanvas = new Canvas
        {
            Width = 14,
            Height = 14,
            Margin = new Thickness(2, 1, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        iconCanvas.Children.Add(arrowPath);
        iconCanvas.Children.Add(barPath);
        capInner.Children.Add(iconCanvas);

        capFace.Child = capInner;
        keyContainer.Children.Add(capFace);
        HudIconHost.Children.Add(keyContainer);

        _hudCapsKeyPressShift = pressShift;
        _hudCapsKeyPressScale = pressScale;
        _hudCapsKeyFlash = keyFlash;
        _hudCapsLed = led;
        _hudCapsLedGlow = ledGlow;
        _hudCapsArrowPath = arrowPath;
        _hudCapsBarPath = barPath;

        PopIn(keyContainer, 0.8, amplitude: 0.35, durationMs: 220);
        AnimateCapsLockState(on, isInitial: true);
    }

    private void AnimateCapsLockState(bool on, bool isInitial)
    {
        int beginMs = isInitial ? 80 : 0;
        var beginTime = TimeSpan.FromMilliseconds(beginMs);
        var downEase = new CubicEase { EasingMode = EasingMode.EaseOut };
        var springUpEase = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.45 };

        // Physical key-down (+3.0px) and spring-up back to rest (0px)
        if (_hudCapsKeyPressShift != null)
        {
            var pressY = new DoubleAnimationUsingKeyFrames { BeginTime = beginTime, Duration = TimeSpan.FromMilliseconds(320) };
            pressY.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            pressY.KeyFrames.Add(new EasingDoubleKeyFrame(3.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(90)), downEase));
            pressY.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(320)), springUpEase));
            _hudCapsKeyPressShift.BeginAnimation(TranslateTransform.YProperty, pressY);
        }

        if (_hudCapsKeyPressScale != null)
        {
            var scaleKf = new DoubleAnimationUsingKeyFrames { BeginTime = beginTime, Duration = TimeSpan.FromMilliseconds(320) };
            scaleKf.KeyFrames.Add(new LinearDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            scaleKf.KeyFrames.Add(new EasingDoubleKeyFrame(0.95, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(90)), downEase));
            scaleKf.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(320)), springUpEase));
            _hudCapsKeyPressScale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleKf);
            _hudCapsKeyPressScale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleKf);
        }

        // Tactile keycap click flash peaking at key bottom (90ms)
        if (_hudCapsKeyFlash != null)
        {
            var flashKf = new DoubleAnimationUsingKeyFrames { BeginTime = beginTime, Duration = TimeSpan.FromMilliseconds(260) };
            flashKf.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            flashKf.KeyFrames.Add(new LinearDoubleKeyFrame(0.85, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(90))));
            flashKf.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(260))));
            _hudCapsKeyFlash.BeginAnimation(OpacityProperty, flashKf);
        }

        // LED toggles cleanly right when the key hits bottom
        int ledDelayMs = beginMs + 85;
        if (_hudCapsLed != null)
        {
            Color targetLedColor = on ? HudGreen : Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF);
            var ledBrush = new SolidColorBrush(on ? Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF) : HudGreen);
            if (_hudCapsLed.Fill is SolidColorBrush curBrush && !curBrush.IsFrozen)
            {
                ledBrush = curBrush;
            }
            else
            {
                _hudCapsLed.Fill = ledBrush;
            }
            ledBrush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(targetLedColor, TimeSpan.FromMilliseconds(140))
            {
                BeginTime = TimeSpan.FromMilliseconds(ledDelayMs),
                EasingFunction = downEase,
            });
        }

        _hudCapsLedGlow?.BeginAnimation(DropShadowEffect.OpacityProperty, new DoubleAnimation(on ? 0.95 : 0.0, TimeSpan.FromMilliseconds(140))
        {
            BeginTime = TimeSpan.FromMilliseconds(ledDelayMs),
            EasingFunction = downEase,
        });

        double targetOpacity = on ? 1.0 : 0.58;
        _hudCapsArrowPath?.BeginAnimation(OpacityProperty, new DoubleAnimation(targetOpacity, TimeSpan.FromMilliseconds(160))
        {
            BeginTime = TimeSpan.FromMilliseconds(ledDelayMs),
        });
        _hudCapsBarPath?.BeginAnimation(OpacityProperty, new DoubleAnimation(targetOpacity, TimeSpan.FromMilliseconds(160))
        {
            BeginTime = TimeSpan.FromMilliseconds(ledDelayMs),
        });

        HudTitleText.Foreground = new SolidColorBrush(on
            ? Color.FromArgb(0xF7, 0xFF, 0xFF, 0xFF)
            : Color.FromArgb(0xA8, 0xFF, 0xFF, 0xFF));
    }

    // ── Download Complete ────────────────────────────────────────────────
    private void BuildDownloadCompleteHud(IslandHudNotification n)
    {
        var check = BuildAnimatedCheck(delayMs: 80);
        check.Width = 26;
        check.Height = 26;
        HudIconHost.Children.Add(check);

        if (!string.IsNullOrWhiteSpace(n.ActionLabel))
        {
            var pill = new Border
            {
                CornerRadius = new CornerRadius(11),
                Padding = new Thickness(12, 3.5, 12, 4),
                Background = new SolidColorBrush(Color.FromArgb(0x2C, 0xFF, 0xFF, 0xFF)),
                Child = new TextBlock
                {
                    Text = n.ActionLabel,
                    FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"),
                    FontSize = 11.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Brushes.White,
                },
            };
            pill.MouseEnter += (_, _) => pill.Background = new SolidColorBrush(Color.FromArgb(0x48, 0xFF, 0xFF, 0xFF));
            pill.MouseLeave += (_, _) => pill.Background = new SolidColorBrush(Color.FromArgb(0x2C, 0xFF, 0xFF, 0xFF));
            HudRightHost.Children.Add(pill);
            PopIn(pill, 0.6, delayMs: 180, amplitude: 0.5);
        }
    }
}
