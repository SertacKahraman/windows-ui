using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using SertachUI.Native;
using Interop.UIAutomationClient;

namespace SertachUI.Services;

internal sealed record MediaArtworkResolution(
    byte[]? ArtworkBytes,
    string? SiteHost,
    byte[]? SiteIconBytes);

/// <summary>
/// Resolves crisp HD artwork when Windows SMTC provides low-resolution or generic browser logo thumbnails.
/// Tier 1: Extracts active browser tab URL via UIAutomation -> resolves official YouTube, SoundCloud, Vimeo,
///         TikTok, Spotify Web, Dailymotion (via tiny JSON oEmbed), or Twitch live preview artwork.
/// Tier 2: Queries public iTunes (600x600) and Deezer (500x500) endpoints with strict title/artist verification.
/// If no artwork is found, the active site's small favicon is used instead.
/// </summary>
internal static partial class MediaArtworkResolver
{
    private const int UIA_ControlTypePropertyId = 30003;
    private const int UIA_EditControlTypeId = 50004;
    private const int UIA_ValuePatternId = 10002;

    private static readonly HttpClient Http = CreateHttpClient();
    private static readonly HttpClient FaviconHttp = CreateFaviconHttpClient();
    private const int MaxFaviconBytes = 32 * 1024;
    private static readonly object SiteIconCacheLock = new();
    private static readonly Dictionary<string, byte[]?> SiteIconCache = new(StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> TwitchReservedPaths = new(StringComparer.OrdinalIgnoreCase)
    {
        "directory", "videos", "downloads", "settings", "search", "subscriptions",
        "inventory", "drops", "wallet", "turbo", "prime", "jobs", "p", "popout", "moderator",
    };

    private static readonly HashSet<string> KickReservedPaths = new(StringComparer.OrdinalIgnoreCase)
    {
        "categories", "browse", "following", "search", "settings", "dashboard",
        "terms", "privacy", "community-guidelines", "transactions", "subscriptions", "video", "clips",
    };

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(4.5),
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("sertachUI/1.0 (+https://github.com/SertacKahraman/windows-ui)");
        return client;
    }

    private static HttpClient CreateFaviconHttpClient()
    {
        var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        {
            Timeout = TimeSpan.FromSeconds(4.5),
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("sertachUI/1.0");
        return client;
    }

    [GeneratedRegex(@"(?:youtube\.com/(?:watch\?(?:[^#]*&)?v=|shorts/|embed/|live/)|youtu\.be/)([A-Za-z0-9_-]{11})", RegexOptions.IgnoreCase)]
    private static partial Regex YouTubeVideoIdRegex();

    [GeneratedRegex(@"twitch\.tv/([a-z0-9_]{3,25})(?:[/?#]|$)", RegexOptions.IgnoreCase)]
    private static partial Regex TwitchChannelRegex();

    [GeneratedRegex(@"kick\.com/([a-z0-9_-]{2,32})(?:[/?#]|$)", RegexOptions.IgnoreCase)]
    private static partial Regex KickChannelRegex();

    [GeneratedRegex(@"\s*[\(\[](?:official\s*(?:music\s*)?(?:video|audio|lyric(?:s)?\s*video)?|lyrics?|audio|hd|4k|uhd|remastered(?:\s+\d+)?|explicit|clean|feat\.?[^)\]]*|ft\.?[^)\]]*|m/v|mv)[\)\]]", RegexOptions.IgnoreCase)]
    private static partial Regex NoiseParensRegex();

    [GeneratedRegex(@"\s*-\s*youtube\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex YouTubeSuffixRegex();

    [GeneratedRegex(@"^\(\d+\)\s*")]
    private static partial Regex LeadingCountPrefixRegex();

    public static bool IsBrowserSource(string? aumid)
    {
        if (string.IsNullOrWhiteSpace(aumid)) return false;
        string lower = aumid.ToLowerInvariant();
        return lower.Contains("chrome")
            || lower.Contains("msedge")
            || lower.Contains("edge")
            || lower.Contains("brave")
            || lower.Contains("opera")
            || lower.Contains("firefox")
            || lower.Contains("vivaldi");
    }

    public static async Task<MediaArtworkResolution> ResolveMediaArtworkAsync(
        string title,
        string artist,
        string? sourceAumid,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(title) || ct.IsCancellationRequested)
        {
            return new(null, null, null);
        }

        string? tabUrl = null;
        if (IsBrowserSource(sourceAumid))
        {
            tabUrl = await TryFindMatchingBrowserUrlAsync(title, ct);
            if (!string.IsNullOrWhiteSpace(tabUrl) && !ct.IsCancellationRequested)
            {
                byte[]? platformBytes = await ResolvePlatformUrlArtworkAsync(tabUrl, ct);
                if (platformBytes != null)
                {
                    return new(platformBytes, null, null);
                }
            }
        }

        if (ct.IsCancellationRequested) return new(null, null, null);

        // Tier 2: Strict iTunes (600x600) or Deezer (500x500) cover match for music tracks
        byte[]? musicCover = await QueryPublicMusicCoverAsync(title, artist, ct);
        if (musicCover != null)
        {
            return new(musicCover, null, null);
        }

        if (!ct.IsCancellationRequested && !string.IsNullOrWhiteSpace(tabUrl))
        {
            return await ResolveSiteIconAsync(tabUrl, ct);
        }

        return new(null, null, null);
    }

    private static async Task<MediaArtworkResolution> ResolveSiteIconAsync(string tabUrl, CancellationToken ct)
    {
        if (!Uri.TryCreate(tabUrl, UriKind.Absolute, out Uri? uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || Uri.CheckHostName(uri.Host) != UriHostNameType.Dns
            || !uri.Host.Contains('.'))
        {
            return new(null, null, null);
        }

        string host = uri.IdnHost.ToLowerInvariant();
        if (host.EndsWith(".localhost", StringComparison.Ordinal)
            || host.EndsWith(".local", StringComparison.Ordinal)
            || host.EndsWith(".internal", StringComparison.Ordinal)
            || host.EndsWith(".test", StringComparison.Ordinal)
            || host.EndsWith(".invalid", StringComparison.Ordinal)
            || host.EndsWith(".lan", StringComparison.Ordinal)
            || host.EndsWith(".onion", StringComparison.Ordinal)
            || host.EndsWith(".home.arpa", StringComparison.Ordinal))
        {
            return new(null, null, null);
        }

        lock (SiteIconCacheLock)
        {
            if (SiteIconCache.TryGetValue(host, out byte[]? cached))
            {
                return new(null, host, cached);
            }
        }

        byte[]? iconBytes = null;
        try
        {
            if (await IsPublicHostAsync(host, ct))
            {
                string faviconUrl = $"{uri.GetLeftPart(UriPartial.Authority).TrimEnd('/')}/favicon.ico";
                using HttpResponseMessage response = await FaviconHttp.GetAsync(
                    faviconUrl,
                    HttpCompletionOption.ResponseHeadersRead,
                    ct);
                if (response.IsSuccessStatusCode
                    && (response.Content.Headers.ContentLength is null
                        || response.Content.Headers.ContentLength <= MaxFaviconBytes))
                {
                    await using Stream stream = await response.Content.ReadAsStreamAsync(ct);
                    using var buffer = new MemoryStream();
                    byte[] chunk = new byte[4096];
                    int read;
                    while ((read = await stream.ReadAsync(chunk.AsMemory(), ct)) > 0)
                    {
                        if (buffer.Length + read > MaxFaviconBytes)
                        {
                            buffer.SetLength(0);
                            break;
                        }
                        buffer.Write(chunk, 0, read);
                    }

                    byte[] candidate = buffer.ToArray();
                    if (IsSupportedFavicon(candidate))
                    {
                        iconBytes = candidate;
                    }
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return new(null, host, null);
        }
        catch
        {
            // Missing or unavailable favicons are a normal glass-only fallback.
        }

        lock (SiteIconCacheLock)
        {
            if (SiteIconCache.Count >= 128)
            {
                SiteIconCache.Remove(SiteIconCache.Keys.First());
            }
            SiteIconCache[host] = iconBytes;
        }

        return new(null, host, iconBytes);
    }

    private static async Task<bool> IsPublicHostAsync(string host, CancellationToken ct)
    {
        try
        {
            IPAddress[] addresses = await Dns.GetHostAddressesAsync(host, ct);
            return addresses.Length > 0 && addresses.All(IsPublicAddress);
        }
        catch
        {
            return false;
        }
    }

    private static bool IsPublicAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        byte[] bytes = address.GetAddressBytes();
        if (address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
        {
            int a = bytes[0];
            int b = bytes[1];
            return a != 0
                && a != 10
                && a != 127
                && a < 224
                && !(a == 169 && b == 254)
                && !(a == 172 && b >= 16 && b <= 31)
                && !(a == 192 && (b == 0 || b == 168))
                && !(a == 198 && (b == 18 || b == 19 || b == 51))
                && !(a == 203 && b == 0)
                && !(a == 100 && b >= 64 && b <= 127);
        }

        return address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6
            && (bytes[0] & 0xE0) == 0x20
            && !(bytes[0] == 0x20 && bytes[1] == 0x01 && bytes[2] == 0x0D && bytes[3] == 0xB8);
    }

    private static bool IsSupportedFavicon(byte[] bytes)
    {
        if (bytes.Length < 6) return false;

        bool isIco = bytes[0] == 0 && bytes[1] == 0 && bytes[2] == 1 && bytes[3] == 0;
        bool isPng = bytes.Length >= 8
            && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47
            && bytes[4] == 0x0D && bytes[5] == 0x0A && bytes[6] == 0x1A && bytes[7] == 0x0A;
        bool isJpeg = bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[^2] == 0xFF && bytes[^1] == 0xD9;
        bool isGif = bytes[0] == 'G' && bytes[1] == 'I' && bytes[2] == 'F';
        bool isWebP = bytes.Length >= 12
            && bytes[0] == 'R' && bytes[1] == 'I' && bytes[2] == 'F' && bytes[3] == 'F'
            && bytes[8] == 'W' && bytes[9] == 'E' && bytes[10] == 'B' && bytes[11] == 'P';

        return isIco || isPng || isJpeg || isGif || isWebP;
    }

    private static Task<string?> TryFindMatchingBrowserUrlAsync(string title, CancellationToken ct)
    {
        return Task.Run(() =>
        {
            if (ct.IsCancellationRequested) return null;

            string cleanTitle = LeadingCountPrefixRegex().Replace(
                YouTubeSuffixRegex().Replace(title.Trim(), string.Empty).Trim(),
                string.Empty).Trim();
            if (cleanTitle.Length < 4) return null;

            string foldedNeedle = FoldToAscii(cleanTitle.Length > 24 ? cleanTitle[..24] : cleanTitle);
            var candidateHwnds = new List<(IntPtr Hwnd, int Priority)>();

            Win32Native.EnumWindows((hwnd, _) =>
            {
                if (!Win32Native.IsWindowVisible(hwnd)) return true;
                int len = Win32Native.GetWindowTextLength(hwnd);
                if (len <= 0 || len > 512) return true;

                var sb = new StringBuilder(len + 1);
                Win32Native.GetWindowText(hwnd, sb, sb.Capacity);
                string winTitle = sb.ToString();
                if (string.IsNullOrWhiteSpace(winTitle)) return true;

                string foldedWinTitle = FoldToAscii(winTitle);
                bool matchesTitle = foldedWinTitle.Contains(foldedNeedle, StringComparison.Ordinal);
                if (!matchesTitle && foldedNeedle.Length > 14)
                {
                    matchesTitle = foldedWinTitle.Contains(foldedNeedle[..14], StringComparison.Ordinal);
                }
                if (!matchesTitle) return true;

                int prio = 0;
                if (foldedWinTitle.Contains("youtube", StringComparison.Ordinal)
                    || foldedWinTitle.Contains("kick", StringComparison.Ordinal))
                {
                    prio = 3;
                }
                else if (foldedWinTitle.Contains("chrome", StringComparison.Ordinal)
                    || foldedWinTitle.Contains("edge", StringComparison.Ordinal)
                    || foldedWinTitle.Contains("brave", StringComparison.Ordinal)
                    || foldedWinTitle.Contains("opera", StringComparison.Ordinal)
                    || foldedWinTitle.Contains("firefox", StringComparison.Ordinal)
                    || foldedWinTitle.Contains("vivaldi", StringComparison.Ordinal))
                {
                    prio = 2;
                }

                if (prio > 0)
                {
                    candidateHwnds.Add((hwnd, prio));
                }
                return true;
            }, IntPtr.Zero);

            if (candidateHwnds.Count == 0) return null;

            candidateHwnds.Sort((a, b) => b.Priority.CompareTo(a.Priority));

            try
            {
                var uia = new CUIAutomation();
                var editCond = uia.CreatePropertyCondition(UIA_ControlTypePropertyId, UIA_EditControlTypeId);

                foreach (var (hwnd, _) in candidateHwnds)
                {
                    if (ct.IsCancellationRequested) return null;
                    IUIAutomationElement? root = uia.ElementFromHandle(hwnd);
                    if (root == null) continue;

                    IUIAutomationElementArray? edits = root.FindAll(TreeScope.TreeScope_Descendants, editCond);
                    if (edits == null) continue;

                    int count = edits.Length;
                    for (int i = 0; i < count; i++)
                    {
                        var editEl = edits.GetElement(i);
                        if (editEl == null) continue;

                        if (editEl.GetCurrentPattern(UIA_ValuePatternId) is IUIAutomationValuePattern valPat)
                        {
                            string rawUrl = (valPat.CurrentValue ?? string.Empty).Trim();
                            if (string.IsNullOrWhiteSpace(rawUrl)
                                || rawUrl.Contains(' ')
                                || !rawUrl.Contains('.'))
                            {
                                continue;
                            }

                            return rawUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                                || rawUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                                ? rawUrl
                                : $"https://{rawUrl}";
                        }
                    }
                }
            }
            catch
            {
                // Ignore transient UIAutomation COM errors on closing/switching browser tabs
            }

            return null;
        }, ct);
    }

    private static async Task<byte[]?> ResolvePlatformUrlArtworkAsync(string url, CancellationToken ct)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)) return null;
        string host = uri.Host.ToLowerInvariant();
        string escapedUrl = Uri.EscapeDataString(url);

        // 1. YouTube / YouTube Music
        if (host.Contains("youtube.com") || host.Contains("youtu.be"))
        {
            Match m = YouTubeVideoIdRegex().Match(url);
            if (m.Success && m.Groups.Count > 1)
            {
                string videoId = m.Groups[1].Value;
                ShellLogger.Info($"MediaArtworkResolver: matched YouTube videoId='{videoId}' from browser UIA");
                return await DownloadYouTubeHdThumbnailAsync(videoId, ct);
            }
            return null;
        }

        // 2. Tiny JSON oEmbed endpoints (~1-2 KB) for popular media platforms
        string? oEmbedEndpoint = null;
        string? platformTag = null;

        if (host.Contains("soundcloud.com"))
        {
            platformTag = "SoundCloud";
            oEmbedEndpoint = $"https://soundcloud.com/oembed?format=json&url={escapedUrl}";
        }
        else if (host.Contains("vimeo.com"))
        {
            platformTag = "Vimeo";
            oEmbedEndpoint = $"https://vimeo.com/api/oembed.json?url={escapedUrl}";
        }
        else if (host.Contains("tiktok.com"))
        {
            platformTag = "TikTok";
            oEmbedEndpoint = $"https://www.tiktok.com/oembed?url={escapedUrl}";
        }
        else if (host == "open.spotify.com")
        {
            platformTag = "Spotify Web";
            oEmbedEndpoint = $"https://open.spotify.com/oembed?url={escapedUrl}";
        }
        else if (host.Contains("dailymotion.com") || host == "dai.ly")
        {
            platformTag = "Dailymotion";
            oEmbedEndpoint = $"https://www.dailymotion.com/services/oembed?format=json&url={escapedUrl}";
        }

        if (oEmbedEndpoint != null)
        {
            byte[]? oembedImg = await QueryOEmbedThumbnailAsync(oEmbedEndpoint, platformTag!, ct);
            if (oembedImg != null) return oembedImg;
        }

        // 3. Twitch Live channel preview image
        if (host.Contains("twitch.tv"))
        {
            Match tm = TwitchChannelRegex().Match(url);
            if (tm.Success && tm.Groups.Count > 1)
            {
                string channel = tm.Groups[1].Value.ToLowerInvariant();
                if (!TwitchReservedPaths.Contains(channel))
                {
                    string previewUrl = $"https://static-cdn.jtvnw.net/previews-ttv/live_user_{channel}-640x360.jpg";
                    byte[]? twitchImg = await TryDownloadImageAsync(previewUrl, minBytes: 4000, ct);
                    if (twitchImg != null)
                    {
                        ShellLogger.Info($"MediaArtworkResolver: resolved Twitch live preview for '{channel}'");
                        return twitchImg;
                    }
                }
            }
        }

        // 4. Kick channel livestream / profile / banner artwork (decoded natively via WIC WebP)
        if (host.Contains("kick.com"))
        {
            Match km = KickChannelRegex().Match(url);
            if (km.Success && km.Groups.Count > 1)
            {
                string slug = km.Groups[1].Value;
                if (!KickReservedPaths.Contains(slug))
                {
                    byte[]? kickImg = await QueryKickChannelArtworkAsync(slug, ct);
                    if (kickImg != null) return kickImg;
                }
            }
        }

        return null;
    }

    private static async Task<byte[]?> QueryKickChannelArtworkAsync(string slug, CancellationToken ct)
    {
        try
        {
            string apiUrl = $"https://kick.com/api/v2/channels/{Uri.EscapeDataString(slug)}";
            using HttpResponseMessage res = await Http.GetAsync(apiUrl, ct);
            if (!res.IsSuccessStatusCode) return null;

            await using var stream = await res.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            JsonElement root = doc.RootElement;

            var candidateUrls = new List<string>(4);
            if (root.TryGetProperty("livestream", out JsonElement ls) && ls.ValueKind == JsonValueKind.Object)
            {
                if (ls.TryGetProperty("thumbnail", out JsonElement th))
                {
                    if (th.ValueKind == JsonValueKind.Object)
                    {
                        if (th.TryGetProperty("url", out JsonElement tu) && tu.ValueKind == JsonValueKind.String)
                        {
                            string? u = tu.GetString();
                            if (!string.IsNullOrWhiteSpace(u)) candidateUrls.Add(u);
                        }
                        if (th.TryGetProperty("src", out JsonElement ts) && ts.ValueKind == JsonValueKind.String)
                        {
                            string? u = ts.GetString();
                            if (!string.IsNullOrWhiteSpace(u)) candidateUrls.Add(u);
                        }
                    }
                    else if (th.ValueKind == JsonValueKind.String)
                    {
                        string? u = th.GetString();
                        if (!string.IsNullOrWhiteSpace(u)) candidateUrls.Add(u);
                    }
                }
            }

            if (root.TryGetProperty("user", out JsonElement usr)
                && usr.ValueKind == JsonValueKind.Object
                && usr.TryGetProperty("profile_pic", out JsonElement pp)
                && pp.ValueKind == JsonValueKind.String)
            {
                string? u = pp.GetString();
                if (!string.IsNullOrWhiteSpace(u)) candidateUrls.Add(u);
            }

            if (root.TryGetProperty("banner_image", out JsonElement bi)
                && bi.ValueKind == JsonValueKind.Object
                && bi.TryGetProperty("url", out JsonElement bu)
                && bu.ValueKind == JsonValueKind.String)
            {
                string? u = bu.GetString();
                if (!string.IsNullOrWhiteSpace(u)) candidateUrls.Add(u);
            }

            if (root.TryGetProperty("offline_banner_image", out JsonElement ob)
                && ob.ValueKind == JsonValueKind.Object
                && ob.TryGetProperty("src", out JsonElement ou)
                && ou.ValueKind == JsonValueKind.String)
            {
                string? u = ou.GetString();
                if (!string.IsNullOrWhiteSpace(u)) candidateUrls.Add(u);
            }

            foreach (string imgUrl in candidateUrls)
            {
                if (ct.IsCancellationRequested) return null;
                byte[]? bytes = await TryDownloadImageAsync(imgUrl, minBytes: 2500, ct);
                if (bytes != null)
                {
                    ShellLogger.Info($"MediaArtworkResolver: resolved Kick cover for '{slug}'");
                    return bytes;
                }
            }
        }
        catch
        {
            // Keep clean glass fallback on transient API errors
        }

        return null;
    }

    private static async Task<byte[]?> QueryOEmbedThumbnailAsync(
        string oEmbedUrl,
        string platformTag,
        CancellationToken ct)
    {
        try
        {
            using HttpResponseMessage res = await Http.GetAsync(oEmbedUrl, ct);
            if (!res.IsSuccessStatusCode) return null;

            await using var stream = await res.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            if (!doc.RootElement.TryGetProperty("thumbnail_url", out JsonElement thumbEl)) return null;

            string? thumbUrl = thumbEl.GetString();
            if (string.IsNullOrWhiteSpace(thumbUrl)) return null;

            if (thumbUrl.StartsWith("//", StringComparison.Ordinal))
            {
                thumbUrl = $"https:{thumbUrl}";
            }

            byte[]? img = await TryDownloadImageAsync(thumbUrl, minBytes: 3500, ct);
            if (img != null)
            {
                ShellLogger.Info($"MediaArtworkResolver: resolved {platformTag} oEmbed cover");
            }
            return img;
        }
        catch
        {
            return null;
        }
    }

    private static async Task<byte[]?> DownloadYouTubeHdThumbnailAsync(string videoId, CancellationToken ct)
    {
        string[] variants =
        [
            $"https://i.ytimg.com/vi/{videoId}/maxresdefault.jpg",
            $"https://i.ytimg.com/vi/{videoId}/sddefault.jpg",
            $"https://i.ytimg.com/vi/{videoId}/hqdefault.jpg",
        ];

        foreach (string url in variants)
        {
            if (ct.IsCancellationRequested) return null;
            byte[]? bytes = await TryDownloadImageAsync(url, minBytes: 4500, ct);
            if (bytes != null) return bytes;
        }
        return null;
    }

    private static async Task<byte[]?> QueryPublicMusicCoverAsync(
        string rawTitle,
        string rawArtist,
        CancellationToken ct)
    {
        var (trackQuery, artistQuery) = ParseMusicQuery(rawTitle, rawArtist);
        if (string.IsNullOrWhiteSpace(trackQuery) || trackQuery.Length < 2) return null;

        string term = string.IsNullOrWhiteSpace(artistQuery)
            ? trackQuery
            : $"{artistQuery} {trackQuery}";

        // 1. iTunes Search API (600x600 artwork; prefer kind == "song" music cover first)
        try
        {
            string url = $"https://itunes.apple.com/search?term={Uri.EscapeDataString(term)}&media=music&limit=6";
            using HttpResponseMessage res = await Http.GetAsync(url, ct);
            if (res.IsSuccessStatusCode)
            {
                await using var stream = await res.Content.ReadAsStreamAsync(ct);
                using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
                if (doc.RootElement.TryGetProperty("results", out JsonElement results)
                    && results.ValueKind == JsonValueKind.Array)
                {
                    string? fallbackArt100 = null;
                    foreach (JsonElement item in results.EnumerateArray())
                    {
                        string candidateTrack = item.TryGetProperty("trackName", out var tn) ? tn.GetString() ?? "" : "";
                        string candidateArtist = item.TryGetProperty("artistName", out var an) ? an.GetString() ?? "" : "";
                        string kind = item.TryGetProperty("kind", out var kn) ? kn.GetString() ?? "" : "";
                        string art100 = item.TryGetProperty("artworkUrl100", out var au) ? au.GetString() ?? "" : "";
                        if (string.IsNullOrWhiteSpace(art100)) continue;

                        if (IsStrictMusicMatch(trackQuery, artistQuery, candidateTrack, candidateArtist))
                        {
                            if (string.Equals(kind, "song", StringComparison.OrdinalIgnoreCase))
                            {
                                string art600 = art100.Replace("100x100bb", "600x600bb", StringComparison.OrdinalIgnoreCase);
                                byte[]? img = await TryDownloadImageAsync(art600, minBytes: 4000, ct);
                                if (img != null)
                                {
                                    ShellLogger.Info($"MediaArtworkResolver: resolved iTunes song HD cover for '{artistQuery} - {trackQuery}'");
                                    return img;
                                }
                            }
                            fallbackArt100 ??= art100;
                        }
                    }

                    if (!string.IsNullOrWhiteSpace(fallbackArt100))
                    {
                        string art600 = fallbackArt100.Replace("100x100bb", "600x600bb", StringComparison.OrdinalIgnoreCase);
                        byte[]? img = await TryDownloadImageAsync(art600, minBytes: 4000, ct);
                        if (img != null)
                        {
                            ShellLogger.Info($"MediaArtworkResolver: resolved iTunes HD cover for '{artistQuery} - {trackQuery}'");
                            return img;
                        }
                    }
                }
            }
        }
        catch
        {
            // Fallback to Deezer on transient errors
        }

        if (ct.IsCancellationRequested) return null;

        // 2. Deezer Search API (500x500 cover_big)
        try
        {
            string url = $"https://api.deezer.com/search?q={Uri.EscapeDataString(term)}&limit=5";
            using HttpResponseMessage res = await Http.GetAsync(url, ct);
            if (res.IsSuccessStatusCode)
            {
                await using var stream = await res.Content.ReadAsStreamAsync(ct);
                using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
                if (doc.RootElement.TryGetProperty("data", out JsonElement data)
                    && data.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement item in data.EnumerateArray())
                    {
                        string candidateTrack = item.TryGetProperty("title", out var tn) ? tn.GetString() ?? "" : "";
                        string candidateArtist = item.TryGetProperty("artist", out var ar)
                            && ar.TryGetProperty("name", out var an)
                            ? an.GetString() ?? ""
                            : "";
                        string coverBig = item.TryGetProperty("album", out var al)
                            && al.TryGetProperty("cover_big", out var cb)
                            ? cb.GetString() ?? ""
                            : "";
                        if (string.IsNullOrWhiteSpace(coverBig)) continue;

                        if (IsStrictMusicMatch(trackQuery, artistQuery, candidateTrack, candidateArtist))
                        {
                            byte[]? img = await TryDownloadImageAsync(coverBig, minBytes: 4000, ct);
                            if (img != null)
                            {
                                ShellLogger.Info($"MediaArtworkResolver: resolved Deezer HD cover for '{artistQuery} - {trackQuery}'");
                                return img;
                            }
                        }
                    }
                }
            }
        }
        catch
        {
            // No HD match available
        }

        return null;
    }

    private static (string Track, string Artist) ParseMusicQuery(string rawTitle, string rawArtist)
    {
        string title = LeadingCountPrefixRegex().Replace(
            YouTubeSuffixRegex().Replace(rawTitle.Trim(), string.Empty),
            string.Empty);
        title = NoiseParensRegex().Replace(title, string.Empty).Trim();

        string artist = rawArtist.Trim();
        if (IsGenericChannelName(artist))
        {
            artist = string.Empty;
        }
        else
        {
            artist = Regex.Replace(artist, @"\s*-\s*Topic\s*$", string.Empty, RegexOptions.IgnoreCase)
                .Replace("VEVO", string.Empty, StringComparison.OrdinalIgnoreCase)
                .Trim();
        }

        int dashIdx = title.IndexOf(" - ", StringComparison.Ordinal);
        if (dashIdx > 1 && dashIdx < title.Length - 3 && string.IsNullOrWhiteSpace(artist))
        {
            string left = title[..dashIdx].Trim();
            string right = title[(dashIdx + 3)..].Trim();
            if (left.Length >= 2 && right.Length >= 2)
            {
                artist = left;
                title = right;
            }
        }

        return (title, artist);
    }

    private static bool IsGenericChannelName(string artist)
    {
        if (string.IsNullOrWhiteSpace(artist)) return true;
        string lower = artist.ToLowerInvariant();
        return lower is "youtube" or "chrome" or "edge" or "google chrome" or "microsoft edge" or "medya" or "media";
    }

    private static bool IsStrictMusicMatch(
        string queryTrack,
        string queryArtist,
        string candTrack,
        string candArtist)
    {
        var qt = Tokenize(queryTrack);
        var ct = Tokenize(candTrack);
        if (qt.Count == 0 || ct.Count == 0) return false;

        int trackHits = qt.Count(tok => ct.Contains(tok));
        double trackRatio = (double)trackHits / qt.Count;
        if (trackHits == 0 || trackRatio < 0.70) return false;

        if (!string.IsNullOrWhiteSpace(queryArtist))
        {
            var qa = Tokenize(queryArtist);
            var ca = Tokenize(candArtist);
            if (qa.Count > 0 && ca.Count > 0)
            {
                int artistHits = qa.Count(tok => ca.Contains(tok));
                if (artistHits == 0) return false;
            }
        }
        else
        {
            if (qt.Count < 2 || trackRatio < 0.85) return false;
        }

        return true;
    }

    private static string FoldToAscii(string text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;

        var mapped = new StringBuilder(text.Length);
        foreach (char ch in text)
        {
            switch (ch)
            {
                case 'ı':
                case 'İ':
                case 'I':
                    mapped.Append('i');
                    break;
                case 'ş':
                case 'Ş':
                    mapped.Append('s');
                    break;
                case 'ğ':
                case 'Ğ':
                    mapped.Append('g');
                    break;
                case 'ü':
                case 'Ü':
                    mapped.Append('u');
                    break;
                case 'ö':
                case 'Ö':
                    mapped.Append('o');
                    break;
                case 'ç':
                case 'Ç':
                    mapped.Append('c');
                    break;
                default:
                    mapped.Append(char.ToLowerInvariant(ch));
                    break;
            }
        }

        string decomposed = mapped.ToString().Normalize(NormalizationForm.FormD);
        var clean = new StringBuilder(decomposed.Length);
        foreach (char ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
            {
                clean.Append(ch);
            }
        }
        return clean.ToString();
    }

    private static HashSet<string> Tokenize(string text)
    {
        string folded = FoldToAscii(text);
        var set = new HashSet<string>(StringComparer.Ordinal);
        var sb = new StringBuilder();
        foreach (char ch in folded)
        {
            if (char.IsLetterOrDigit(ch))
            {
                sb.Append(ch);
            }
            else if (sb.Length > 0)
            {
                string tok = sb.ToString();
                if (tok.Length >= 2) set.Add(tok);
                sb.Clear();
            }
        }
        if (sb.Length >= 2) set.Add(sb.ToString());
        return set;
    }

    private static async Task<byte[]?> TryDownloadImageAsync(string url, int minBytes, CancellationToken ct)
    {
        try
        {
            using HttpResponseMessage res = await Http.GetAsync(url, ct);
            if (!res.IsSuccessStatusCode) return null;
            byte[] bytes = await res.Content.ReadAsByteArrayAsync(ct);
            return bytes.Length >= minBytes ? bytes : null;
        }
        catch
        {
            return null;
        }
    }
}
