using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using HarmonyShell.Services;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using Control = System.Windows.Controls.Control;
using Cursors = System.Windows.Input.Cursors;
using FontFamily = System.Windows.Media.FontFamily;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Orientation = System.Windows.Controls.Orientation;
using Point = System.Windows.Point;
using VerticalAlignment = System.Windows.VerticalAlignment;

namespace HarmonyShell.Windows;

/// <summary>
/// Animated Live Activities (Live Download Tracker + Quick Countdown / Pomodoro Timer)
/// hosted natively inside Dynamic Island with 0% idle CPU when inactive.
/// </summary>
public partial class DynamicIslandWindow
{
    internal enum LiveActivityMode
    {
        None,
        Media,
        Download,
        Timer,
    }

    private static readonly Color LiveAmber = Color.FromRgb(255, 159, 10);

    private const double TimerExpandedWidth = 324;
    private const double TimerExpandedHeight = 132;
    private const double TimerAlertWidth = 296;
    private const double TimerAlertHeight = 62;
    private const double DownloadExpandedWidth = 328;
    private const double DownloadExpandedHeight = 116;

    private readonly List<Action> _liveCompactCleanup = new();
    private readonly List<Action> _liveExpandedCleanup = new();

    private DownloadActivitySnapshot _downloadState = new(false, string.Empty, 0, 0, string.Empty);
    private TimerActivitySnapshot _timerState = new(false, false, false, 0, 0, string.Empty);
    private LiveActivityMode _activeCompactMode = LiveActivityMode.None;
    private LiveActivityMode _activeExpandedMode = LiveActivityMode.None;
    private bool _timerBuiltAsFinishedAlert;

    private double _currentExpandedWidth = ExpandedWidth;
    private double _currentExpandedHeight = ExpandedHeight;

    // Live-updating UI element references for zero-flicker ticks
    private TextBlock? _timerBigCountdownText;
    private TextBlock? _timerSubLabelText;
    private TextBlock? _timerPauseBtnText;
    private System.Windows.Shapes.Path? _timerRingProgressArc;
    private Ellipse? _liveCompactPulseDot;
    private TextBlock? _dlExpandedFileText;
    private TextBlock? _dlExpandedMetaText;

    public event Action? TimerTogglePauseRequested;
    public event Action<int>? TimerAddMinutesRequested;
    public event Action? TimerCancelRequested;
    public event Action? TimerDismissAlertRequested;
    public event Action? OpenDownloadsFolderRequested;

    private bool HasAnyExpandableActivity =>
        _hasMedia || _downloadState.IsActive || _timerState.IsActive;

    private LiveActivityMode ResolveHighestPriorityActivity()
    {
        if (_timerState.IsActive) return LiveActivityMode.Timer;
        if (_downloadState.IsActive) return LiveActivityMode.Download;
        if (_hasMedia) return LiveActivityMode.Media;
        return LiveActivityMode.None;
    }

    internal void UpdateDownloadActivity(DownloadActivitySnapshot state)
    {
        bool wasActive = _downloadState.IsActive;
        _downloadState = state;

        if (!state.IsActive)
        {
            if (_isExpanded && _activeExpandedMode == LiveActivityMode.Download)
            {
                Collapse();
                return;
            }
            if (!_hudActive && !_isExpanded && wasActive)
            {
                SyncRestingActivityVisual(animated: true);
            }
            return;
        }

        if (_isExpanded && _activeExpandedMode == LiveActivityMode.Download)
        {
            UpdateDownloadExpandedInPlace(state);
            return;
        }

        if (!_hudActive && !_isExpanded)
        {
            if (_activeCompactMode == LiveActivityMode.Download && LiveCompactContent.Visibility == Visibility.Visible)
            {
                UpdateDownloadCompactInPlace(state);
            }
            else
            {
                SyncRestingActivityVisual(animated: true);
            }
        }
    }

    internal void UpdateTimerActivity(TimerActivitySnapshot state)
    {
        bool wasActive = _timerState.IsActive;
        bool wasFinished = _timerState.IsFinished;
        _timerState = state;

        if (!state.IsActive)
        {
            if (_isExpanded && _activeExpandedMode == LiveActivityMode.Timer)
            {
                Collapse();
                return;
            }
            if (!_hudActive && !_isExpanded && wasActive)
            {
                SyncRestingActivityVisual(animated: true);
            }
            return;
        }

        // Auto-expand into attention-grabbing ringing alert when timer hits 00:00
        if (state.IsFinished && !wasFinished)
        {
            if (!_isFullscreenHidden)
            {
                Expand(LiveActivityMode.Timer);
            }
            return;
        }

        if (_isExpanded && _activeExpandedMode == LiveActivityMode.Timer)
        {
            if (_timerBuiltAsFinishedAlert != state.IsFinished)
            {
                BuildLiveExpandedCard(LiveActivityMode.Timer);
            }
            else
            {
                UpdateTimerExpandedInPlace(state);
            }
            return;
        }

        if (!_hudActive && !_isExpanded)
        {
            if (_activeCompactMode == LiveActivityMode.Timer && LiveCompactContent.Visibility == Visibility.Visible)
            {
                UpdateTimerCompactInPlace(state);
            }
            else
            {
                SyncRestingActivityVisual(animated: true);
            }
        }
    }

    internal void ShowDownloadCompletedHud(string finalPath, string fileName, long totalBytes)
    {
        if (_isFullscreenHidden || !IsVisible) return;
        string sizeText = FormatBytes(totalBytes);
        string sub = string.IsNullOrWhiteSpace(sizeText) ? fileName : $"{fileName}  •  {sizeText}";
        ShowHud(new IslandHudNotification(
            Kind: IslandHudKind.DownloadComplete,
            Title: Loc.T("download.complete"),
            Subtitle: sub,
            DurationMs: 4200,
            ActionLabel: Loc.T("common.open"),
            OnClickAction: () =>
            {
                try
                {
                    Process.Start(new ProcessStartInfo { FileName = finalPath, UseShellExecute = true });
                }
                catch
                {
                    // Ignore open failure
                }
            }));
    }

    /// <summary>
    /// Transitions the resting Dynamic Island seamlessly to the highest-priority live activity
    /// (Timer > Download > Media > Idle) and enforces WS_EX_TRANSPARENT when truly idle.
    /// </summary>
    private void SyncRestingActivityVisual(bool animated)
    {
        if (_hudActive || _isExpanded) return;

        LiveActivityMode target = ResolveHighestPriorityActivity();
        _activeExpandedMode = LiveActivityMode.None;

        var morphEase = new QuarticEase { EasingMode = EasingMode.EaseOut };

        if (target == LiveActivityMode.None)
        {
            _activeCompactMode = LiveActivityMode.None;
            StopLiveCompactAnimations();
            SetClickThrough(true);
            StopEqAnimations();

            if (animated)
            {
                FadeOutElement(CompactContent, 90);
                FadeOutElement(LiveCompactContent, 90);
                FadeOutElement(ExpandedContent, 90);
                FadeOutElement(LiveExpandedContent, 90);
                AnimateCardGeometry(IdleWidth, IdleHeight, GetIdleRadius(), TimeSpan.FromMilliseconds(260), morphEase);
                IdleContent.Visibility = Visibility.Visible;
                IdleContent.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180))
                {
                    BeginTime = TimeSpan.FromMilliseconds(80),
                });
            }
            else
            {
                ApplyCardGeometryImmediate(IdleWidth, IdleHeight, GetIdleRadius());
                CompactContent.Visibility = Visibility.Collapsed;
                CompactContent.Opacity = 0;
                LiveCompactContent.Visibility = Visibility.Collapsed;
                LiveCompactContent.Opacity = 0;
                IdleContent.Visibility = Visibility.Visible;
                IdleContent.Opacity = 1;
            }
            return;
        }

        SetClickThrough(false);

        if (target == LiveActivityMode.Media)
        {
            _activeCompactMode = LiveActivityMode.Media;
            StopLiveCompactAnimations();
            FadeOutElement(LiveCompactContent, 80);
            FadeOutElement(IdleContent, 80);

            if (animated)
            {
                AnimateCardGeometry(CompactWidth, CompactHeight, GetCompactRadius(), TimeSpan.FromMilliseconds(270), morphEase);
                CompactContent.Visibility = Visibility.Visible;
                CompactContent.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160))
                {
                    BeginTime = TimeSpan.FromMilliseconds(60),
                });
            }
            else
            {
                ApplyCardGeometryImmediate(CompactWidth, CompactHeight, GetCompactRadius());
                IdleContent.Visibility = Visibility.Collapsed;
                LiveCompactContent.Visibility = Visibility.Collapsed;
                CompactContent.Visibility = Visibility.Visible;
                CompactContent.Opacity = 1;
            }

            if (_isPlaying) StartEqAnimations();
            if (IsVisible && !_isFullscreenHidden) EnsureTopmostWithoutActivating();
            return;
        }

        // Live Compact Activity (Timer or Download)
        _activeCompactMode = target;
        StopEqAnimations();
        FadeOutElement(CompactContent, 80);
        FadeOutElement(IdleContent, 80);

        BuildLiveCompactPill(target);
        double pillW = target == LiveActivityMode.Timer ? 186 : 236;

        if (animated)
        {
            AnimateCardGeometry(pillW, CompactHeight, GetCompactRadius(), TimeSpan.FromMilliseconds(270), morphEase);
            LiveCompactContent.Visibility = Visibility.Visible;
            LiveCompactContent.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160))
            {
                BeginTime = TimeSpan.FromMilliseconds(60),
            });
        }
        else
        {
            ApplyCardGeometryImmediate(pillW, CompactHeight, GetCompactRadius());
            IdleContent.Visibility = Visibility.Collapsed;
            CompactContent.Visibility = Visibility.Collapsed;
            LiveCompactContent.Visibility = Visibility.Visible;
            LiveCompactContent.Opacity = 1;
        }

        if (IsVisible && !_isFullscreenHidden) EnsureTopmostWithoutActivating();
    }

    private void StopLiveCompactAnimations()
    {
        foreach (var stop in _liveCompactCleanup)
        {
            try { stop(); } catch { /* ignore */ }
        }
        _liveCompactCleanup.Clear();
        LiveCompactIconHost.Children.Clear();
        _liveCompactPulseDot = null;
    }

    private void StopLiveExpandedAnimations()
    {
        foreach (var stop in _liveExpandedCleanup)
        {
            try { stop(); } catch { /* ignore */ }
        }
        _liveExpandedCleanup.Clear();
        LiveExpandedContent.Children.Clear();
        _timerBigCountdownText = null;
        _timerSubLabelText = null;
        _timerPauseBtnText = null;
        _timerRingProgressArc = null;
        _dlExpandedFileText = null;
        _dlExpandedMetaText = null;
    }

    private void BuildLiveCompactPill(LiveActivityMode mode)
    {
        StopLiveCompactAnimations();

        if (mode == LiveActivityMode.Timer)
        {
            var ring = new Border
            {
                Width = 14,
                Height = 14,
                CornerRadius = new CornerRadius(7),
                BorderThickness = new Thickness(1.5),
                BorderBrush = new SolidColorBrush(LiveAmber),
                Background = new SolidColorBrush(Color.FromArgb(0x28, 0xFF, 0x9F, 0x0A)),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            var dot = new Ellipse
            {
                Width = 5,
                Height = 5,
                Fill = new SolidColorBrush(LiveAmber),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            ring.Child = dot;
            LiveCompactIconHost.Children.Add(ring);
            _liveCompactPulseDot = dot;

            if (!_timerState.IsPaused && !_timerState.IsFinished)
            {
                var pulse = new DoubleAnimation(1.0, 0.35, TimeSpan.FromMilliseconds(750))
                {
                    AutoReverse = true,
                    RepeatBehavior = RepeatBehavior.Forever,
                    EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
                };
                dot.BeginAnimation(OpacityProperty, pulse);
                _liveCompactCleanup.Add(() => dot.BeginAnimation(OpacityProperty, null));
            }
            else
            {
                dot.Opacity = 0.55;
            }

            LiveCompactTitleText.HorizontalAlignment = HorizontalAlignment.Left;
            LiveCompactTitleText.Foreground = new SolidColorBrush(Color.FromArgb(0xD8, 0xFF, 0xFF, 0xFF));
            LiveCompactMetaText.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xB3, 0x40));
            UpdateTimerCompactInPlace(_timerState);
        }
        else if (mode == LiveActivityMode.Download)
        {
            var arrowShift = new TranslateTransform(0, -2.5);
            var arrow = new TextBlock
            {
                Text = "\uE896",
                FontFamily = IconFont,
                FontSize = 13,
                Foreground = new SolidColorBrush(Color.FromArgb(0xF2, 0xFF, 0xFF, 0xFF)),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                RenderTransform = arrowShift,
            };
            LiveCompactIconHost.Children.Add(arrow);

            var glide = new DoubleAnimation(-2.8, 2.8, TimeSpan.FromMilliseconds(950))
            {
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
            };
            arrowShift.BeginAnimation(TranslateTransform.YProperty, glide);
            var fade = new DoubleAnimation(0.55, 1.0, TimeSpan.FromMilliseconds(475))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
            };
            arrow.BeginAnimation(OpacityProperty, fade);
            _liveCompactCleanup.Add(() =>
            {
                arrowShift.BeginAnimation(TranslateTransform.YProperty, null);
                arrow.BeginAnimation(OpacityProperty, null);
            });

            LiveCompactTitleText.HorizontalAlignment = HorizontalAlignment.Center;
            LiveCompactTitleText.Foreground = new SolidColorBrush(Color.FromArgb(0xF2, 0xFF, 0xFF, 0xFF));
            LiveCompactMetaText.Foreground = new SolidColorBrush(Color.FromArgb(0xB8, 0xFF, 0xFF, 0xFF));
            UpdateDownloadCompactInPlace(_downloadState);
        }
    }

    private void UpdateTimerCompactInPlace(TimerActivitySnapshot s)
    {
        LiveCompactTitleText.Text = string.IsNullOrWhiteSpace(s.Label) ? Loc.T("timer.title") : s.Label;
        LiveCompactMetaText.Text = s.IsFinished
            ? Loc.T("timer.finished")
            : FormatDuration(s.RemainingSeconds);

        if (_liveCompactPulseDot != null)
        {
            if (s.IsPaused && _liveCompactCleanup.Count > 0)
            {
                foreach (var stop in _liveCompactCleanup) try { stop(); } catch { }
                _liveCompactCleanup.Clear();
                _liveCompactPulseDot.Opacity = 0.5;
            }
            else if (!s.IsPaused && !s.IsFinished && _liveCompactCleanup.Count == 0)
            {
                var pulse = new DoubleAnimation(1.0, 0.35, TimeSpan.FromMilliseconds(750))
                {
                    AutoReverse = true,
                    RepeatBehavior = RepeatBehavior.Forever,
                    EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
                };
                _liveCompactPulseDot.BeginAnimation(OpacityProperty, pulse);
                var dotRef = _liveCompactPulseDot;
                _liveCompactCleanup.Add(() => dotRef.BeginAnimation(OpacityProperty, null));
            }
        }
    }

    private void UpdateDownloadCompactInPlace(DownloadActivitySnapshot s)
    {
        LiveCompactTitleText.Text = MediaSessionService.SanitizeSingleLine(s.FileName);
        LiveCompactMetaText.Text = s.BytesPerSecond >= 2048
            ? FormatSpeed(s.BytesPerSecond)
            : FormatBytes(s.BytesDownloaded);
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Expanded Live Activity Cards (Timer Controls / Alarm / Download Card)
    // ─────────────────────────────────────────────────────────────────────────

    private void BuildLiveExpandedCard(LiveActivityMode mode)
    {
        StopLiveExpandedAnimations();
        _activeExpandedMode = mode;

        if (mode == LiveActivityMode.Timer && _timerState.IsFinished)
        {
            _timerBuiltAsFinishedAlert = true;
            _currentExpandedWidth = TimerAlertWidth;
            _currentExpandedHeight = TimerAlertHeight;
            BuildFinishedTimerAlertCard();
        }
        else if (mode == LiveActivityMode.Timer)
        {
            _timerBuiltAsFinishedAlert = false;
            _currentExpandedWidth = TimerExpandedWidth;
            _currentExpandedHeight = TimerExpandedHeight;
            BuildTimerControlCard();
        }
        else
        {
            _timerBuiltAsFinishedAlert = false;
            _currentExpandedWidth = DownloadExpandedWidth;
            _currentExpandedHeight = DownloadExpandedHeight;
            BuildDownloadExpandedCard();
        }

        double rad = _currentExpandedHeight <= 70 ? 26 : 28;
        var radius = _isInverted ? new CornerRadius(rad, rad, 0, 0) : new CornerRadius(0, 0, rad, rad);
        var ease = new QuarticEase { EasingMode = EasingMode.EaseOut };
        AnimateCardGeometry(_currentExpandedWidth, _currentExpandedHeight, radius, TimeSpan.FromMilliseconds(240), ease);

        FadeOutElement(ExpandedContent, 65);
        LiveExpandedContent.Visibility = Visibility.Visible;
        LiveExpandedContent.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(175))
        {
            BeginTime = TimeSpan.FromMilliseconds(55),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        });
        LiveExpandedScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.94, 1.0, TimeSpan.FromMilliseconds(210))
        {
            BeginTime = TimeSpan.FromMilliseconds(40),
            EasingFunction = ease,
        });
        LiveExpandedScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.94, 1.0, TimeSpan.FromMilliseconds(210))
        {
            BeginTime = TimeSpan.FromMilliseconds(40),
            EasingFunction = ease,
        });
    }

    private void BuildTimerControlCard()
    {
        var root = new Grid { VerticalAlignment = VerticalAlignment.Center };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // Row 0: Circular Progress Ring + Countdown + Media Switch Pill
        var topDock = new DockPanel { LastChildFill = true };

        var ringHost = new Grid { Width = 46, Height = 46, VerticalAlignment = VerticalAlignment.Center };
        ringHost.Children.Add(new Ellipse
        {
            Width = 44,
            Height = 44,
            Stroke = new SolidColorBrush(Color.FromArgb(0x28, 0xFF, 0x9F, 0x0A)),
            StrokeThickness = 3.5,
        });
        var arcPath = new System.Windows.Shapes.Path
        {
            Stroke = new SolidColorBrush(LiveAmber),
            StrokeThickness = 3.5,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            Effect = new DropShadowEffect { Color = LiveAmber, BlurRadius = 8, ShadowDepth = 0, Opacity = 0.45 },
        };
        ringHost.Children.Add(arcPath);
        _timerRingProgressArc = arcPath;

        ringHost.Children.Add(new TextBlock
        {
            Text = "\uE916",
            FontFamily = IconFont,
            FontSize = 15,
            Foreground = new SolidColorBrush(LiveAmber),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        });
        DockPanel.SetDock(ringHost, Dock.Left);
        topDock.Children.Add(ringHost);

        if (_hasMedia)
        {
            var mediaSwitch = BuildIslandPillButton(
                "♪",
                Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF),
                Color.FromArgb(0x3C, 0xFF, 0xFF, 0xFF),
                Colors.White,
                () => Expand(LiveActivityMode.Media),
                width: 30,
                height: 28,
                fontSize: 13);
            DockPanel.SetDock(mediaSwitch, Dock.Right);
            topDock.Children.Add(mediaSwitch);
        }

        var textStack = new StackPanel { Margin = new Thickness(14, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        var bigTime = new TextBlock
        {
            FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI"),
            FontSize = 26,
            FontWeight = FontWeights.SemiBold,
            Foreground = Brushes.White,
            LineHeight = 28,
        };
        var subText = new TextBlock
        {
            Margin = new Thickness(0, 2, 0, 0),
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"),
            FontSize = 11.5,
            Foreground = new SolidColorBrush(Color.FromArgb(0xA8, 0xFF, 0xFF, 0xFF)),
        };
        textStack.Children.Add(bigTime);
        textStack.Children.Add(subText);
        topDock.Children.Add(textStack);

        _timerBigCountdownText = bigTime;
        _timerSubLabelText = subText;
        root.Children.Add(topDock);

        // Row 1: 3 Sleek Control Pills (Pause/Resume • +1m • Cancel)
        var btnGrid = new UniformGrid { Columns = 3, Margin = new Thickness(0, 14, 0, 0) };
        var pauseBtn = BuildIslandPillButton(
            _timerState.IsPaused ? Loc.T("timer.resume") : Loc.T("timer.pause"),
            Color.FromArgb(0x30, 0xFF, 0x9F, 0x0A),
            Color.FromArgb(0x4E, 0xFF, 0x9F, 0x0A),
            Color.FromRgb(0xFF, 0xCC, 0x66),
            () => TimerTogglePauseRequested?.Invoke(),
            height: 31,
            margin: new Thickness(0, 0, 4, 0),
            labelOut: out _timerPauseBtnText);
        btnGrid.Children.Add(pauseBtn);

        btnGrid.Children.Add(BuildIslandPillButton(
            Loc.T("timer.addOneMin"),
            Color.FromArgb(0x20, 0xFF, 0xFF, 0xFF),
            Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF),
            Colors.White,
            () => TimerAddMinutesRequested?.Invoke(1),
            height: 31,
            margin: new Thickness(2, 0, 2, 0)));

        btnGrid.Children.Add(BuildIslandPillButton(
            Loc.T("timer.cancel"),
            Color.FromArgb(0x26, 0xFF, 0x45, 0x3A),
            Color.FromArgb(0x42, 0xFF, 0x45, 0x3A),
            Color.FromRgb(0xFF, 0x96, 0x8F),
            () => TimerCancelRequested?.Invoke(),
            height: 31,
            margin: new Thickness(4, 0, 0, 0)));

        Grid.SetRow(btnGrid, 1);
        root.Children.Add(btnGrid);
        LiveExpandedContent.Children.Add(root);

        UpdateTimerExpandedInPlace(_timerState);
    }

    private void UpdateTimerExpandedInPlace(TimerActivitySnapshot s)
    {
        if (_timerBigCountdownText != null)
        {
            _timerBigCountdownText.Text = FormatDuration(s.RemainingSeconds);
            _timerBigCountdownText.Opacity = s.IsPaused ? 0.65 : 1.0;
        }
        if (_timerSubLabelText != null)
        {
            string baseName = string.IsNullOrWhiteSpace(s.Label) ? Loc.T("timer.title") : s.Label;
            _timerSubLabelText.Text = s.IsPaused ? $"{baseName}  •  {Loc.T("timer.paused")}" : baseName;
        }
        if (_timerPauseBtnText != null)
        {
            _timerPauseBtnText.Text = s.IsPaused ? Loc.T("timer.resume") : Loc.T("timer.pause");
        }
        if (_timerRingProgressArc != null)
        {
            double frac = s.TotalSeconds > 0 ? Math.Clamp(s.RemainingSeconds / s.TotalSeconds, 0, 1) : 0;
            _timerRingProgressArc.Data = BuildArcGeometry(cx: 23, cy: 23, radius: 20, fraction: frac);
        }
    }

    private void BuildFinishedTimerAlertCard()
    {
        var dock = new DockPanel { LastChildFill = true, VerticalAlignment = VerticalAlignment.Center };

        var bellHost = new Grid { Width = 34, Height = 34, VerticalAlignment = VerticalAlignment.Center };
        var glowRing = new Ellipse
        {
            Width = 34,
            Height = 34,
            Fill = new SolidColorBrush(Color.FromArgb(0x36, 0xFF, 0x9F, 0x0A)),
        };
        var ringScale = new ScaleTransform(1, 1);
        glowRing.RenderTransformOrigin = new Point(0.5, 0.5);
        glowRing.RenderTransform = ringScale;
        bellHost.Children.Add(glowRing);

        var ringPulse = new DoubleAnimation(0.92, 1.24, TimeSpan.FromMilliseconds(550))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
        };
        ringScale.BeginAnimation(ScaleTransform.ScaleXProperty, ringPulse);
        ringScale.BeginAnimation(ScaleTransform.ScaleYProperty, ringPulse);

        var bellRot = new RotateTransform(0);
        var bell = new TextBlock
        {
            Text = "\uEA8F",
            FontFamily = IconFont,
            FontSize = 18,
            Foreground = new SolidColorBrush(LiveAmber),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            RenderTransformOrigin = new Point(0.5, 0.2),
            RenderTransform = bellRot,
        };
        bellHost.Children.Add(bell);

        var shakeKf = new DoubleAnimationUsingKeyFrames
        {
            Duration = TimeSpan.FromMilliseconds(850),
            RepeatBehavior = RepeatBehavior.Forever,
        };
        shakeKf.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        shakeKf.KeyFrames.Add(new LinearDoubleKeyFrame(-16, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(90))));
        shakeKf.KeyFrames.Add(new LinearDoubleKeyFrame(16, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(180))));
        shakeKf.KeyFrames.Add(new LinearDoubleKeyFrame(-12, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(270))));
        shakeKf.KeyFrames.Add(new LinearDoubleKeyFrame(12, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(360))));
        shakeKf.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(460))));
        bellRot.BeginAnimation(RotateTransform.AngleProperty, shakeKf);

        _liveExpandedCleanup.Add(() =>
        {
            ringScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            ringScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            bellRot.BeginAnimation(RotateTransform.AngleProperty, null);
        });

        DockPanel.SetDock(bellHost, Dock.Left);
        dock.Children.Add(bellHost);

        var dismissBtn = BuildIslandPillButton(
            Loc.T("timer.dismiss"),
            Color.FromArgb(0x36, 0xFF, 0x9F, 0x0A),
            Color.FromArgb(0x55, 0xFF, 0x9F, 0x0A),
            Colors.White,
            () => TimerDismissAlertRequested?.Invoke(),
            height: 28,
            padding: new Thickness(12, 0, 12, 0));
        DockPanel.SetDock(dismissBtn, Dock.Right);
        dock.Children.Add(dismissBtn);

        var textStack = new StackPanel { Margin = new Thickness(12, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        textStack.Children.Add(new TextBlock
        {
            Text = Loc.T("timer.finished"),
            FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI"),
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Foreground = Brushes.White,
        });
        textStack.Children.Add(new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(_timerState.Label) ? Loc.T("timer.title") : _timerState.Label,
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"),
            FontSize = 11.5,
            Foreground = new SolidColorBrush(Color.FromArgb(0xA8, 0xFF, 0xFF, 0xFF)),
        });
        dock.Children.Add(textStack);

        LiveExpandedContent.Children.Add(dock);
    }

    private void BuildDownloadExpandedCard()
    {
        var root = new Grid { VerticalAlignment = VerticalAlignment.Center };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var topDock = new DockPanel { LastChildFill = true };

        var iconHost = new Grid { Width = 40, Height = 40, VerticalAlignment = VerticalAlignment.Center };
        iconHost.Children.Add(new Ellipse
        {
            Width = 40,
            Height = 40,
            Fill = new SolidColorBrush(Color.FromArgb(0x1E, 0xFF, 0xFF, 0xFF)),
        });
        var shift = new TranslateTransform(0, -3);
        var arrow = new TextBlock
        {
            Text = "\uE896",
            FontFamily = IconFont,
            FontSize = 18,
            Foreground = new SolidColorBrush(Color.FromArgb(0xF5, 0xFF, 0xFF, 0xFF)),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            RenderTransform = shift,
        };
        iconHost.Children.Add(arrow);

        var arrowAnim = new DoubleAnimation(-3.2, 3.2, TimeSpan.FromMilliseconds(950))
        {
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
        };
        shift.BeginAnimation(TranslateTransform.YProperty, arrowAnim);
        DockPanel.SetDock(iconHost, Dock.Left);
        topDock.Children.Add(iconHost);

        var rightRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (_hasMedia)
        {
            rightRow.Children.Add(BuildIslandPillButton(
                "♪",
                Color.FromArgb(0x20, 0xFF, 0xFF, 0xFF),
                Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF),
                Colors.White,
                () => Expand(LiveActivityMode.Media),
                width: 28,
                height: 28,
                fontSize: 12.5,
                margin: new Thickness(0, 0, 6, 0)));
        }
        rightRow.Children.Add(BuildIslandPillButton(
            Loc.T("download.openFolder"),
            Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF),
            Color.FromArgb(0x3A, 0xFF, 0xFF, 0xFF),
            Color.FromArgb(0xF5, 0xFF, 0xFF, 0xFF),
            () => OpenDownloadsFolderRequested?.Invoke(),
            height: 28,
            padding: new Thickness(11, 0, 11, 0)));
        DockPanel.SetDock(rightRow, Dock.Right);
        topDock.Children.Add(rightRow);

        var textStack = new StackPanel { Margin = new Thickness(12, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        var fileTb = new TextBlock
        {
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"),
            FontSize = 13.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = Brushes.White,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        var metaTb = new TextBlock
        {
            Margin = new Thickness(0, 2, 0, 0),
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"),
            FontSize = 11.5,
            Foreground = new SolidColorBrush(Color.FromArgb(0xB4, 0xFF, 0xFF, 0xFF)),
        };
        textStack.Children.Add(fileTb);
        textStack.Children.Add(metaTb);
        topDock.Children.Add(textStack);

        _dlExpandedFileText = fileTb;
        _dlExpandedMetaText = metaTb;
        root.Children.Add(topDock);

        // Row 1: Flowing monochrome silver-white indeterminate progress runner
        var track = new Border
        {
            Height = 7,
            CornerRadius = new CornerRadius(3.5),
            Margin = new Thickness(0, 16, 0, 0),
            Background = new SolidColorBrush(Color.FromArgb(0x20, 0xFF, 0xFF, 0xFF)),
            ClipToBounds = true,
        };
        var runnerShift = new TranslateTransform(-110, 0);
        var runner = new Border
        {
            Width = 110,
            Height = 7,
            CornerRadius = new CornerRadius(3.5),
            HorizontalAlignment = HorizontalAlignment.Left,
            RenderTransform = runnerShift,
            Background = new LinearGradientBrush(
                Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF),
                Color.FromArgb(0xE6, 0xFF, 0xFF, 0xFF),
                0),
        };
        track.Child = runner;

        var glideAnim = new DoubleAnimation(-110, DownloadExpandedWidth - 36, TimeSpan.FromMilliseconds(1250))
        {
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
        };
        runnerShift.BeginAnimation(TranslateTransform.XProperty, glideAnim);

        _liveExpandedCleanup.Add(() =>
        {
            shift.BeginAnimation(TranslateTransform.YProperty, null);
            runnerShift.BeginAnimation(TranslateTransform.XProperty, null);
        });

        Grid.SetRow(track, 1);
        root.Children.Add(track);
        LiveExpandedContent.Children.Add(root);

        UpdateDownloadExpandedInPlace(_downloadState);
    }

    private void UpdateDownloadExpandedInPlace(DownloadActivitySnapshot s)
    {
        if (_dlExpandedFileText != null) _dlExpandedFileText.Text = MediaSessionService.SanitizeSingleLine(s.FileName);
        if (_dlExpandedMetaText != null)
        {
            string sizeStr = FormatBytes(s.BytesDownloaded);
            string speedStr = s.BytesPerSecond >= 2048 ? FormatSpeed(s.BytesPerSecond) : string.Empty;
            _dlExpandedMetaText.Text = string.IsNullOrEmpty(speedStr)
                ? $"{Loc.T("download.downloading")}  •  {sizeStr}"
                : $"{sizeStr}  •  {speedStr}";
        }
    }

    private static Button BuildIslandPillButton(
        string text,
        Color idleColor,
        Color hoverColor,
        Color fgColor,
        Action onClick,
        double? width = null,
        double height = 30,
        Thickness? margin = null,
        Thickness? padding = null,
        double fontSize = 11.5)
    {
        return BuildIslandPillButton(text, idleColor, hoverColor, fgColor, onClick, out _, width, height, margin, padding, fontSize);
    }

    private static Button BuildIslandPillButton(
        string text,
        Color idleColor,
        Color hoverColor,
        Color fgColor,
        Action onClick,
        out TextBlock labelOut,
        double? width = null,
        double height = 30,
        Thickness? margin = null,
        Thickness? padding = null,
        double fontSize = 11.5)
    {
        var idleBg = new SolidColorBrush(idleColor);
        var hoverBg = new SolidColorBrush(hoverColor);

        var tb = new TextBlock
        {
            Text = text,
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"),
            FontSize = fontSize,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(fgColor),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        labelOut = tb;

        var box = new Border
        {
            Height = height,
            CornerRadius = new CornerRadius(height / 2.0),
            Background = idleBg,
            Padding = padding ?? new Thickness(8, 0, 8, 0),
            Child = tb,
        };
        if (width.HasValue) box.Width = width.Value;

        var factory = new FrameworkElementFactory(typeof(ContentPresenter));
        var template = new ControlTemplate(typeof(Button)) { VisualTree = factory };
        var style = new Style(typeof(Button));
        style.Setters.Add(new Setter(Control.TemplateProperty, template));

        var btn = new Button
        {
            Content = box,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            Margin = margin ?? new Thickness(0),
            Cursor = Cursors.Hand,
            Style = style,
        };
        btn.MouseEnter += (_, _) => box.Background = hoverBg;
        btn.MouseLeave += (_, _) => box.Background = idleBg;
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private static Geometry BuildArcGeometry(double cx, double cy, double radius, double fraction)
    {
        double f = Math.Clamp(fraction, 0, 1);
        if (f <= 0.004) return Geometry.Empty;
        if (f >= 0.998) f = 0.998;

        double startAngle = -Math.PI / 2.0;
        double sweepAngle = f * 2.0 * Math.PI;
        double endAngle = startAngle + sweepAngle;

        var p0 = new Point(cx + radius * Math.Cos(startAngle), cy + radius * Math.Sin(startAngle));
        var p1 = new Point(cx + radius * Math.Cos(endAngle), cy + radius * Math.Sin(endAngle));
        bool isLarge = sweepAngle > Math.PI;

        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(p0, isFilled: false, isClosed: false);
            ctx.ArcTo(p1, new System.Windows.Size(radius, radius), 0, isLarge, SweepDirection.Clockwise, isStroked: true, isSmoothJoin: true);
        }
        geo.Freeze();
        return geo;
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        double kb = bytes / 1024.0;
        if (kb < 1024) return $"{kb.ToString("0", CultureInfo.CurrentCulture)} KB";
        double mb = kb / 1024.0;
        if (mb < 1024) return $"{mb.ToString("0.0", CultureInfo.CurrentCulture)} MB";
        double gb = mb / 1024.0;
        return $"{gb.ToString("0.00", CultureInfo.CurrentCulture)} GB";
    }

    private static string FormatSpeed(double bps)
    {
        double kb = bps / 1024.0;
        if (kb < 1024) return $"{kb.ToString("0", CultureInfo.CurrentCulture)} KB/s";
        double mb = kb / 1024.0;
        return $"{mb.ToString("0.0", CultureInfo.CurrentCulture)} MB/s";
    }
}
