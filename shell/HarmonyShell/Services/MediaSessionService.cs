using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Security.Cryptography;
using System.Windows.Threading;
using HarmonyShell.Models;
using Windows.Media.Control;

namespace HarmonyShell.Services;

/// <summary>
/// Connects to Windows WinRT GlobalSystemMediaTransportControls (GSMTC) to track
/// Spotify, Chrome, Edge, YouTube, Apple Music, VLC, etc. with live 128px square album art,
/// dominant artwork accent color, live playback timeline, and transport controls.
/// </summary>
internal sealed class MediaSessionService : IDisposable
{
    private readonly Dispatcher _dispatcher;
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _currentSession;
    private string? _lastTrackKey;
    private string? _lastRawThumbHash;
    private string? _cachedThumbnailDataUrl;
    private byte[]? _cachedThumbnailPngBytes;
    private string _cachedAccentHex = "#38BDF8";
    private int _refreshGeneration;
    private bool _disposed;

    public event Action? MediaChanged;
    public MediaSessionDto Current { get; private set; } = new();
    public byte[]? CurrentThumbnailPngBytes => Current.HasMedia ? _cachedThumbnailPngBytes : null;
    public string? CurrentSourceAppUserModelId => _currentSession?.SourceAppUserModelId;

    public MediaSessionService(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
    }

    public async Task StartAsync()
    {
        try
        {
            _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            if (_disposed || _manager == null) return;

            _manager.CurrentSessionChanged += OnCurrentSessionChanged;
            AttachSession(_manager.GetCurrentSession());
            await RefreshMediaAsync(forceCheckThumbnail: true);
            ShellLogger.Info("MediaSessionService (WinRT GSMTC) started.");
        }
        catch (Exception ex)
        {
            ShellLogger.Error("MediaSessionService StartAsync failed", ex);
        }
    }

    private void OnCurrentSessionChanged(
        GlobalSystemMediaTransportControlsSessionManager sender,
        CurrentSessionChangedEventArgs args)
    {
        if (_disposed) return;
        _dispatcher.BeginInvoke(async () =>
        {
            if (_disposed) return;
            AttachSession(_manager?.GetCurrentSession());
            await RefreshMediaAsync(forceCheckThumbnail: true);
        });
    }

    private void AttachSession(GlobalSystemMediaTransportControlsSession? session)
    {
        if (_currentSession != null)
        {
            try
            {
                _currentSession.MediaPropertiesChanged -= OnSessionMediaUpdated;
                _currentSession.PlaybackInfoChanged -= OnSessionPlaybackUpdated;
                _currentSession.TimelinePropertiesChanged -= OnSessionTimelineUpdated;
            }
            catch
            {
                // Ignore if previous session already closed
            }
        }

        _currentSession = session;

        if (_currentSession != null)
        {
            try
            {
                _currentSession.MediaPropertiesChanged += OnSessionMediaUpdated;
                _currentSession.PlaybackInfoChanged += OnSessionPlaybackUpdated;
                _currentSession.TimelinePropertiesChanged += OnSessionTimelineUpdated;
            }
            catch
            {
                _currentSession = null;
            }
        }
    }

    private void OnSessionMediaUpdated(
        GlobalSystemMediaTransportControlsSession sender,
        MediaPropertiesChangedEventArgs args)
    {
        if (_disposed) return;
        // Always re-check thumbnail on MediaPropertiesChanged: Chrome/YouTube sends the new title first
        // with a temporary Chrome logo, then fires a second MediaPropertiesChanged once the cover finishes loading.
        _dispatcher.BeginInvoke(async () => await RefreshMediaAsync(forceCheckThumbnail: true));
    }

    private void OnSessionPlaybackUpdated(
        GlobalSystemMediaTransportControlsSession sender,
        PlaybackInfoChangedEventArgs args)
    {
        if (_disposed) return;
        _dispatcher.BeginInvoke(async () => await RefreshMediaAsync(forceCheckThumbnail: true));
    }

    private void OnSessionTimelineUpdated(
        GlobalSystemMediaTransportControlsSession sender,
        TimelinePropertiesChangedEventArgs args)
    {
        if (_disposed) return;
        _dispatcher.BeginInvoke(() => RefreshTimelineOnly());
    }

    public void RefreshTimelineOnly()
    {
        if (_disposed || !Current.HasMedia) return;
        var session = _currentSession ?? _manager?.GetCurrentSession();
        if (session == null) return;

        var (pos, dur) = ReadTimeline(session, Current.IsPlaying);
        bool canSeek = ReadCanSeek(session, dur);
        if (Math.Abs(pos - Current.PositionSeconds) >= 0.4
            || Math.Abs(dur - Current.DurationSeconds) >= 0.5
            || canSeek != Current.CanSeek)
        {
            Current = CloneWithTimeline(Current, pos, dur, canSeek);
            MediaChanged?.Invoke();
        }
    }

    private static MediaSessionDto CloneWithTimeline(
        MediaSessionDto src,
        double positionSeconds,
        double durationSeconds,
        bool canSeek) =>
        new()
        {
            HasMedia = src.HasMedia,
            IsPlaying = src.IsPlaying,
            Title = src.Title,
            Artist = src.Artist,
            SourceApp = src.SourceApp,
            ThumbnailDataUrl = src.ThumbnailDataUrl,
            AccentHex = src.AccentHex,
            PositionSeconds = positionSeconds,
            DurationSeconds = durationSeconds,
            CanSeek = canSeek,
        };

    public async Task RefreshMediaAsync(bool forceCheckThumbnail = true)
    {
        if (_disposed) return;

        var session = _currentSession ?? _manager?.GetCurrentSession();
        if (session == null)
        {
            _lastTrackKey = null;
            _lastRawThumbHash = null;
            _cachedThumbnailDataUrl = null;
            _cachedThumbnailPngBytes = null;
            SetState(new MediaSessionDto());
            return;
        }

        try
        {
            var playback = session.GetPlaybackInfo();
            var status = playback?.PlaybackStatus ?? GlobalSystemMediaTransportControlsSessionPlaybackStatus.Closed;

            if (status is GlobalSystemMediaTransportControlsSessionPlaybackStatus.Closed
                or GlobalSystemMediaTransportControlsSessionPlaybackStatus.Stopped)
            {
                _lastTrackKey = null;
                _lastRawThumbHash = null;
                _cachedThumbnailDataUrl = null;
                _cachedThumbnailPngBytes = null;
                SetState(new MediaSessionDto());
                return;
            }

            var props = await session.TryGetMediaPropertiesAsync();
            string title = SanitizeSingleLine(props?.Title);
            string artist = SanitizeSingleLine(props?.Artist);

            if (string.IsNullOrWhiteSpace(title))
            {
                SetState(new MediaSessionDto());
                return;
            }

            string trackKey = $"{title}|{artist}|{session.SourceAppUserModelId}";
            bool trackChanged = !string.Equals(trackKey, _lastTrackKey, StringComparison.Ordinal);
            if (trackChanged)
            {
                _lastTrackKey = trackKey;
                ScheduleDelayedThumbnailRetries(trackKey);
            }

            if (forceCheckThumbnail || trackChanged || _cachedThumbnailPngBytes == null)
            {
                await RefreshThumbnailIfBytesChangedAsync(props?.Thumbnail);
            }

            bool isPlaying = status == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            var (pos, dur) = ReadTimeline(session, isPlaying);
            bool canSeek = ReadCanSeek(session, dur);

            SetState(new MediaSessionDto
            {
                HasMedia = true,
                IsPlaying = isPlaying,
                Title = title,
                Artist = artist,
                SourceApp = FormatSourceAppName(session.SourceAppUserModelId),
                ThumbnailDataUrl = _cachedThumbnailDataUrl,
                AccentHex = _cachedAccentHex,
                PositionSeconds = pos,
                DurationSeconds = dur,
                CanSeek = canSeek,
            });
        }
        catch
        {
            SetState(new MediaSessionDto());
        }
    }

    private void ScheduleDelayedThumbnailRetries(string expectedTrackKey)
    {
        int gen = ++_refreshGeneration;
        _ = _dispatcher.InvokeAsync(async () =>
        {
            int[] delaysMs = { 550, 1400, 2800 };
            foreach (int delay in delaysMs)
            {
                await Task.Delay(delay);
                if (_disposed || gen != _refreshGeneration) return;
                if (!string.Equals(_lastTrackKey, expectedTrackKey, StringComparison.Ordinal)) return;
                await RefreshMediaAsync(forceCheckThumbnail: true);
            }
        });
    }

    private async Task RefreshThumbnailIfBytesChangedAsync(
        global::Windows.Storage.Streams.IRandomAccessStreamReference? thumbnailRef)
    {
        if (thumbnailRef == null)
        {
            if (_lastRawThumbHash != null)
            {
                _lastRawThumbHash = null;
                _cachedThumbnailDataUrl = null;
                _cachedThumbnailPngBytes = null;
                _cachedAccentHex = "#38BDF8";
            }
            return;
        }

        try
        {
            using var winrtStream = await thumbnailRef.OpenReadAsync();
            using var netStream = winrtStream.AsStreamForRead();
            using var rawCopy = new MemoryStream();
            await netStream.CopyToAsync(rawCopy);
            byte[] rawBytes = rawCopy.ToArray();
            if (rawBytes.Length == 0) return;

            string hash = Convert.ToHexString(SHA256.HashData(rawBytes));
            if (string.Equals(hash, _lastRawThumbHash, StringComparison.Ordinal))
            {
                return; // Exact same image bytes; skip bitmap decode/resize
            }

            _lastRawThumbHash = hash;
            rawCopy.Position = 0;

            using var srcImg = Image.FromStream(rawCopy);
            using var resized = new Bitmap(128, 128, PixelFormat.Format32bppArgb);
            using (var gfx = Graphics.FromImage(resized))
            {
                gfx.CompositingQuality = CompositingQuality.HighQuality;
                gfx.InterpolationMode = InterpolationMode.HighQualityBicubic;
                gfx.SmoothingMode = SmoothingMode.HighQuality;

                int side = Math.Min(srcImg.Width, srcImg.Height);
                int sx = (srcImg.Width - side) / 2;
                int sy = (srcImg.Height - side) / 2;
                gfx.DrawImage(
                    srcImg,
                    new Rectangle(0, 0, 128, 128),
                    new Rectangle(sx, sy, side, side),
                    GraphicsUnit.Pixel);
            }

            _cachedAccentHex = ExtractVibrantAccent(resized);

            using var pngStream = new MemoryStream();
            resized.Save(pngStream, ImageFormat.Png);
            _cachedThumbnailPngBytes = pngStream.ToArray();
            _cachedThumbnailDataUrl = $"data:image/png;base64,{Convert.ToBase64String(_cachedThumbnailPngBytes)}";
        }
        catch
        {
            // Keep previous artwork on transient stream read errors
        }
    }

    public async Task TogglePlayPauseAsync()
    {
        var session = _currentSession ?? _manager?.GetCurrentSession();
        if (session == null) return;
        try
        {
            await session.TryTogglePlayPauseAsync();
            await Task.Delay(80);
            await RefreshMediaAsync(forceCheckThumbnail: true);
        }
        catch
        {
            // Ignore transient transport errors
        }
    }

    public async Task SkipNextAsync()
    {
        var session = _currentSession ?? _manager?.GetCurrentSession();
        if (session == null) return;
        try
        {
            await session.TrySkipNextAsync();
            await Task.Delay(150);
            await RefreshMediaAsync(forceCheckThumbnail: true);
        }
        catch
        {
            // Ignore
        }
    }

    public async Task SkipPreviousAsync()
    {
        var session = _currentSession ?? _manager?.GetCurrentSession();
        if (session == null) return;
        try
        {
            await session.TrySkipPreviousAsync();
            await Task.Delay(150);
            await RefreshMediaAsync(forceCheckThumbnail: true);
        }
        catch
        {
            // Ignore
        }
    }

    public async Task SeekToSecondsAsync(double targetSeconds)
    {
        var session = _currentSession ?? _manager?.GetCurrentSession();
        if (session == null) return;
        try
        {
            var tl = session.GetTimelineProperties();
            if (tl == null) return;
            double duration = Math.Max(0, (tl.EndTime - tl.StartTime).TotalSeconds);
            if (duration <= 1.0) return;

            double clamped = Math.Clamp(targetSeconds, 0, duration);
            long requestedTicks = (tl.StartTime + TimeSpan.FromSeconds(clamped)).Ticks;
            bool ok = await session.TryChangePlaybackPositionAsync(requestedTicks);
            ShellLogger.Info($"MediaSessionService: SeekTo {clamped:F1}s / {duration:F1}s -> ok={ok}");

            if (ok && Current.HasMedia)
            {
                Current = CloneWithTimeline(Current, clamped, duration, Current.CanSeek);
                MediaChanged?.Invoke();
            }

            await Task.Delay(180);
            RefreshTimelineOnly();
        }
        catch (Exception ex)
        {
            ShellLogger.Error("MediaSessionService SeekToSecondsAsync failed", ex);
        }
    }

    private static bool ReadCanSeek(GlobalSystemMediaTransportControlsSession session, double durationSeconds)
    {
        if (durationSeconds <= 1.0) return false;
        try
        {
            var controls = session.GetPlaybackInfo()?.Controls;
            return controls?.IsPlaybackPositionEnabled ?? false;
        }
        catch
        {
            return false;
        }
    }

    private static (double PositionSeconds, double DurationSeconds) ReadTimeline(
        GlobalSystemMediaTransportControlsSession session,
        bool isPlaying)
    {
        try
        {
            var tl = session.GetTimelineProperties();
            if (tl == null) return (0, 0);

            double duration = Math.Max(0, (tl.EndTime - tl.StartTime).TotalSeconds);
            if (duration <= 0) return (0, 0);

            double pos = (tl.Position - tl.StartTime).TotalSeconds;
            if (isPlaying && tl.LastUpdatedTime.Year > 2000)
            {
                double elapsed = (DateTimeOffset.UtcNow - tl.LastUpdatedTime.ToUniversalTime()).TotalSeconds;
                if (elapsed > 0 && elapsed < 3600)
                {
                    pos += elapsed;
                }
            }

            return (Math.Clamp(pos, 0, duration), duration);
        }
        catch
        {
            return (0, 0);
        }
    }

    private void SetState(MediaSessionDto next)
    {
        bool changed =
            Current.HasMedia != next.HasMedia
            || Current.IsPlaying != next.IsPlaying
            || Current.Title != next.Title
            || Current.Artist != next.Artist
            || Current.SourceApp != next.SourceApp
            || Current.ThumbnailDataUrl != next.ThumbnailDataUrl
            || Current.AccentHex != next.AccentHex
            || Current.CanSeek != next.CanSeek
            || Math.Abs(Current.PositionSeconds - next.PositionSeconds) >= 0.5
            || Math.Abs(Current.DurationSeconds - next.DurationSeconds) >= 0.5;

        Current = next;
        if (changed)
        {
            MediaChanged?.Invoke();
        }
    }

    private static string ExtractVibrantAccent(Bitmap bmp)
    {
        double rSum = 0, gSum = 0, bSum = 0, weightSum = 0;
        for (int y = 8; y < bmp.Height - 8; y += 6)
        {
            for (int x = 8; x < bmp.Width - 8; x += 6)
            {
                Color c = bmp.GetPixel(x, y);
                double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
                double max = Math.Max(r, Math.Max(g, b));
                double min = Math.Min(r, Math.Min(g, b));
                double sat = max > 0.001 ? (max - min) / max : 0;
                double lum = 0.2126 * r + 0.7152 * g + 0.0722 * b;
                double w = sat * sat * (1.0 - Math.Abs(lum - 0.56) * 1.1);
                if (w > 0.05)
                {
                    rSum += c.R * w;
                    gSum += c.G * w;
                    bSum += c.B * w;
                    weightSum += w;
                }
            }
        }

        if (weightSum <= 0.5) return "#38BDF8";

        int ar = Math.Clamp((int)Math.Round(rSum / weightSum * 1.18), 75, 255);
        int ag = Math.Clamp((int)Math.Round(gSum / weightSum * 1.18), 75, 255);
        int ab = Math.Clamp((int)Math.Round(bSum / weightSum * 1.18), 75, 255);
        return $"#{ar:X2}{ag:X2}{ab:X2}";
    }

    private static string FormatSourceAppName(string? aumid)
    {
        if (string.IsNullOrWhiteSpace(aumid)) return "Medya";
        string lower = aumid.ToLowerInvariant();
        if (lower.Contains("spotify")) return "Spotify";
        if (lower.Contains("chrome")) return "Chrome";
        if (lower.Contains("msedge") || lower.Contains("edge")) return "Edge";
        if (lower.Contains("firefox")) return "Firefox";
        if (lower.Contains("brave")) return "Brave";
        if (lower.Contains("opera")) return "Opera";
        if (lower.Contains("vlc")) return "VLC";
        if (lower.Contains("applemusic")) return "Apple Music";
        string clean = Path.GetFileNameWithoutExtension(aumid.Split('!')[0]);
        return string.IsNullOrWhiteSpace(clean) ? "Medya" : clean;
    }

    internal static string SanitizeSingleLine(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        var sb = new System.Text.StringBuilder(value.Length);
        bool prevSpace = false;
        foreach (char ch in value)
        {
            if (char.IsWhiteSpace(ch) || ch is '\r' or '\n' or '\t' or '\v' or '\f' or '\u2028' or '\u2029')
            {
                if (sb.Length > 0 && !prevSpace)
                {
                    sb.Append(' ');
                    prevSpace = true;
                }
            }
            else
            {
                sb.Append(ch);
                prevSpace = false;
            }
        }
        if (sb.Length > 0 && sb[sb.Length - 1] == ' ')
        {
            sb.Length--;
        }
        return sb.ToString();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        AttachSession(null);
        if (_manager != null)
        {
            try { _manager.CurrentSessionChanged -= OnCurrentSessionChanged; } catch { }
            _manager = null;
        }
    }
}
