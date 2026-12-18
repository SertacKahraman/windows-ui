using System.Collections.Concurrent;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Xml.Linq;
using SertachUI.Native;

namespace SertachUI.Services;

internal sealed record ExtractedIconInfo(
    string? DataUrl,
    string AccentHex,
    bool IsFullBleed,
    bool IsLightMono);

/// <summary>
/// Extracts crisp 64px icons from .exe / UWP Appx packages / HWNDs, trims stray transparent padding,
/// and analyzes pixel color & coverage so every real Windows app renders as a solid Sertach UI squircle tile.
/// </summary>
internal sealed class IconExtractor
{
    private const int MaxCacheEntries = 128;
    private static readonly ExtractedIconInfo EmptyIcon = new(null, "#3B82F6", false, false);
    private readonly ConcurrentDictionary<string, ExtractedIconInfo> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentQueue<string> _cacheOrder = new();

    public ExtractedIconInfo GetIconInfo(IntPtr hwnd, string? exePath)
    {
        string cacheKey = !string.IsNullOrWhiteSpace(exePath)
            ? exePath
            : $"hwnd:{hwnd}";

        if (_cache.TryGetValue(cacheKey, out var cached))
        {
            return cached;
        }

        using Bitmap? rawBitmap = ExtractBestBitmap(hwnd, exePath);
        ExtractedIconInfo result = rawBitmap != null ? ProcessBitmap(rawBitmap) : EmptyIcon;

        if (!string.IsNullOrWhiteSpace(exePath))
        {
            CacheIcon(cacheKey, result);
        }

        return result;
    }

    public ExtractedIconInfo GetIconInfoForFile(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return EmptyIcon;
        return GetIconInfo(IntPtr.Zero, filePath);
    }

    /// <summary>
    /// Extracts Windows's crisp native Shell icon (SHIL_JUMBO 256px / SHIL_EXTRALARGE 48px)
    /// for any folder, file type (PDF, DOCX, ZIP, etc.), executable, or shell shortcut — without shortcut arrows.
    /// </summary>
    public string? GetShellIconDataUrl(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        string key = $"shell:{path}";
        if (_cache.TryGetValue(key, out var cached)) return cached.DataUrl;

        IntPtr res = Win32Native.SHGetFileInfo(
            path,
            0,
            out var shfi,
            (uint)Marshal.SizeOf<Win32Native.SHFILEINFO>(),
            Win32Native.SHGFI_SYSICONINDEX);

        string? dataUrl = res != IntPtr.Zero ? ExtractDataUrlBySysIconIndex(shfi.iIcon) : null;
        if (dataUrl == null)
        {
            dataUrl = GetIconInfoForFile(path).DataUrl;
        }

        CacheIcon(key, new ExtractedIconInfo(dataUrl, "#3B82F6", false, false));
        return dataUrl;
    }

    private void CacheIcon(string key, ExtractedIconInfo icon)
    {
        if (_cache.TryAdd(key, icon))
        {
            _cacheOrder.Enqueue(key);
        }

        while (_cache.Count > MaxCacheEntries && _cacheOrder.TryDequeue(out string? oldestKey))
        {
            _cache.TryRemove(oldestKey, out _);
        }
    }

    /// <summary>
    /// Extracts Windows's live Recycle Bin shell icon (automatically matches Empty vs Full state).
    /// </summary>
    public string? GetRecycleBinIconDataUrl()
    {
        IntPtr pidl = IntPtr.Zero;
        try
        {
            Guid rfid = Win32Native.FOLDERID_RecycleBinFolder;
            if (Win32Native.SHGetKnownFolderIDList(ref rfid, 0, IntPtr.Zero, out pidl) != 0 || pidl == IntPtr.Zero)
            {
                return null;
            }

            IntPtr res = Win32Native.SHGetFileInfo(
                pidl,
                0,
                out var shfi,
                (uint)Marshal.SizeOf<Win32Native.SHFILEINFO>(),
                Win32Native.SHGFI_PIDL | Win32Native.SHGFI_SYSICONINDEX);

            return res != IntPtr.Zero ? ExtractDataUrlBySysIconIndex(shfi.iIcon) : null;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (pidl != IntPtr.Zero) Win32Native.CoTaskMemFree(pidl);
        }
    }

    private static string? ExtractDataUrlBySysIconIndex(int iconIndex)
    {
        try
        {
            // Try 256px SHIL_JUMBO first; if it's a small legacy 32px icon sitting in top-left of 256px canvas,
            // fall back cleanly to 48px SHIL_EXTRALARGE for razor-sharp output.
            using Bitmap? jumbo = TryGetBitmapFromImageList(Win32Native.SHIL_JUMBO, iconIndex);
            if (jumbo != null && HasLargeOpaqueContent(jumbo, minExtent: 64))
            {
                return NormalizeToSquarePngDataUrl(jumbo, 96);
            }

            using Bitmap? extraLarge = TryGetBitmapFromImageList(Win32Native.SHIL_EXTRALARGE, iconIndex);
            if (extraLarge != null)
            {
                return NormalizeToSquarePngDataUrl(extraLarge, 96);
            }
        }
        catch
        {
            // Ignore shell image list failure
        }
        return null;
    }

    private static Bitmap? TryGetBitmapFromImageList(int shilType, int iconIndex)
    {
        Guid iid = typeof(Win32Native.IImageList).GUID;
        if (Win32Native.SHGetImageList(shilType, ref iid, out var imageList) != 0 || imageList == null)
        {
            return null;
        }

        IntPtr hIcon = IntPtr.Zero;
        try
        {
            if (imageList.GetIcon(iconIndex, Win32Native.ILD_TRANSPARENT, out hIcon) != 0 || hIcon == IntPtr.Zero)
            {
                return null;
            }

            using var icon = Icon.FromHandle(hIcon);
            return icon.ToBitmap();
        }
        finally
        {
            if (hIcon != IntPtr.Zero) Win32Native.DestroyIcon(hIcon);
            if (Marshal.IsComObject(imageList)) Marshal.ReleaseComObject(imageList);
        }
    }

    private static bool HasLargeOpaqueContent(Bitmap bmp, int minExtent)
    {
        int maxX = 0, maxY = 0;
        int step = Math.Max(2, bmp.Width / 48);
        for (int y = 0; y < bmp.Height; y += step)
        {
            for (int x = 0; x < bmp.Width; x += step)
            {
                if (bmp.GetPixel(x, y).A >= 24)
                {
                    if (x > maxX) maxX = x;
                    if (y > maxY) maxY = y;
                }
            }
        }
        return maxX >= minExtent && maxY >= minExtent;
    }

    private static string NormalizeToSquarePngDataUrl(Bitmap source, int outputSize)
    {
        int w = source.Width;
        int h = source.Height;
        int minX = w, minY = h, maxX = -1, maxY = -1;

        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                if (source.GetPixel(x, y).A >= 16)
                {
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
            }
        }

        if (maxX < minX || maxY < minY)
        {
            minX = 0; minY = 0; maxX = w - 1; maxY = h - 1;
        }

        int cropW = maxX - minX + 1;
        int cropH = maxY - minY + 1;
        int side = Math.Max(cropW, cropH);

        using var normalized = new Bitmap(outputSize, outputSize, PixelFormat.Format32bppArgb);
        using (var gfx = Graphics.FromImage(normalized))
        {
            gfx.CompositingQuality = CompositingQuality.HighQuality;
            gfx.InterpolationMode = InterpolationMode.HighQualityBicubic;
            gfx.SmoothingMode = SmoothingMode.HighQuality;
            gfx.PixelOffsetMode = PixelOffsetMode.HighQuality;
            gfx.Clear(Color.Transparent);

            float drawW = outputSize * (float)cropW / side;
            float drawH = outputSize * (float)cropH / side;
            float destX = (outputSize - drawW) / 2f;
            float destY = (outputSize - drawH) / 2f;

            gfx.DrawImage(
                source,
                new RectangleF(destX, destY, drawW, drawH),
                new RectangleF(minX, minY, cropW, cropH),
                GraphicsUnit.Pixel);
        }

        using var ms = new MemoryStream();
        normalized.Save(ms, ImageFormat.Png);
        return $"data:image/png;base64,{Convert.ToBase64String(ms.ToArray())}";
    }

    private static Bitmap? ExtractBestBitmap(IntPtr hwnd, string? exePath)
    {
        // 1. UWP / Store AppxManifest high-res PNG logo
        if (!string.IsNullOrWhiteSpace(exePath))
        {
            Bitmap? appx = TryExtractAppxBitmap(exePath);
            if (appx != null) return appx;
        }

        // 2. High-resolution 64x64 native executable icon via PrivateExtractIcons
        if (!string.IsNullOrWhiteSpace(exePath) && File.Exists(exePath))
        {
            Bitmap? hiRes = TryExtractHighResFromFile(exePath, 64);
            if (hiRes != null) return hiRes;
        }

        // 3. Live HWND icon (WM_GETICON / GCLP_HICON)
        if (hwnd != IntPtr.Zero)
        {
            Bitmap? winBmp = TryExtractFromWindow(hwnd);
            if (winBmp != null) return winBmp;
        }

        // 4. Fallback SHGetFileInfo / ExtractAssociatedIcon
        if (!string.IsNullOrWhiteSpace(exePath) && File.Exists(exePath))
        {
            return TryExtractFallbackFromFile(exePath);
        }

        return null;
    }

    private static Bitmap? TryExtractHighResFromFile(string exePath, int size)
    {
        try
        {
            var icons = new IntPtr[1];
            var ids = new uint[1];
            uint count = Win32Native.PrivateExtractIcons(exePath, 0, size, size, icons, ids, 1, 0);
            if (count > 0 && icons[0] != IntPtr.Zero)
            {
                try
                {
                    using var icon = Icon.FromHandle(icons[0]);
                    return icon.ToBitmap();
                }
                finally
                {
                    Win32Native.DestroyIcon(icons[0]);
                }
            }
        }
        catch
        {
            // Fall through to secondary methods
        }
        return null;
    }

    private static Bitmap? TryExtractFromWindow(IntPtr hwnd)
    {
        IntPtr hIcon = IntPtr.Zero;

        Win32Native.SendMessageTimeout(
            hwnd,
            Win32Native.WM_GETICON,
            new IntPtr(Win32Native.ICON_BIG),
            IntPtr.Zero,
            Win32Native.SMTO_ABORTIFHUNG,
            120,
            out hIcon);

        if (hIcon == IntPtr.Zero)
        {
            Win32Native.SendMessageTimeout(
                hwnd,
                Win32Native.WM_GETICON,
                new IntPtr(Win32Native.ICON_SMALL2),
                IntPtr.Zero,
                Win32Native.SMTO_ABORTIFHUNG,
                120,
                out hIcon);
        }

        if (hIcon == IntPtr.Zero)
        {
            hIcon = Win32Native.GetClassLongPtr(hwnd, Win32Native.GCLP_HICON);
        }

        if (hIcon == IntPtr.Zero)
        {
            hIcon = Win32Native.GetClassLongPtr(hwnd, Win32Native.GCLP_HICONSM);
        }

        if (hIcon == IntPtr.Zero) return null;

        try
        {
            using var icon = Icon.FromHandle(hIcon);
            return icon.ToBitmap();
        }
        catch
        {
            return null;
        }
    }

    private static Bitmap? TryExtractFallbackFromFile(string exePath)
    {
        try
        {
            IntPtr res = Win32Native.SHGetFileInfo(
                exePath,
                0,
                out var shfi,
                (uint)Marshal.SizeOf<Win32Native.SHFILEINFO>(),
                Win32Native.SHGFI_ICON | Win32Native.SHGFI_LARGEICON);

            if (res != IntPtr.Zero && shfi.hIcon != IntPtr.Zero)
            {
                try
                {
                    using var icon = Icon.FromHandle(shfi.hIcon);
                    return icon.ToBitmap();
                }
                finally
                {
                    Win32Native.DestroyIcon(shfi.hIcon);
                }
            }

            using var fallback = Icon.ExtractAssociatedIcon(exePath);
            if (fallback != null)
            {
                return fallback.ToBitmap();
            }
        }
        catch
        {
            // Ignore
        }
        return null;
    }

    private static Bitmap? TryExtractAppxBitmap(string exePath)
    {
        try
        {
            string? dir = Path.GetDirectoryName(exePath);
            for (int depth = 0; depth < 3 && !string.IsNullOrEmpty(dir); depth++)
            {
                string manifestPath = Path.Combine(dir, "AppxManifest.xml");
                if (File.Exists(manifestPath))
                {
                    var doc = XDocument.Load(manifestPath);
                    var visualElements = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "VisualElements");
                    string? relLogo =
                        visualElements?.Attribute("Square44x44Logo")?.Value
                        ?? visualElements?.Attribute("Square150x150Logo")?.Value
                        ?? doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "Logo")?.Value;

                    if (string.IsNullOrWhiteSpace(relLogo)) return null;

                    string? resolved = ResolveQualifiedAssetPath(dir, relLogo);
                    if (resolved != null && File.Exists(resolved))
                    {
                        using var fs = File.OpenRead(resolved);
                        using var img = Image.FromStream(fs);
                        return new Bitmap(img);
                    }
                    return null;
                }
                dir = Directory.GetParent(dir)?.FullName;
            }
        }
        catch
        {
            // Ignore
        }
        return null;
    }

    private static ExtractedIconInfo ProcessBitmap(Bitmap source)
    {
        int w = source.Width;
        int h = source.Height;
        if (w <= 0 || h <= 0) return EmptyIcon;

        int minX = w, minY = h, maxX = -1, maxY = -1;
        int opaqueCount = 0;
        int totalPixels = w * h;

        double rSum = 0, gSum = 0, bSum = 0, weightSum = 0;
        double lumSum = 0, satSum = 0;

        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                Color px = source.GetPixel(x, y);
                if (px.A < 24) continue;

                opaqueCount++;
                if (x < minX) minX = x;
                if (x > maxX) maxX = x;
                if (y < minY) minY = y;
                if (y > maxY) maxY = y;

                double r = px.R / 255.0;
                double g = px.G / 255.0;
                double b = px.B / 255.0;
                double max = Math.Max(r, Math.Max(g, b));
                double min = Math.Min(r, Math.Min(g, b));
                double sat = max > 0.001 ? (max - min) / max : 0;
                double lum = 0.2126 * r + 0.7152 * g + 0.0722 * b;

                lumSum += lum;
                satSum += sat;

                // Weight vibrant non-white/non-black pixels strongly for accent hue
                double colorWeight = sat * sat * (1.0 - Math.Abs(lum - 0.52) * 1.15);
                if (colorWeight > 0.04)
                {
                    rSum += px.R * colorWeight;
                    gSum += px.G * colorWeight;
                    bSum += px.B * colorWeight;
                    weightSum += colorWeight;
                }
            }
        }

        if (opaqueCount == 0 || maxX < minX || maxY < minY)
        {
            return EmptyIcon;
        }

        // Check if corners are opaque & high coverage -> already a solid full-bleed square tile
        int pad = Math.Max(1, Math.Min(w, h) / 10);
        int opaqueCorners = 0;
        if (source.GetPixel(pad, pad).A >= 200) opaqueCorners++;
        if (source.GetPixel(w - 1 - pad, pad).A >= 200) opaqueCorners++;
        if (source.GetPixel(pad, h - 1 - pad).A >= 200) opaqueCorners++;
        if (source.GetPixel(w - 1 - pad, h - 1 - pad).A >= 200) opaqueCorners++;

        double coverage = (double)opaqueCount / totalPixels;
        bool isFullBleed = opaqueCorners >= 3 && coverage >= 0.80;

        double avgLum = lumSum / opaqueCount;
        double avgSat = satSum / opaqueCount;
        bool isLightMono = !isFullBleed && avgLum > 0.78 && avgSat < 0.22;

        string accentHex = "#3B82F6";
        if (weightSum > 0.5)
        {
            int ar = Math.Clamp((int)Math.Round(rSum / weightSum), 0, 255);
            int ag = Math.Clamp((int)Math.Round(gSum / weightSum), 0, 255);
            int ab = Math.Clamp((int)Math.Round(bSum / weightSum), 0, 255);
            accentHex = $"#{ar:X2}{ag:X2}{ab:X2}";
        }

        // Trim excessive transparent margins and normalize to crisp 64x64 square so icons align uniformly
        int cropW = maxX - minX + 1;
        int cropH = maxY - minY + 1;
        int side = Math.Max(cropW, cropH);

        using var normalized = new Bitmap(64, 64, PixelFormat.Format32bppArgb);
        using (var gfx = Graphics.FromImage(normalized))
        {
            gfx.CompositingQuality = CompositingQuality.HighQuality;
            gfx.InterpolationMode = InterpolationMode.HighQualityBicubic;
            gfx.SmoothingMode = SmoothingMode.HighQuality;
            gfx.PixelOffsetMode = PixelOffsetMode.HighQuality;
            gfx.Clear(Color.Transparent);

            float drawW = 64f * cropW / side;
            float drawH = 64f * cropH / side;
            float destX = (64f - drawW) / 2f;
            float destY = (64f - drawH) / 2f;

            gfx.DrawImage(
                source,
                new RectangleF(destX, destY, drawW, drawH),
                new RectangleF(minX, minY, cropW, cropH),
                GraphicsUnit.Pixel);
        }

        using var ms = new MemoryStream();
        normalized.Save(ms, ImageFormat.Png);
        string dataUrl = $"data:image/png;base64,{Convert.ToBase64String(ms.ToArray())}";

        return new ExtractedIconInfo(dataUrl, accentHex, isFullBleed, isLightMono);
    }

    private static string? ResolveQualifiedAssetPath(string packageDir, string relativePath)
    {
        string normalized = relativePath.Replace('/', Path.DirectorySeparatorChar);
        string full = Path.Combine(packageDir, normalized);

        string? assetDir = Path.GetDirectoryName(full);
        string stem = Path.GetFileNameWithoutExtension(full);
        string ext = Path.GetExtension(full);
        if (!string.IsNullOrEmpty(assetDir) && Directory.Exists(assetDir))
        {
            // Prefer Windows 11 unplated (backgroundless transparent) taskbar icon variants first
            string[] preferredSuffixes =
            {
                ".targetsize-64_altform-unplated",
                ".targetsize-48_altform-unplated",
                ".targetsize-256_altform-unplated",
                ".targetsize-96_altform-unplated",
                ".targetsize-32_altform-unplated",
                ".targetsize-64",
                ".targetsize-48",
                ".scale-200",
                ".scale-150",
                ".scale-125",
                ".scale-100",
            };

            foreach (var suffix in preferredSuffixes)
            {
                string candidate = Path.Combine(assetDir, $"{stem}{suffix}{ext}");
                if (File.Exists(candidate)) return candidate;
            }

            string? anyUnplated = Directory.EnumerateFiles(assetDir, $"{stem}*unplated*{ext}").FirstOrDefault();
            if (anyUnplated != null) return anyUnplated;
        }

        if (File.Exists(full)) return full;
        if (!string.IsNullOrEmpty(assetDir) && Directory.Exists(assetDir))
        {
            return Directory.EnumerateFiles(assetDir, $"{stem}*{ext}").FirstOrDefault();
        }
        return null;
    }
}
