using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace HarmonyShell.Services;

/// <summary>
/// Loads user-selected photos or image folders into lightweight 360x360 square JPEG data URLs
/// without locking original files on disk, honoring EXIF orientation tags.
/// </summary>
internal static class WidgetPhotoService
{
    private static readonly HashSet<string> SupportedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".webp",
    };

    public static List<string> BuildDataUrls(
        IReadOnlyList<string>? configuredPaths,
        int maxPhotos = 16,
        int targetSize = 360)
    {
        var results = new List<string>();
        if (configuredPaths == null || configuredPaths.Count == 0) return results;

        var candidateFiles = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (string rawPath in configuredPaths)
        {
            if (string.IsNullOrWhiteSpace(rawPath)) continue;
            string p = rawPath.Trim();

            try
            {
                if (Directory.Exists(p))
                {
                    var dirFiles = new DirectoryInfo(p)
                        .EnumerateFiles("*", SearchOption.TopDirectoryOnly)
                        .Where(f => SupportedExtensions.Contains(f.Extension))
                        .OrderByDescending(f => f.LastWriteTimeUtc)
                        .Take(maxPhotos);

                    foreach (var f in dirFiles)
                    {
                        if (seen.Add(f.FullName)) candidateFiles.Add(f.FullName);
                        if (candidateFiles.Count >= maxPhotos) break;
                    }
                }
                else if (File.Exists(p) && SupportedExtensions.Contains(Path.GetExtension(p)))
                {
                    if (seen.Add(p)) candidateFiles.Add(p);
                }
            }
            catch
            {
                // Ignore inaccessible files or folders
            }

            if (candidateFiles.Count >= maxPhotos) break;
        }

        ImageCodecInfo? jpegCodec = FindJpegEncoder();

        foreach (string file in candidateFiles.Take(maxPhotos))
        {
            try
            {
                byte[] bytes = File.ReadAllBytes(file);
                if (bytes.Length == 0) continue;

                using var ms = new MemoryStream(bytes);
                using var img = Image.FromStream(ms, useEmbeddedColorManagement: true, validateImageData: false);
                ApplyExifOrientation(img);

                int side = Math.Min(img.Width, img.Height);
                if (side <= 0) continue;
                int sx = (img.Width - side) / 2;
                int sy = (img.Height - side) / 2;

                using var square = new Bitmap(targetSize, targetSize, PixelFormat.Format24bppRgb);
                using (var g = Graphics.FromImage(square))
                {
                    g.CompositingQuality = CompositingQuality.HighQuality;
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.SmoothingMode = SmoothingMode.HighQuality;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.Clear(Color.FromArgb(24, 24, 27));
                    g.DrawImage(
                        img,
                        new Rectangle(0, 0, targetSize, targetSize),
                        new Rectangle(sx, sy, side, side),
                        GraphicsUnit.Pixel);
                }

                using var outMs = new MemoryStream();
                if (jpegCodec != null)
                {
                    using var encParams = new EncoderParameters(1);
                    encParams.Param[0] = new EncoderParameter(Encoder.Quality, 86L);
                    square.Save(outMs, jpegCodec, encParams);
                }
                else
                {
                    square.Save(outMs, ImageFormat.Jpeg);
                }

                results.Add($"data:image/jpeg;base64,{Convert.ToBase64String(outMs.ToArray())}");
            }
            catch
            {
                // Skip unreadable or unsupported image files gracefully
            }
        }

        return results;
    }

    private static ImageCodecInfo? FindJpegEncoder()
    {
        foreach (var codec in ImageCodecInfo.GetImageEncoders())
        {
            if (codec.FormatID == ImageFormat.Jpeg.Guid) return codec;
        }
        return null;
    }

    private static void ApplyExifOrientation(Image img)
    {
        const int exifOrientationId = 0x0112;
        if (!img.PropertyIdList.Contains(exifOrientationId)) return;
        try
        {
            var prop = img.GetPropertyItem(exifOrientationId);
            if (prop?.Value is not { Length: >= 2 }) return;
            ushort orient = BitConverter.ToUInt16(prop.Value, 0);
            RotateFlipType flip = orient switch
            {
                2 => RotateFlipType.RotateNoneFlipX,
                3 => RotateFlipType.Rotate180FlipNone,
                4 => RotateFlipType.Rotate180FlipX,
                5 => RotateFlipType.Rotate90FlipX,
                6 => RotateFlipType.Rotate90FlipNone,
                7 => RotateFlipType.Rotate270FlipX,
                8 => RotateFlipType.Rotate270FlipNone,
                _ => RotateFlipType.RotateNoneFlipNone,
            };
            if (flip != RotateFlipType.RotateNoneFlipNone)
            {
                img.RotateFlip(flip);
            }
        }
        catch
        {
            // Ignore malformed EXIF metadata
        }
    }
}
