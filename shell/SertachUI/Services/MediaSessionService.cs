using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Security.Cryptography;
using System.Windows.Threading;
using SertachUI.Models;
using Windows.Media.Control;

namespace SertachUI.Services;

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
    private string? _cachedSiteIconDataUrl;
    private byte[]? _cachedSiteIconPngBytes;
    private string _cachedAccentHex = "#38BDF8";
    private int _refreshGeneration;
    private int _hdLookupGeneration;
    private CancellationTokenSource? _hdLookupCts;
    private bool _lastRawThumbWasBrowserLogo;
    private readonly Dictionary<string, (byte[] Bytes, string DataUrl, string AccentHex)> _hdArtworkCache = new(StringComparer.Ordinal);
    private readonly HashSet<string> _hdArtworkMissKeys = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (byte[] Bytes, string DataUrl)> _siteIconCache = new(StringComparer.OrdinalIgnoreCase);
    private bool _disposed;

    public event Action? MediaChanged;
    public MediaSessionDto Current { get; private set; } = new();
    public byte[]? CurrentThumbnailPngBytes => Current.HasMedia ? _cachedThumbnailPngBytes : null;
    public byte[]? CurrentSiteIconPngBytes => Current.HasMedia ? _cachedSiteIconPngBytes : null;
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
            SiteIconDataUrl = src.SiteIconDataUrl,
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
            _cachedSiteIconDataUrl = null;
            _cachedSiteIconPngBytes = null;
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
                _cachedSiteIconDataUrl = null;
                _cachedSiteIconPngBytes = null;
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
                _lastRawThumbHash = null;
                _lastRawThumbWasBrowserLogo = false;
                _cachedThumbnailDataUrl = null;
                _cachedThumbnailPngBytes = null;
                _cachedAccentHex = "#38BDF8";
                _cachedSiteIconDataUrl = null;
                _cachedSiteIconPngBytes = null;
                _hdLookupGeneration++;
                CancelPendingHdLookup();
                ScheduleDelayedThumbnailRetries(trackKey);
            }

            if (forceCheckThumbnail || trackChanged || _cachedThumbnailPngBytes == null)
            {
                await RefreshThumbnailIfBytesChangedAsync(
                    props?.Thumbnail,
                    trackKey,
                    title,
                    artist,
                    session.SourceAppUserModelId);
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
                SiteIconDataUrl = _cachedSiteIconDataUrl,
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
        global::Windows.Storage.Streams.IRandomAccessStreamReference? thumbnailRef,
        string trackKey,
        string title,
        string artist,
        string? sourceAumid)
    {
        if (_hdArtworkCache.TryGetValue(trackKey, out var cachedHd))
        {
            _cachedThumbnailPngBytes = cachedHd.Bytes;
            _cachedThumbnailDataUrl = cachedHd.DataUrl;
            _cachedAccentHex = cachedHd.AccentHex;
            return;
        }

        if (thumbnailRef == null)
        {
            if (_lastRawThumbHash != null)
            {
                _lastRawThumbHash = null;
                _cachedThumbnailDataUrl = null;
                _cachedThumbnailPngBytes = null;
                _cachedAccentHex = "#38BDF8";
            }
            TriggerHdArtworkUpgrade(trackKey, title, artist, sourceAumid);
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
                if (_lastRawThumbWasBrowserLogo)
                {
                    _cachedThumbnailPngBytes = null;
                    _cachedThumbnailDataUrl = null;
                    _cachedAccentHex = "#94A3B8";
                    TriggerHdArtworkUpgrade(trackKey, title, artist, sourceAumid);
                }
                return; // Exact same image bytes; skip bitmap decode/resize
            }

            _lastRawThumbHash = hash;
            using (var probeBmp = DecodeToBitmap(rawBytes))
            {
                if (IsLikelyBrowserAppIcon(probeBmp, sourceAumid))
                {
                    _lastRawThumbWasBrowserLogo = true;
                    _cachedThumbnailPngBytes = null;
                    _cachedThumbnailDataUrl = null;
                    _cachedAccentHex = "#94A3B8";
                    ShellLogger.Info($"MediaSessionService: suppressed browser logo ({probeBmp.Width}x{probeBmp.Height}) for '{title}'");
                    TriggerHdArtworkUpgrade(trackKey, title, artist, sourceAumid);
                    return;
                }
            }

            _lastRawThumbWasBrowserLogo = false;
            var (outBytes, dataUrl, accentHex, srcW, srcH, outW, outH, isLowRes) =
                ProcessArtworkBytes(rawBytes, sharpenIfUpscaled: true);

            _cachedAccentHex = accentHex;
            _cachedThumbnailPngBytes = outBytes;
            _cachedThumbnailDataUrl = dataUrl;
            ShellLogger.Info($"MediaSessionService: artwork {srcW}x{srcH} -> {outW}x{outH} ({outBytes.Length} B)");

            if (isLowRes)
            {
                TriggerHdArtworkUpgrade(trackKey, title, artist, sourceAumid);
            }
        }
        catch
        {
            // Keep previous artwork on transient stream read errors
        }
    }

    private static bool IsLikelyBrowserAppIcon(Bitmap bmp, string? sourceAumid)
    {
        if (!MediaArtworkResolver.IsBrowserSource(sourceAumid)) return false;
        if (bmp.Width < 32 || bmp.Height < 32 || bmp.Width > 320) return false;
        if (Math.Abs(bmp.Width - bmp.Height) > 4) return false;

        int w = bmp.Width;
        int h = bmp.Height;
        ReadOnlySpan<(int X, int Y)> corners =
        [
            (1, 1), (w - 2, 1), (1, h - 2), (w - 2, h - 2),
            (3, 3), (w - 4, 3), (3, h - 4), (w - 4, h - 4),
        ];

        int transparentCorners = 0;
        foreach (var pt in corners)
        {
            if (bmp.GetPixel(pt.X, pt.Y).A <= 24)
            {
                transparentCorners++;
            }
        }
        if (transparentCorners < 6) return false;

        int gridTotal = 0;
        int gridTransparent = 0;
        int stepX = Math.Max(1, w / 16);
        int stepY = Math.Max(1, h / 16);
        for (int y = 0; y < h; y += stepY)
        {
            for (int x = 0; x < w; x += stepX)
            {
                gridTotal++;
                if (bmp.GetPixel(x, y).A <= 24)
                {
                    gridTransparent++;
                }
            }
        }

        return gridTotal > 0 && (double)gridTransparent / gridTotal >= 0.10;
    }

    private void CancelPendingHdLookup()
    {
        if (_hdLookupCts != null)
        {
            try { _hdLookupCts.Cancel(); } catch { }
            _hdLookupCts.Dispose();
            _hdLookupCts = null;
        }
    }

    private void TriggerHdArtworkUpgrade(string trackKey, string title, string artist, string? sourceAumid)
    {
        if (_disposed || _hdArtworkCache.ContainsKey(trackKey) || _hdArtworkMissKeys.Contains(trackKey)) return;

        CancelPendingHdLookup();
        var cts = new CancellationTokenSource();
        _hdLookupCts = cts;
        int lookupGen = ++_hdLookupGeneration;

        _ = Task.Run(async () =>
        {
            MediaArtworkResolution resolution = await MediaArtworkResolver.ResolveMediaArtworkAsync(
                title,
                artist,
                sourceAumid,
                cts.Token);

            if (resolution.ArtworkBytes is not { Length: > 0 }
                && resolution.SiteIconBytes is not { Length: > 0 })
            {
                if (!cts.IsCancellationRequested && !_disposed)
                {
                    await _dispatcher.InvokeAsync(() =>
                    {
                        if (_hdArtworkMissKeys.Count >= 64) _hdArtworkMissKeys.Clear();
                        _hdArtworkMissKeys.Add(trackKey);
                    });
                }
                return;
            }
            if (cts.IsCancellationRequested || _disposed) return;

            try
            {
                if (resolution.ArtworkBytes is { Length: > 0 } hdRaw)
                {
                    var processed = ProcessArtworkBytes(hdRaw, sharpenIfUpscaled: false);

                    await _dispatcher.InvokeAsync(() =>
                    {
                        if (_disposed
                            || lookupGen != _hdLookupGeneration
                            || !string.Equals(_lastTrackKey, trackKey, StringComparison.Ordinal)
                            || !Current.HasMedia)
                        {
                            return;
                        }

                        if (_hdArtworkCache.Count >= 48)
                        {
                            string oldestKey = _hdArtworkCache.Keys.First();
                            _hdArtworkCache.Remove(oldestKey);
                        }
                        _hdArtworkCache[trackKey] = (processed.OutBytes, processed.DataUrl, processed.AccentHex);

                        _cachedThumbnailPngBytes = processed.OutBytes;
                        _cachedThumbnailDataUrl = processed.DataUrl;
                        _cachedSiteIconPngBytes = null;
                        _cachedSiteIconDataUrl = null;
                        _cachedAccentHex = processed.AccentHex;

                        Current = new MediaSessionDto
                        {
                            HasMedia = Current.HasMedia,
                            IsPlaying = Current.IsPlaying,
                            Title = Current.Title,
                            Artist = Current.Artist,
                            SourceApp = Current.SourceApp,
                            ThumbnailDataUrl = processed.DataUrl,
                            SiteIconDataUrl = null,
                            AccentHex = processed.AccentHex,
                            PositionSeconds = Current.PositionSeconds,
                            DurationSeconds = Current.DurationSeconds,
                            CanSeek = Current.CanSeek,
                        };

                        ShellLogger.Info(
                            $"MediaSessionService: HD artwork upgraded for '{title}' ({processed.SrcW}x{processed.SrcH} -> {processed.OutW}x{processed.OutH}, {processed.OutBytes.Length} B)");
                        MediaChanged?.Invoke();
                    });
                    return;
                }

                var processedIcon = ProcessArtworkBytes(resolution.SiteIconBytes!, sharpenIfUpscaled: false);
                await _dispatcher.InvokeAsync(() =>
                {
                    if (_disposed
                        || lookupGen != _hdLookupGeneration
                        || !string.Equals(_lastTrackKey, trackKey, StringComparison.Ordinal)
                        || !Current.HasMedia)
                    {
                        return;
                    }

                    string host = resolution.SiteHost ?? string.Empty;
                    if (host.Length == 0) return;
                    if (!_siteIconCache.TryGetValue(host, out var cachedIcon))
                    {
                        if (_siteIconCache.Count >= 64)
                        {
                            string oldestHost = _siteIconCache.Keys.First();
                            _siteIconCache.Remove(oldestHost);
                        }
                        cachedIcon = (processedIcon.OutBytes, processedIcon.DataUrl);
                        _siteIconCache[host] = cachedIcon;
                    }

                    _cachedSiteIconPngBytes = cachedIcon.Bytes;
                    _cachedSiteIconDataUrl = cachedIcon.DataUrl;
                    if (_hdArtworkMissKeys.Count >= 64) _hdArtworkMissKeys.Clear();
                    _hdArtworkMissKeys.Add(trackKey);
                    Current = new MediaSessionDto
                    {
                        HasMedia = Current.HasMedia,
                        IsPlaying = Current.IsPlaying,
                        Title = Current.Title,
                        Artist = Current.Artist,
                        SourceApp = Current.SourceApp,
                        ThumbnailDataUrl = Current.ThumbnailDataUrl,
                        SiteIconDataUrl = cachedIcon.DataUrl,
                        AccentHex = Current.AccentHex,
                        PositionSeconds = Current.PositionSeconds,
                        DurationSeconds = Current.DurationSeconds,
                        CanSeek = Current.CanSeek,
                    };

                    ShellLogger.Info($"MediaSessionService: resolved site icon for '{host}'");
                    MediaChanged?.Invoke();
                });
            }
            catch (Exception ex)
            {
                ShellLogger.Error($"MediaSessionService HD artwork decode failed for '{title}'", ex);
            }
        }, cts.Token);
    }

    private static bool IsWebP(byte[] bytes) =>
        bytes.Length >= 12
        && bytes[0] == (byte)'R' && bytes[1] == (byte)'I' && bytes[2] == (byte)'F' && bytes[3] == (byte)'F'
        && bytes[8] == (byte)'W' && bytes[9] == (byte)'E' && bytes[10] == (byte)'B' && bytes[11] == (byte)'P';

    private static bool IsIco(byte[] bytes) =>
        bytes.Length >= 6
        && bytes[0] == 0 && bytes[1] == 0 && bytes[2] == 1 && bytes[3] == 0;

    private static Bitmap DecodeToBitmap(byte[] rawBytes)
    {
        if (!IsWebP(rawBytes) && !IsIco(rawBytes))
        {
            try
            {
                using var ms = new MemoryStream(rawBytes, writable: false);
                using var img = Image.FromStream(ms);
                return new Bitmap(img);
            }
            catch
            {
                // Fall through to Windows WIC decoder for WebP without extension or modern formats
            }
        }

        using var wicStream = new MemoryStream(rawBytes, writable: false);
        var decoder = global::System.Windows.Media.Imaging.BitmapDecoder.Create(
            wicStream,
            global::System.Windows.Media.Imaging.BitmapCreateOptions.None,
            global::System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);

        var encoder = new global::System.Windows.Media.Imaging.PngBitmapEncoder();
        var largestFrame = decoder.Frames
            .OrderByDescending(frame => (long)frame.PixelWidth * frame.PixelHeight)
            .First();
        encoder.Frames.Add(largestFrame);
        using var pngOut = new MemoryStream();
        encoder.Save(pngOut);
        pngOut.Position = 0;
        using var pngImg = Image.FromStream(pngOut);
        return new Bitmap(pngImg);
    }

    private static (byte[] OutBytes, string DataUrl, string AccentHex, int SrcW, int SrcH, int OutW, int OutH, bool IsLowRes)
        ProcessArtworkBytes(byte[] rawBytes, bool sharpenIfUpscaled)
    {
        using var srcBmp = DecodeToBitmap(rawBytes);
        string accentHex = ExtractVibrantAccent(srcBmp);

        Rectangle? trimRect = TryGetTrimmedLetterboxRect(srcBmp);
        Rectangle cropRect = trimRect ?? new Rectangle(0, 0, srcBmp.Width, srcBmp.Height);
        bool isLowRes = Math.Min(cropRect.Width, cropRect.Height) < 260;

        const int MaxEdge = 640;
        const int UpscaleTargetLongEdge = 480;
        int outW = cropRect.Width;
        int outH = cropRect.Height;
        bool didUpscale = false;

        if (Math.Max(outW, outH) > MaxEdge)
        {
            double scale = (double)MaxEdge / Math.Max(outW, outH);
            outW = Math.Max(1, (int)Math.Round(outW * scale));
            outH = Math.Max(1, (int)Math.Round(outH * scale));
        }
        else if (sharpenIfUpscaled && isLowRes && Math.Max(outW, outH) < UpscaleTargetLongEdge)
        {
            double scale = (double)UpscaleTargetLongEdge / Math.Max(outW, outH);
            outW = Math.Max(1, (int)Math.Round(outW * scale));
            outH = Math.Max(1, (int)Math.Round(outH * scale));
            didUpscale = true;
        }

        string? rawMime = IsPng(rawBytes) ? "image/png" : IsJpeg(rawBytes) ? "image/jpeg" : null;
        byte[] outBytes;
        string outMime;

        if (trimRect == null
            && !didUpscale
            && srcBmp.Width <= MaxEdge
            && srcBmp.Height <= MaxEdge
            && rawBytes.Length <= 350_000
            && rawMime != null)
        {
            outBytes = rawBytes;
            outMime = rawMime;
        }
        else
        {
            using var outputBmp = new Bitmap(outW, outH, PixelFormat.Format32bppArgb);
            using (var gfx = Graphics.FromImage(outputBmp))
            {
                gfx.CompositingQuality = CompositingQuality.HighQuality;
                gfx.InterpolationMode = InterpolationMode.HighQualityBicubic;
                gfx.SmoothingMode = SmoothingMode.HighQuality;
                gfx.PixelOffsetMode = PixelOffsetMode.HighQuality;
                gfx.DrawImage(
                    srcBmp,
                    new Rectangle(0, 0, outW, outH),
                    cropRect,
                    GraphicsUnit.Pixel);
            }

            if (didUpscale)
            {
                ApplyGentleUnsharpMask(outputBmp, amount: 0.42);
            }

            (outBytes, outMime) = EncodeHighQualityArtwork(outputBmp);
        }

        string dataUrl = $"data:{outMime};base64,{Convert.ToBase64String(outBytes)}";
        return (outBytes, dataUrl, accentHex, srcBmp.Width, srcBmp.Height, outW, outH, isLowRes);
    }

    private static void ApplyGentleUnsharpMask(Bitmap bmp, double amount)
    {
        int w = bmp.Width;
        int h = bmp.Height;
        if (w < 4 || h < 4) return;

        var rect = new Rectangle(0, 0, w, h);
        BitmapData data = bmp.LockBits(rect, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
        try
        {
            int stride = data.Stride;
            int totalBytes = stride * h;
            byte[] src = new byte[totalBytes];
            byte[] dst = new byte[totalBytes];
            System.Runtime.InteropServices.Marshal.Copy(data.Scan0, src, 0, totalBytes);
            Buffer.BlockCopy(src, 0, dst, 0, totalBytes);

            for (int y = 1; y < h - 1; y++)
            {
                int row = y * stride;
                int rowUp = (y - 1) * stride;
                int rowDn = (y + 1) * stride;

                for (int x = 1; x < w - 1; x++)
                {
                    int idx = row + x * 4;
                    int idxL = idx - 4;
                    int idxR = idx + 4;
                    int idxU = rowUp + x * 4;
                    int idxD = rowDn + x * 4;

                    for (int c = 0; c < 3; c++)
                    {
                        int center = src[idx + c];
                        int blur = (center * 4 + src[idxL + c] + src[idxR + c] + src[idxU + c] + src[idxD + c]) >> 3;
                        int sharp = (int)Math.Round(center + (center - blur) * amount);
                        dst[idx + c] = (byte)Math.Clamp(sharp, 0, 255);
                    }
                }
            }

            System.Runtime.InteropServices.Marshal.Copy(dst, 0, data.Scan0, totalBytes);
        }
        finally
        {
            bmp.UnlockBits(data);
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
            || Current.SiteIconDataUrl != next.SiteIconDataUrl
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
        int padX = Math.Min(8, bmp.Width / 10);
        int padY = Math.Min(8, bmp.Height / 10);
        int stepX = Math.Max(4, bmp.Width / 24);
        int stepY = Math.Max(4, bmp.Height / 24);

        for (int y = padY; y < bmp.Height - padY; y += stepY)
        {
            for (int x = padX; x < bmp.Width - padX; x += stepX)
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

    private static bool IsPng(byte[] bytes) =>
        bytes.Length >= 8
        && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47
        && bytes[4] == 0x0D && bytes[5] == 0x0A && bytes[6] == 0x1A && bytes[7] == 0x0A;

    private static bool IsJpeg(byte[] bytes) =>
        bytes.Length >= 3
        && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF;

    private static Rectangle? TryGetTrimmedLetterboxRect(Bitmap bmp)
    {
        if (bmp.Width <= bmp.Height || bmp.Height < 90 || bmp.Width < 120)
            return null;

        double ratio = (double)bmp.Width / bmp.Height;
        if (ratio < 1.25 || ratio > 1.45)
            return null;

        int maxBar = (int)(bmp.Height * 0.16);
        int sampleStep = Math.Max(4, bmp.Width / 28);

        bool IsBlackRow(int y)
        {
            int dark = 0, total = 0;
            for (int x = 4; x < bmp.Width - 4; x += sampleStep)
            {
                Color c = bmp.GetPixel(x, y);
                total++;
                if (c.R <= 12 && c.G <= 12 && c.B <= 12) dark++;
            }
            return total > 0 && (double)dark / total >= 0.98;
        }

        int top = 0;
        while (top < maxBar && IsBlackRow(top)) top++;

        int bottom = 0;
        while (bottom < maxBar && IsBlackRow(bmp.Height - 1 - bottom)) bottom++;

        if (top < 6 || bottom < 6 || Math.Abs(top - bottom) > 4)
            return null;

        int croppedH = bmp.Height - top - bottom;
        if (croppedH <= bmp.Height / 2)
            return null;

        return new Rectangle(0, top, bmp.Width, croppedH);
    }

    private static (byte[] Bytes, string Mime) EncodeHighQualityArtwork(Bitmap bmp)
    {
        ImageCodecInfo? jpegCodec = ImageCodecInfo.GetImageEncoders()
            .FirstOrDefault(c => c.FormatID == ImageFormat.Jpeg.Guid);

        using var ms = new MemoryStream();
        if (jpegCodec != null)
        {
            using var encParams = new EncoderParameters(1);
            encParams.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 94L);
            bmp.Save(ms, jpegCodec, encParams);
            return (ms.ToArray(), "image/jpeg");
        }

        bmp.Save(ms, ImageFormat.Png);
        return (ms.ToArray(), "image/png");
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
        CancelPendingHdLookup();
        AttachSession(null);
        if (_manager != null)
        {
            try { _manager.CurrentSessionChanged -= OnCurrentSessionChanged; } catch { }
            _manager = null;
        }
    }
}
