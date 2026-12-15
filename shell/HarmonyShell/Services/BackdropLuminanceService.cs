using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using HarmonyShell.Native;

namespace HarmonyShell.Services;

internal readonly record struct ZoneLuminanceState(
    bool LeftLightBackdrop,
    bool CenterLightBackdrop,
    bool RightLightBackdrop);

/// <summary>
/// Samples tiny 2px edge strips behind the 100% transparent navbar (top/bottom margins free of text/icons)
/// using LockBits direct memory read (zero per-pixel GetPixel overhead) and hysteresis so icons/text
/// adapt cleanly between crisp white and dark charcoal with negligible CPU cost.
/// </summary>
internal sealed class BackdropLuminanceService : IDisposable
{
    private const double SwitchToDarkFgThreshold = 0.56;
    private const double SwitchToLightFgThreshold = 0.44;

    private Bitmap? _stripBitmap;
    private byte[]? _pixelBuffer;
    private int _stripWidth;

    public ZoneLuminanceState Current { get; private set; } = new(false, false, false);

    public bool Sample(Win32Native.RECT barPhysicalRect)
    {
        int width = barPhysicalRect.Right - barPhysicalRect.Left;
        int height = barPhysicalRect.Bottom - barPhysicalRect.Top;
        if (width < 200 || height < 24) return false;

        try
        {
            if (_stripBitmap == null || _stripWidth != width)
            {
                _stripBitmap?.Dispose();
                _stripBitmap = new Bitmap(width, 4, PixelFormat.Format32bppArgb);
                _stripWidth = width;
                _pixelBuffer = null;
            }

            using (var gfx = Graphics.FromImage(_stripBitmap))
            {
                gfx.CopyFromScreen(
                    barPhysicalRect.Left,
                    barPhysicalRect.Top + 2,
                    0,
                    0,
                    new Size(width, 2),
                    CopyPixelOperation.SourceCopy);

                gfx.CopyFromScreen(
                    barPhysicalRect.Left,
                    barPhysicalRect.Bottom - 4,
                    0,
                    2,
                    new Size(width, 2),
                    CopyPixelOperation.SourceCopy);
            }

            var lockRect = new Rectangle(0, 0, width, 4);
            var data = _stripBitmap.LockBits(lockRect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            int stride = Math.Abs(data.Stride);
            int totalBytes = stride * 4;
            if (_pixelBuffer == null || _pixelBuffer.Length < totalBytes)
            {
                _pixelBuffer = new byte[totalBytes];
            }

            try
            {
                Marshal.Copy(data.Scan0, _pixelBuffer, 0, totalBytes);
            }
            finally
            {
                _stripBitmap.UnlockBits(data);
            }

            int leftEnd = Math.Min(220, width / 4);
            int centerStart = width / 3;
            int centerEnd = (width * 2) / 3;
            int rightStart = Math.Max(width - 360, (width * 3) / 4);

            double leftLum = AverageRegionLuminance(_pixelBuffer, stride, width, 10, leftEnd);
            double centerLum = AverageRegionLuminance(_pixelBuffer, stride, width, centerStart, centerEnd);
            double rightLum = AverageRegionLuminance(_pixelBuffer, stride, width, rightStart, width - 10);

            bool nextLeft = ApplyHysteresis(Current.LeftLightBackdrop, leftLum);
            bool nextCenter = ApplyHysteresis(Current.CenterLightBackdrop, centerLum);
            bool nextRight = ApplyHysteresis(Current.RightLightBackdrop, rightLum);

            var next = new ZoneLuminanceState(nextLeft, nextCenter, nextRight);
            if (next != Current)
            {
                Current = next;
                return true;
            }
        }
        catch
        {
            // Ignore transient desktop lock / UAC secure desktop screen-capture errors
        }

        return false;
    }

    private static bool ApplyHysteresis(bool currentlyLightBackdrop, double lum)
    {
        if (!currentlyLightBackdrop && lum > SwitchToDarkFgThreshold) return true;
        if (currentlyLightBackdrop && lum < SwitchToLightFgThreshold) return false;
        return currentlyLightBackdrop;
    }

    private static double AverageRegionLuminance(byte[] bgra, int stride, int width, int xStart, int xEnd)
    {
        int start = Math.Clamp(xStart, 0, width - 1);
        int end = Math.Clamp(xEnd, start + 1, width);
        int step = Math.Max(4, (end - start) / 20);

        double sum = 0;
        int count = 0;

        for (int y = 0; y < 4; y++)
        {
            int rowBase = y * stride;
            for (int x = start; x < end; x += step)
            {
                int idx = rowBase + (x << 2);
                byte b = bgra[idx];
                byte g = bgra[idx + 1];
                byte r = bgra[idx + 2];
                sum += (0.2126 * r + 0.7152 * g + 0.0722 * b) / 255.0;
                count++;
            }
        }

        return count > 0 ? sum / count : 0.0;
    }

    public void Dispose()
    {
        _stripBitmap?.Dispose();
        _stripBitmap = null;
        _pixelBuffer = null;
    }
}
