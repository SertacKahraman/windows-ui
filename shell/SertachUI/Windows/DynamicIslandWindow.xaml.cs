using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SertachUI.Models;
using SertachUI.Native;
using SertachUI.Services;

namespace SertachUI.Windows;

/// <summary>
/// Smooth WPF CornerRadius animation so bottom-left & bottom-right corners morph seamlessly
/// in lockstep with Width & Height during Dynamic Island expansion and collapse.
/// </summary>
internal sealed class CornerRadiusAnimation : AnimationTimeline
{
    public CornerRadius From { get; set; }
    public CornerRadius To { get; set; }
    public IEasingFunction? EasingFunction { get; set; }

    public override Type TargetPropertyType => typeof(CornerRadius);

    protected override Freezable CreateInstanceCore() => new CornerRadiusAnimation
    {
        From = From,
        To = To,
        EasingFunction = EasingFunction,
        Duration = Duration,
    };

    public override object GetCurrentValue(object defaultOriginValue, object defaultDestinationValue, AnimationClock animationClock)
    {
        double progress = animationClock.CurrentProgress ?? 0.0;
        if (EasingFunction != null) progress = EasingFunction.Ease(progress);

        return new CornerRadius(
            Lerp(From.TopLeft, To.TopLeft, progress),
            Lerp(From.TopRight, To.TopRight, progress),
            Lerp(From.BottomRight, To.BottomRight, progress),
            Lerp(From.BottomLeft, To.BottomLeft, progress));
    }

    private static double Lerp(double a, double b, double t) => a + (b - a) * t;
}

public partial class DynamicIslandWindow : Window
{
    private const double IdleWidth = 108;
    private const double IdleHeight = 20;

    private const double CompactWidth = 236;
    private const double CompactHeight = 26;

    private const double ExpandedWidth = 342;
    private const double ExpandedHeight = 178;

    private readonly DispatcherTimer _hoverCheckTimer;

    private DateTime? _cursorLeftSinceUtc;
    private DateTime _lastTimelineSyncUtc = DateTime.UtcNow;
    private DateTime _lastSmoothTickUtc = DateTime.MinValue;
    private DateTime _suppressExternalTimelineUntilUtc = DateTime.MinValue;
    private double _syncedPositionSeconds;
    private double _durationSeconds;
    private double _scrubTargetSeconds;
    private bool _canSeek;
    private bool _isScrubbing;
    private bool _isProgressHovered;
    private bool _hasMedia;
    private bool _isPlaying;
    private bool _eqAnimating;
    private bool _eqAnimatingExpanded;
    private bool _isExpanded;
    private bool _isFullscreenHidden;
    private bool _isInverted;
    private byte[]? _lastArtBytes;
    private byte[]? _lastSiteIconBytes;

    private CornerRadius GetIdleRadius() => _isInverted ? new CornerRadius(12, 12, 0, 0) : new CornerRadius(0, 0, 12, 12);
    private CornerRadius GetCompactRadius() => _isInverted ? new CornerRadius(14, 14, 0, 0) : new CornerRadius(0, 0, 14, 14);
    private CornerRadius GetExpandedRadius() => _isInverted ? new CornerRadius(32, 32, 0, 0) : new CornerRadius(0, 0, 32, 32);

    public event Action? PlayPauseRequested;
    public event Action? NextRequested;
    public event Action? PreviousRequested;
    public event Action<double>? SeekRequested;
    public event Action? FocusSourceAppRequested;
    public event Action<bool>? ExpandedStateChanged;

    public bool IsExpanded => _isExpanded;

    public DynamicIslandWindow()
    {
        InitializeComponent();

        SourceInitialized += (_, _) =>
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            long ex = Win32Native.GetWindowLongPtr(hwnd, Win32Native.GWL_EXSTYLE).ToInt64();
            long baseEx = ex | Win32Native.WS_EX_TOOLWINDOW | Win32Native.WS_EX_NOACTIVATE;
            if (!HasAnyExpandableActivity && !_hudActive) baseEx |= Win32Native.WS_EX_TRANSPARENT;
            Win32Native.SetWindowLongPtr(hwnd, Win32Native.GWL_EXSTYLE, new IntPtr(baseEx));
        };

        InitializeHud();

        _hoverCheckTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(35),
        };
        _hoverCheckTimer.Tick += OnHoverCheckTick;

        ProgressTrack.SizeChanged += (_, _) =>
        {
            if (!_isScrubbing && _durationSeconds > 1)
            {
                double livePos = _isPlaying
                    ? Math.Clamp(_syncedPositionSeconds + (DateTime.UtcNow - _lastTimelineSyncUtc).TotalSeconds, 0, _durationSeconds)
                    : _syncedPositionSeconds;
                RenderTimelineVisual(livePos, _durationSeconds);
            }
        };
    }

    public void SetInverted(bool inverted)
    {
        if (_isInverted == inverted) return;
        _isInverted = inverted;

        var align = _isInverted ? VerticalAlignment.Bottom : VerticalAlignment.Top;
        IslandCard.VerticalAlignment = align;
        IslandShadow.VerticalAlignment = align;
        IslandCard.BorderThickness = _isInverted ? new Thickness(1, 1, 1, 0) : new Thickness(1, 0, 1, 1);
        ExpandedContent.RenderTransformOrigin = new System.Windows.Point(0.5, 0.5);
        IslandShadowEffect.Direction = _isInverted ? 90 : 270;

        CollapseImmediate();
        PositionCenteredAtTop();
        UpdateBackdropClip(
            (IslandCard.ActualWidth > 0 ? IslandCard.ActualWidth : IslandCard.Width) - 2,
            (IslandCard.ActualHeight > 0 ? IslandCard.ActualHeight : IslandCard.Height) - 1);
        if (IsVisible && !_isFullscreenHidden) EnsureTopmostWithoutActivating();
    }

    public void ShowAnchored()
    {
        if (_isFullscreenHidden) return;
        PositionCenteredAtTop();
        if (!IsVisible) Show();
        EnsureTopmostWithoutActivating();
    }

    public void SetFullscreenHidden(bool hidden)
    {
        if (_isFullscreenHidden == hidden) return;
        _isFullscreenHidden = hidden;

        if (hidden)
        {
            CollapseImmediate();
            if (IsVisible) Hide();
        }
        else
        {
            ShowAnchored();
            SyncRestingActivityVisual(animated: false);
        }
    }

    public void UpdateMedia(MediaSessionDto media, byte[]? artBytes, byte[]? siteIconBytes)
    {
        bool hadMedia = _hasMedia;
        _hasMedia = media.HasMedia;
        _isPlaying = media.IsPlaying;

        if (!_hasMedia)
        {
            if (_isExpanded && _activeExpandedMode == LiveActivityMode.Media)
            {
                Collapse();
            }
            else if (!_hudActive && !_isExpanded && hadMedia)
            {
                SyncRestingActivityVisual(animated: true);
            }
            StopEqAnimations();
            return;
        }

        if (!_hudActive && !_isExpanded)
        {
            SetClickThrough(false);
        }

        string cleanTitle = MediaSessionService.SanitizeSingleLine(media.Title);
        string rawArtist = string.IsNullOrWhiteSpace(media.Artist) ? media.SourceApp : media.Artist;
        string cleanArtist = MediaSessionService.SanitizeSingleLine(rawArtist);
        CompactTitleText.Text = cleanTitle;
        TitleText.Text = cleanTitle;
        ArtistText.Text = cleanArtist;
        PauseGlyph.Visibility = media.IsPlaying ? Visibility.Visible : Visibility.Collapsed;
        PlayGlyph.Visibility = media.IsPlaying ? Visibility.Collapsed : Visibility.Visible;

        if (!ReferenceEquals(artBytes, _lastArtBytes)
            || !ReferenceEquals(siteIconBytes, _lastSiteIconBytes))
        {
            _lastArtBytes = artBytes;
            _lastSiteIconBytes = siteIconBytes;
            ApplyArtwork(artBytes, siteIconBytes);
        }

        _durationSeconds = media.DurationSeconds;
        _canSeek = media.CanSeek && media.DurationSeconds > 1;
        ProgressHitZone.Cursor = _canSeek ? System.Windows.Input.Cursors.Hand : System.Windows.Input.Cursors.Arrow;

        if (media.DurationSeconds > 1)
        {
            TimelineRow.Visibility = Visibility.Visible;
            if (!_isScrubbing && DateTime.UtcNow >= _suppressExternalTimelineUntilUtc)
            {
                _syncedPositionSeconds = Math.Clamp(media.PositionSeconds, 0, media.DurationSeconds);
                _lastTimelineSyncUtc = DateTime.UtcNow;
                RenderTimelineVisual(_syncedPositionSeconds, media.DurationSeconds);
            }
        }
        else
        {
            CancelScrubIfActive();
            TimelineRow.Visibility = Visibility.Collapsed;
        }

        if (!hadMedia && !_isExpanded && !_hudActive)
        {
            SyncRestingActivityVisual(animated: true);
        }

        if (_isPlaying && !_isFullscreenHidden && !_hudActive && _activeCompactMode == LiveActivityMode.Media)
        {
            StartEqAnimations();
        }
        else if (!_isPlaying)
        {
            StopEqAnimations();
        }
    }

    public void Expand() => Expand(null);

    internal void Expand(LiveActivityMode? overrideMode)
    {
        if (_isFullscreenHidden) return;
        LiveActivityMode targetMode = overrideMode ?? ResolveHighestPriorityActivity();
        if (targetMode == LiveActivityMode.None) return;
        if (targetMode == LiveActivityMode.Media && !_hasMedia) return;
        if (targetMode == LiveActivityMode.Timer && !_timerState.IsActive) return;
        if (targetMode == LiveActivityMode.Download && !_downloadState.IsActive) return;

        if (_hudActive) ResetHudStateImmediate();
        _cursorLeftSinceUtc = null;
        if (_isExpanded && _activeExpandedMode == targetMode) return;

        bool wasExpanded = _isExpanded;
        PositionCenteredAtTop();
        EnsureTopmostWithoutActivating();
        SetClickThrough(false);

        _isExpanded = true;
        _activeExpandedMode = targetMode;
        _activeCompactMode = LiveActivityMode.None;
        StopLiveCompactAnimations();
        if (!wasExpanded)
        {
            ExpandedStateChanged?.Invoke(true);
        }

        // Reveal drop shadow only while expanded so collapsed pill creates ZERO unclickable shadow zone below TopBar
        IslandShadow.Visibility = Visibility.Visible;
        IslandShadow.BeginAnimation(OpacityProperty, new DoubleAnimation(IslandShadow.Opacity, 1, TimeSpan.FromMilliseconds(160))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        });

        FadeOutElement(IdleContent, 65);
        FadeOutElement(CompactContent, 75);
        FadeOutElement(LiveCompactContent, 75);

        if (targetMode == LiveActivityMode.Media)
        {
            StopLiveExpandedAnimations();
            FadeOutElement(LiveExpandedContent, 65);
            _currentExpandedWidth = ExpandedWidth;
            _currentExpandedHeight = ExpandedHeight;

            var morphEase = new QuarticEase { EasingMode = EasingMode.EaseOut };
            var morphDur = TimeSpan.FromMilliseconds(235);
            AnimateCardGeometry(ExpandedWidth, ExpandedHeight, GetExpandedRadius(), morphDur, morphEase);

            ExpandedContent.Visibility = Visibility.Visible;
            ExpandedContent.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(175))
            {
                BeginTime = TimeSpan.FromMilliseconds(55),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            });
            ExpandedContentScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.95, 1.0, TimeSpan.FromMilliseconds(200))
            {
                BeginTime = TimeSpan.FromMilliseconds(40),
                EasingFunction = morphEase,
            });
            ExpandedContentScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.95, 1.0, TimeSpan.FromMilliseconds(200))
            {
                BeginTime = TimeSpan.FromMilliseconds(40),
                EasingFunction = morphEase,
            });

            if (_isPlaying) StartEqAnimations();
        }
        else
        {
            StopEqAnimations();
            BuildLiveExpandedCard(targetMode);
        }

        _hoverCheckTimer.Start();
    }

    public void Collapse()
    {
        if (!_isExpanded) return;
        CancelScrubIfActive();
        _isExpanded = false;
        _activeExpandedMode = LiveActivityMode.None;
        _timerBuiltAsFinishedAlert = false;
        _hoverCheckTimer.Stop();
        ExpandedStateChanged?.Invoke(false);

        FadeOutElement(ExpandedContent, 70);
        FadeOutElement(LiveExpandedContent, 70);
        FadeOutElement(IslandShadow, 85);
        StopLiveExpandedAnimations();

        SyncRestingActivityVisual(animated: true);
    }

    public void CollapseImmediate()
    {
        ResetHudStateImmediate();
        CancelScrubIfActive();
        _hoverCheckTimer.Stop();
        bool wasExpanded = _isExpanded;
        _isExpanded = false;
        _activeExpandedMode = LiveActivityMode.None;
        _timerBuiltAsFinishedAlert = false;
        ExpandedContent.Visibility = Visibility.Collapsed;
        ExpandedContent.Opacity = 0;
        LiveExpandedContent.Visibility = Visibility.Collapsed;
        LiveExpandedContent.Opacity = 0;
        StopLiveExpandedAnimations();
        IslandShadow.BeginAnimation(OpacityProperty, null);
        IslandShadow.Opacity = 0;
        IslandShadow.Visibility = Visibility.Collapsed;

        SyncRestingActivityVisual(animated: false);

        if (wasExpanded) ExpandedStateChanged?.Invoke(false);
    }

    private void MorphToCompact()
    {
        var ease = new QuarticEase { EasingMode = EasingMode.EaseOut };
        AnimateCardGeometry(CompactWidth, CompactHeight, GetCompactRadius(), TimeSpan.FromMilliseconds(280), ease);
        FadeOutElement(IdleContent, 90);
        CompactContent.Visibility = Visibility.Visible;
        CompactContent.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200))
        {
            BeginTime = TimeSpan.FromMilliseconds(70),
        });
    }

    private void MorphToIdle()
    {
        var ease = new QuarticEase { EasingMode = EasingMode.EaseOut };
        AnimateCardGeometry(IdleWidth, IdleHeight, GetIdleRadius(), TimeSpan.FromMilliseconds(260), ease);
        FadeOutElement(CompactContent, 90);
        FadeOutElement(ExpandedContent, 90);
        IdleContent.Visibility = Visibility.Visible;
        IdleContent.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180))
        {
            BeginTime = TimeSpan.FromMilliseconds(80),
        });
    }

    private void AnimateCardGeometry(
        double targetW,
        double targetH,
        CornerRadius targetRadius,
        TimeSpan duration,
        IEasingFunction ease)
    {
        double currentW = double.IsNaN(IslandCard.ActualWidth) || IslandCard.ActualWidth <= 0 ? IslandCard.Width : IslandCard.ActualWidth;
        double currentH = double.IsNaN(IslandCard.ActualHeight) || IslandCard.ActualHeight <= 0 ? IslandCard.Height : IslandCard.ActualHeight;
        CornerRadius currentRadius = IslandCard.CornerRadius;

        IslandCard.BeginAnimation(WidthProperty, new DoubleAnimation(currentW, targetW, duration) { EasingFunction = ease });
        IslandCard.BeginAnimation(HeightProperty, new DoubleAnimation(currentH, targetH, duration) { EasingFunction = ease });
        IslandCard.BeginAnimation(Border.CornerRadiusProperty, new CornerRadiusAnimation
        {
            From = currentRadius,
            To = targetRadius,
            Duration = duration,
            EasingFunction = ease,
        });
    }

    private void ApplyCardGeometryImmediate(double w, double h, CornerRadius radius)
    {
        IslandCard.BeginAnimation(WidthProperty, null);
        IslandCard.BeginAnimation(HeightProperty, null);
        IslandCard.BeginAnimation(Border.CornerRadiusProperty, null);
        IslandCard.Width = w;
        IslandCard.Height = h;
        IslandCard.CornerRadius = radius;
    }

    private static void FadeOutElement(UIElement element, int durationMs)
    {
        if (element.Visibility != Visibility.Visible) return;
        var anim = new DoubleAnimation(element.Opacity, 0, TimeSpan.FromMilliseconds(durationMs));
        anim.Completed += (_, _) =>
        {
            if (element.Opacity <= 0.02) element.Visibility = Visibility.Collapsed;
        };
        element.BeginAnimation(OpacityProperty, anim);
    }

    private void ApplyArtwork(byte[]? artBytes, byte[]? siteIconBytes)
    {
        if (artBytes is { Length: > 0 })
        {
            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.StreamSource = new MemoryStream(artBytes);
                bmp.EndInit();
                bmp.Freeze();

                var brush = new ImageBrush(bmp) { Stretch = Stretch.UniformToFill };
                brush.Freeze();

                ExpandedArtFill.Background = brush;
                CompactArtFill.Background = brush;
                ArtFallbackGlyph.Visibility = Visibility.Collapsed;
                CompactArtFallback.Visibility = Visibility.Collapsed;
                ExpandedSiteIconBadge.Visibility = Visibility.Collapsed;
                CompactSiteIcon.Visibility = Visibility.Collapsed;
                return;
            }
            catch
            {
                // Fall back to music glyph
            }
        }

        ExpandedArtFill.Background = System.Windows.Media.Brushes.Transparent;
        CompactArtFill.Background = System.Windows.Media.Brushes.Transparent;
        if (siteIconBytes is { Length: > 0 })
        {
            try
            {
                var icon = new BitmapImage();
                icon.BeginInit();
                icon.CacheOption = BitmapCacheOption.OnLoad;
                icon.StreamSource = new MemoryStream(siteIconBytes);
                icon.EndInit();
                icon.Freeze();
                ExpandedSiteIcon.Source = icon;
                CompactSiteIcon.Source = icon;
                ExpandedSiteIconBadge.Visibility = Visibility.Visible;
                CompactSiteIcon.Visibility = Visibility.Visible;
                ArtFallbackGlyph.Visibility = Visibility.Collapsed;
                CompactArtFallback.Visibility = Visibility.Collapsed;
                return;
            }
            catch
            {
                ExpandedSiteIcon.Source = null;
                CompactSiteIcon.Source = null;
            }
        }

        ExpandedSiteIconBadge.Visibility = Visibility.Collapsed;
        CompactSiteIcon.Visibility = Visibility.Collapsed;
        ArtFallbackGlyph.Visibility = Visibility.Visible;
        CompactArtFallback.Visibility = Visibility.Visible;
    }

    private void OnIslandCardSizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateBackdropClip(e.NewSize.Width - 2, e.NewSize.Height - 1);
    }

    private void UpdateBackdropClip(double w, double h)
    {
        if (w <= 2 || h <= 2) return;
        double rawCorner = _isInverted ? IslandCard.CornerRadius.TopLeft : IslandCard.CornerRadius.BottomLeft;
        double r = Math.Min(Math.Min(w / 2.0, h), Math.Max(0, rawCorner - 0.5));

        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            if (_isInverted)
            {
                // Rounded top-left & top-right corners; flat bottom flush with bottom screen bezel
                ctx.BeginFigure(new System.Windows.Point(0, h), isFilled: true, isClosed: true);
                ctx.LineTo(new System.Windows.Point(0, r), isStroked: false, isSmoothJoin: false);
                ctx.ArcTo(new System.Windows.Point(r, 0), new System.Windows.Size(r, r), 0, false, SweepDirection.Clockwise, false, false);
                ctx.LineTo(new System.Windows.Point(w - r, 0), isStroked: false, isSmoothJoin: false);
                ctx.ArcTo(new System.Windows.Point(w, r), new System.Windows.Size(r, r), 0, false, SweepDirection.Clockwise, false, false);
                ctx.LineTo(new System.Windows.Point(w, h), isStroked: false, isSmoothJoin: false);
            }
            else
            {
                // Flat top flush with top screen bezel; rounded bottom-left & bottom-right corners
                ctx.BeginFigure(new System.Windows.Point(0, 0), isFilled: true, isClosed: true);
                ctx.LineTo(new System.Windows.Point(w, 0), isStroked: false, isSmoothJoin: false);
                ctx.LineTo(new System.Windows.Point(w, h - r), isStroked: false, isSmoothJoin: false);
                ctx.ArcTo(new System.Windows.Point(w - r, h), new System.Windows.Size(r, r), 0, false, SweepDirection.Clockwise, false, false);
                ctx.LineTo(new System.Windows.Point(r, h), isStroked: false, isSmoothJoin: false);
                ctx.ArcTo(new System.Windows.Point(0, h - r), new System.Windows.Size(r, r), 0, false, SweepDirection.Clockwise, false, false);
            }
        }
        geo.Freeze();
        BackdropLayer.Clip = geo;
    }

    private void OnIslandMouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (_hudActive)
        {
            OnHudHoverEnter();
            return;
        }
        if (HasAnyExpandableActivity && !_isExpanded)
        {
            Expand();
        }
    }

    private void OnHoverCheckTick(object? sender, EventArgs e)
    {
        if (!_isExpanded || !IsVisible)
        {
            _hoverCheckTimer.Stop();
            return;
        }

        // Smooth 1-second progression while expanded & playing (reuses hover timer -> 0 extra idle CPU)
        DateTime now = DateTime.UtcNow;
        if (_activeExpandedMode == LiveActivityMode.Media
            && _isPlaying
            && !_isScrubbing
            && _durationSeconds > 1
            && now >= _suppressExternalTimelineUntilUtc
            && (now - _lastSmoothTickUtc).TotalMilliseconds >= 220)
        {
            _lastSmoothTickUtc = now;
            double livePos = Math.Clamp(
                _syncedPositionSeconds + (now - _lastTimelineSyncUtc).TotalSeconds,
                0,
                _durationSeconds);
            RenderTimelineVisual(livePos, _durationSeconds);
        }

        // Never auto-collapse while scrubbing or while an auto-expanded Timer alarm is ringing
        if (_isScrubbing || (_activeExpandedMode == LiveActivityMode.Timer && _timerState.IsFinished))
        {
            _cursorLeftSinceUtc = null;
            return;
        }

        if (!Win32Native.GetCursorPos(out var pt)) return;

        var mon = MonitorService.GetTargetMonitor();
        double dipX = pt.X / mon.DpiScaleX;
        double dipY = pt.Y / mon.DpiScaleY;

        double activeW = _currentExpandedWidth > 0 ? _currentExpandedWidth : ExpandedWidth;
        double activeH = _currentExpandedHeight > 0 ? _currentExpandedHeight : ExpandedHeight;
        double cardLeft = Left + (Width - activeW) / 2.0;
        bool insideX = dipX >= (cardLeft - 6) && dipX <= (cardLeft + activeW + 6);
        bool insideY = _isInverted
            ? (dipY >= (Top + Height - activeH - 6) && dipY <= (Top + Height + 2))
            : (dipY >= (Top - 2) && dipY <= (Top + activeH + 6));
        bool inside = insideX && insideY;

        if (inside)
        {
            _cursorLeftSinceUtc = null;
            return;
        }

        if (_cursorLeftSinceUtc == null)
        {
            _cursorLeftSinceUtc = DateTime.UtcNow;
            return;
        }

        if ((DateTime.UtcNow - _cursorLeftSinceUtc.Value).TotalMilliseconds >= 65)
        {
            _cursorLeftSinceUtc = null;
            Collapse();
        }
    }

    private void StartEqAnimations()
    {
        if (_eqAnimating && _eqAnimatingExpanded == _isExpanded) return;
        _eqAnimating = true;
        _eqAnimatingExpanded = _isExpanded;

        // Animate ONLY the currently visible EQ bar set (never burn GPU/CPU on hidden bars)
        if (_isExpanded)
        {
            StopBarSet(CEqScale1, CEqScale2, CEqScale3, CEqScale4);
            StartBarWave(EqScale1, 0.28, 0.82, 430, 0);
            StartBarWave(EqScale2, 0.34, 0.96, 520, 110);
            StartBarWave(EqScale3, 0.40, 1.00, 390, 210);
            StartBarWave(EqScale4, 0.32, 0.94, 480, 75);
            StartBarWave(EqScale5, 0.28, 0.86, 550, 175);
            StartBarWave(EqScale6, 0.26, 0.78, 450, 260);
        }
        else
        {
            StopBarSet(EqScale1, EqScale2, EqScale3, EqScale4, EqScale5, EqScale6);
            StartBarWave(CEqScale1, 0.30, 0.85, 420, 0);
            StartBarWave(CEqScale2, 0.38, 1.00, 510, 130);
            StartBarWave(CEqScale3, 0.34, 0.92, 450, 240);
            StartBarWave(CEqScale4, 0.28, 0.80, 480, 80);
        }
    }

    private static void StopBarSet(params ScaleTransform[] bars)
    {
        foreach (var st in bars)
        {
            st.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            st.ScaleY = 0.26;
        }
    }

    private void StopEqAnimations()
    {
        if (!_eqAnimating) return;
        _eqAnimating = false;

        ScaleTransform[] all =
        {
            EqScale1, EqScale2, EqScale3, EqScale4, EqScale5, EqScale6,
            CEqScale1, CEqScale2, CEqScale3, CEqScale4,
        };

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var dur = TimeSpan.FromMilliseconds(180);
        foreach (var st in all)
        {
            st.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(st.ScaleY, 0.26, dur) { EasingFunction = ease });
        }
    }

    private static void StartBarWave(ScaleTransform target, double minScale, double maxScale, int durationMs, int delayMs)
    {
        var anim = new DoubleAnimation
        {
            From = minScale,
            To = maxScale,
            Duration = TimeSpan.FromMilliseconds(durationMs),
            BeginTime = TimeSpan.FromMilliseconds(delayMs),
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
        };
        Timeline.SetDesiredFrameRate(anim, 30);
        target.BeginAnimation(ScaleTransform.ScaleYProperty, anim);
    }

    private void SetClickThrough(bool clickThrough)
    {
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        long ex = Win32Native.GetWindowLongPtr(hwnd, Win32Native.GWL_EXSTYLE).ToInt64();
        long next = clickThrough
            ? (ex | Win32Native.WS_EX_TRANSPARENT)
            : (ex & ~Win32Native.WS_EX_TRANSPARENT);
        if (next != ex)
        {
            Win32Native.SetWindowLongPtr(hwnd, Win32Native.GWL_EXSTYLE, new IntPtr(next));
        }
    }

    public void RepositionForTargetMonitor()
    {
        PositionCenteredAtTop();
        if (IsVisible)
        {
            EnsureTopmostWithoutActivating();
        }
    }

    private void PositionCenteredAtTop()
    {
        var mon = MonitorService.GetTargetMonitor();
        double targetLeft = mon.DipLeft + (mon.DipWidth - Width) / 2.0;
        double targetTop = _isInverted
            ? Math.Max(mon.DipTop, mon.DipBottom - Height)
            : mon.DipTop;

        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            int physW = (int)Math.Round(Width * mon.DpiScaleX);
            int physH = (int)Math.Round(Height * mon.DpiScaleY);
            int physX = mon.Bounds.Left + (mon.Bounds.Width - physW) / 2;
            int physY = _isInverted ? (mon.Bounds.Bottom - physH) : mon.Bounds.Top;

            Win32Native.SetWindowPos(
                hwnd,
                Win32Native.HWND_TOPMOST,
                physX,
                physY,
                physW,
                physH,
                Win32Native.SWP_NOACTIVATE);
        }

        Left = targetLeft;
        Top = targetTop;
    }

    public void EnsureTopmostWithoutActivating()
    {
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        Win32Native.SetWindowPos(
            hwnd,
            Win32Native.HWND_TOPMOST,
            0, 0, 0, 0,
            Win32Native.SWP_NOMOVE | Win32Native.SWP_NOSIZE | Win32Native.SWP_NOACTIVATE | Win32Native.SWP_SHOWWINDOW);
    }

    private void RenderTimelineVisual(double positionSeconds, double durationSeconds)
    {
        if (durationSeconds <= 1) return;
        double clamped = Math.Clamp(positionSeconds, 0, durationSeconds);
        double remaining = Math.Max(0, durationSeconds - clamped);
        ElapsedText.Text = FormatDuration(clamped);
        RemainingText.Text = $"−{FormatDuration(remaining)}";

        double ratio = Math.Clamp(clamped / durationSeconds, 0, 1);
        double trackWidth = ProgressTrack.ActualWidth > 10 ? ProgressTrack.ActualWidth : 212;
        double barHeight = (_isScrubbing || _isProgressHovered) && _canSeek ? 10.5 : 7.5;
        double r = barHeight / 2.0;

        ProgressFill.Width = Math.Max(ratio > 0.008 ? barHeight : 0, trackWidth * ratio);
        ProgressFill.CornerRadius = ratio >= 0.97
            ? new CornerRadius(r)
            : new CornerRadius(r, 1.8, 1.8, r);
    }

    private void AnimateProgressBarEmphasis(bool emphasized)
    {
        double targetH = emphasized ? 10.5 : 7.5;
        double r = targetH / 2.0;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var dur = TimeSpan.FromMilliseconds(120);

        ProgressTrack.BeginAnimation(HeightProperty, new DoubleAnimation(ProgressTrack.ActualHeight > 0 ? ProgressTrack.ActualHeight : ProgressTrack.Height, targetH, dur) { EasingFunction = ease });
        ProgressFill.BeginAnimation(HeightProperty, new DoubleAnimation(ProgressFill.ActualHeight > 0 ? ProgressFill.ActualHeight : ProgressFill.Height, targetH, dur) { EasingFunction = ease });
        ProgressTrack.CornerRadius = new CornerRadius(r);
        ProgressFill.Background = new SolidColorBrush(emphasized
            ? System.Windows.Media.Color.FromArgb(255, 255, 255, 255)
            : System.Windows.Media.Color.FromArgb(212, 255, 255, 255));
        ProgressTrack.Background = new SolidColorBrush(emphasized
            ? System.Windows.Media.Color.FromArgb(52, 255, 255, 255)
            : System.Windows.Media.Color.FromArgb(36, 255, 255, 255));

        var timeBrush = new SolidColorBrush(_isScrubbing
            ? System.Windows.Media.Color.FromArgb(238, 255, 255, 255)
            : System.Windows.Media.Color.FromArgb(143, 255, 255, 255));
        ElapsedText.Foreground = timeBrush;
        RemainingText.Foreground = timeBrush;
    }

    private double ComputeSecondsFromPointer(System.Windows.Input.MouseEventArgs e)
    {
        double trackWidth = ProgressTrack.ActualWidth > 10 ? ProgressTrack.ActualWidth : 212;
        double localX = e.GetPosition(ProgressTrack).X;
        double ratio = Math.Clamp(localX / trackWidth, 0, 1);
        return ratio * _durationSeconds;
    }

    private void OnProgressMouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_canSeek) return;
        _isProgressHovered = true;
        AnimateProgressBarEmphasis(true);
    }

    private void OnProgressMouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _isProgressHovered = false;
        if (!_isScrubbing)
        {
            AnimateProgressBarEmphasis(false);
        }
    }

    private void OnProgressMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!_canSeek || _durationSeconds <= 1) return;
        e.Handled = true;
        _isScrubbing = true;
        _scrubTargetSeconds = ComputeSecondsFromPointer(e);
        ProgressHitZone.CaptureMouse();
        AnimateProgressBarEmphasis(true);
        RenderTimelineVisual(_scrubTargetSeconds, _durationSeconds);
    }

    private void OnProgressMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_isScrubbing) return;
        e.Handled = true;
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            CommitScrub();
            return;
        }
        _scrubTargetSeconds = ComputeSecondsFromPointer(e);
        RenderTimelineVisual(_scrubTargetSeconds, _durationSeconds);
    }

    private void OnProgressMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isScrubbing) return;
        e.Handled = true;
        _scrubTargetSeconds = ComputeSecondsFromPointer(e);
        CommitScrub();
    }

    private void OnProgressLostMouseCapture(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (_isScrubbing)
        {
            CommitScrub();
        }
    }

    private void CommitScrub()
    {
        if (!_isScrubbing) return;
        _isScrubbing = false;
        if (ProgressHitZone.IsMouseCaptured)
        {
            ProgressHitZone.ReleaseMouseCapture();
        }

        double target = Math.Clamp(_scrubTargetSeconds, 0, _durationSeconds);
        _syncedPositionSeconds = target;
        _lastTimelineSyncUtc = DateTime.UtcNow;
        _suppressExternalTimelineUntilUtc = DateTime.UtcNow.AddMilliseconds(750);

        RenderTimelineVisual(target, _durationSeconds);
        AnimateProgressBarEmphasis(_isProgressHovered);
        SeekRequested?.Invoke(target);
    }

    private void CancelScrubIfActive()
    {
        _isProgressHovered = false;
        if (_isScrubbing)
        {
            _isScrubbing = false;
            if (ProgressHitZone.IsMouseCaptured)
            {
                ProgressHitZone.ReleaseMouseCapture();
            }
        }
        AnimateProgressBarEmphasis(false);
    }

    private void OnMediaHeaderClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        FocusSourceAppRequested?.Invoke();
    }

    private void OnPrevClick(object sender, RoutedEventArgs e) => PreviousRequested?.Invoke();
    private void OnPlayPauseClick(object sender, RoutedEventArgs e) => PlayPauseRequested?.Invoke();
    private void OnNextClick(object sender, RoutedEventArgs e) => NextRequested?.Invoke();

    private static string FormatDuration(double totalSeconds)
    {
        var ts = TimeSpan.FromSeconds(Math.Max(0, totalSeconds));
        return ts.Hours > 0
            ? $"{(int)ts.TotalHours}:{ts.Minutes:D2}:{ts.Seconds:D2}"
            : $"{ts.Minutes}:{ts.Seconds:D2}";
    }
}
