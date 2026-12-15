using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using HarmonyShell.Native;
using Microsoft.Win32;

namespace HarmonyShell.Services;

internal sealed record MonitorInfo(
    string DeviceName,
    int Index,
    string FriendlyName,
    bool IsPrimary,
    System.Drawing.Rectangle Bounds,
    System.Drawing.Rectangle WorkingArea,
    double DpiScaleX,
    double DpiScaleY)
{
    public int ScalePercent => (int)Math.Round(DpiScaleX * 100.0);
    public double DipLeft => Bounds.Left / DpiScaleX;
    public double DipTop => Bounds.Top / DpiScaleY;
    public double DipWidth => Bounds.Width / DpiScaleX;
    public double DipHeight => Bounds.Height / DpiScaleY;
    public double DipRight => Bounds.Right / DpiScaleX;
    public double DipBottom => Bounds.Bottom / DpiScaleY;
}

/// <summary>
/// Central multi-monitor and Per-Monitor-V2 DPI coordinator for HarmonyShell.
/// Enumerates connected displays via Screen.AllScreens + GetDpiForMonitor, tracks the user's
/// selected target display (with seamless fallback if unplugged), and listens to
/// SystemEvents.DisplaySettingsChanged + WM_DPICHANGED with a single debounced refresh (0 idle CPU).
/// </summary>
internal sealed class MonitorService : IDisposable
{
    public const string PrimaryDeviceToken = "primary";

    public static MonitorService? Current { get; private set; }

    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _debounceTimer;
    private List<MonitorInfo> _monitors = new();
    private string _preferredDevice = PrimaryDeviceToken;
    private bool _started;
    private bool _disposed;

    public event Action? DisplayConfigurationChanged;

    public IReadOnlyList<MonitorInfo> Monitors => _monitors;
    public string PreferredDevice => _preferredDevice;

    public MonitorService(Dispatcher dispatcher, string? initialPreferredDevice)
    {
        _dispatcher = dispatcher;
        _preferredDevice = NormalizeDeviceToken(initialPreferredDevice);

        _debounceTimer = new DispatcherTimer(DispatcherPriority.Normal, dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(220),
        };
        _debounceTimer.Tick += (_, _) =>
        {
            _debounceTimer.Stop();
            if (_disposed) return;
            RefreshMonitors();
            DisplayConfigurationChanged?.Invoke();
        };

        Current = this;
        RefreshMonitors();
    }

    public void Start()
    {
        if (_started || _disposed) return;
        _started = true;
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
    }

    public void SetPreferredDevice(string? deviceName)
    {
        string normalized = NormalizeDeviceToken(deviceName);
        if (string.Equals(_preferredDevice, normalized, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }
        _preferredDevice = normalized;
        RefreshMonitors();
        DisplayConfigurationChanged?.Invoke();
    }

    public void NotifyDpiChanged()
    {
        if (_disposed) return;
        ScheduleDebouncedRefresh();
    }

    public void RefreshMonitors()
    {
        var screens = Screen.AllScreens;
        var list = new List<MonitorInfo>(Math.Max(1, screens.Length));

        // Sort cleanly: Primary first, then left-to-right, top-to-bottom
        var ordered = screens
            .OrderByDescending(s => s.Primary)
            .ThenBy(s => s.Bounds.Left)
            .ThenBy(s => s.Bounds.Top)
            .ToArray();

        for (int i = 0; i < ordered.Length; i++)
        {
            var s = ordered[i];
            var (scaleX, scaleY) = ReadMonitorDpiScale(s.Bounds);
            string friendly = ReadMonitorFriendlyName(s.DeviceName);
            list.Add(new MonitorInfo(
                DeviceName: s.DeviceName,
                Index: i + 1,
                FriendlyName: friendly,
                IsPrimary: s.Primary,
                Bounds: s.Bounds,
                WorkingArea: s.WorkingArea,
                DpiScaleX: scaleX,
                DpiScaleY: scaleY));
        }

        if (list.Count == 0)
        {
            var fallbackRect = new System.Drawing.Rectangle(0, 0, 1920, 1080);
            list.Add(new MonitorInfo(
                DeviceName: @"\\.\DISPLAY1",
                Index: 1,
                FriendlyName: string.Empty,
                IsPrimary: true,
                Bounds: fallbackRect,
                WorkingArea: fallbackRect,
                DpiScaleX: 1.0,
                DpiScaleY: 1.0));
        }

        _monitors = list;

        var active = ResolveTargetMonitor();
        ShellLogger.Info(
            $"MonitorService: {list.Count} display(s), target='{active.DeviceName}' " +
            $"bounds=({active.Bounds.Left},{active.Bounds.Top},{active.Bounds.Width}x{active.Bounds.Height}) " +
            $"dpi={active.ScalePercent}% (pref='{_preferredDevice}')");
    }

    public MonitorInfo ResolveTargetMonitor()
    {
        if (_monitors.Count == 0) RefreshMonitors();

        if (!string.Equals(_preferredDevice, PrimaryDeviceToken, StringComparison.OrdinalIgnoreCase))
        {
            var matched = _monitors.FirstOrDefault(m =>
                string.Equals(m.DeviceName, _preferredDevice, StringComparison.OrdinalIgnoreCase));
            if (matched != null) return matched;
        }

        return _monitors.FirstOrDefault(m => m.IsPrimary) ?? _monitors[0];
    }

    public static MonitorInfo GetTargetMonitor()
    {
        if (Current != null) return Current.ResolveTargetMonitor();

        var primary = Screen.PrimaryScreen;
        var bounds = primary?.Bounds ?? new System.Drawing.Rectangle(0, 0, 1920, 1080);
        var wa = primary?.WorkingArea ?? bounds;
        var (scaleX, scaleY) = ReadMonitorDpiScale(bounds);
        return new MonitorInfo(
            primary?.DeviceName ?? @"\\.\DISPLAY1",
            1,
            string.Empty,
            true,
            bounds,
            wa,
            scaleX,
            scaleY);
    }

    public static MonitorInfo GetMonitorForWindow(IntPtr hwnd)
    {
        if (hwnd != IntPtr.Zero)
        {
            var screen = Screen.FromHandle(hwnd);
            if (Current != null)
            {
                var found = Current.Monitors.FirstOrDefault(m =>
                    string.Equals(m.DeviceName, screen.DeviceName, StringComparison.OrdinalIgnoreCase));
                if (found != null) return found;
            }
            var (sx, sy) = ReadMonitorDpiScale(screen.Bounds);
            return new MonitorInfo(
                screen.DeviceName,
                1,
                string.Empty,
                screen.Primary,
                screen.Bounds,
                screen.WorkingArea,
                sx,
                sy);
        }

        return GetTargetMonitor();
    }

    /// <summary>
    /// Ensures a visible WPF popup window is located inside the target monitor before applying DIP
    /// coordinates, so mixed-DPI setups (e.g. 125% laptop + 100% external monitor) trigger WM_DPICHANGED
    /// immediately and clamp to the exact physical monitor pixels.
    /// </summary>
    public static void EnsureWindowOnTargetMonitor(Window win, MonitorInfo target)
    {
        if (win == null || !win.IsVisible) return;
        IntPtr hwnd = new WindowInteropHelper(win).Handle;
        if (hwnd == IntPtr.Zero) return;

        var curDpi = VisualTreeHelper.GetDpi(win);
        bool dpiDiffers = Math.Abs(curDpi.DpiScaleX - target.DpiScaleX) > 0.01
            || Math.Abs(curDpi.DpiScaleY - target.DpiScaleY) > 0.01;
        bool outsideBounds = !Win32Native.GetWindowRect(hwnd, out var rc)
            || rc.Right <= target.Bounds.Left
            || rc.Left >= target.Bounds.Right
            || rc.Bottom <= target.Bounds.Top
            || rc.Top >= target.Bounds.Bottom;

        if (dpiDiffers || outsideBounds)
        {
            Win32Native.SetWindowPos(
                hwnd,
                IntPtr.Zero,
                target.Bounds.Left + 16,
                target.Bounds.Top + 16,
                0,
                0,
                Win32Native.SWP_NOSIZE | Win32Native.SWP_NOZORDER | Win32Native.SWP_NOACTIVATE);
        }
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e) => ScheduleDebouncedRefresh();

    private void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is UserPreferenceCategory.Desktop or UserPreferenceCategory.Window)
        {
            ScheduleDebouncedRefresh();
        }
    }

    private void ScheduleDebouncedRefresh()
    {
        if (_disposed) return;
        _dispatcher.BeginInvoke(() =>
        {
            if (_disposed) return;
            _debounceTimer.Stop();
            _debounceTimer.Start();
        });
    }

    private static string NormalizeDeviceToken(string? deviceName) =>
        string.IsNullOrWhiteSpace(deviceName) ? PrimaryDeviceToken : deviceName.Trim();

    private static (double ScaleX, double ScaleY) ReadMonitorDpiScale(System.Drawing.Rectangle bounds)
    {
        try
        {
            var pt = new Win32Native.POINT
            {
                X = bounds.Left + Math.Max(1, bounds.Width / 2),
                Y = bounds.Top + Math.Max(1, bounds.Height / 2),
            };
            IntPtr hMon = Win32Native.MonitorFromPoint(pt, Win32Native.MONITOR_DEFAULTTONEAREST);
            if (hMon != IntPtr.Zero
                && Win32Native.GetDpiForMonitor(hMon, Win32Native.MDT_EFFECTIVE_DPI, out uint dpiX, out uint dpiY) == 0
                && dpiX >= 72
                && dpiY >= 72)
            {
                double sx = Math.Clamp(dpiX / 96.0, 0.75, 4.0);
                double sy = Math.Clamp(dpiY / 96.0, 0.75, 4.0);
                return (sx, sy);
            }
        }
        catch
        {
            // Fall back safely to 1.0
        }

        return (1.0, 1.0);
    }

    private static string ReadMonitorFriendlyName(string adapterDeviceName)
    {
        try
        {
            var dev = new Win32Native.DISPLAY_DEVICE
            {
                cb = Marshal.SizeOf<Win32Native.DISPLAY_DEVICE>(),
            };
            if (Win32Native.EnumDisplayDevices(adapterDeviceName, 0, ref dev, 0)
                && !string.IsNullOrWhiteSpace(dev.DeviceString))
            {
                string name = dev.DeviceString.Trim();
                // Skip generic Windows placeholder strings so the UI displays clean localized "Display N"
                if (!name.Equals("Generic PnP Monitor", StringComparison.OrdinalIgnoreCase)
                    && !name.Equals("Generic Non-PnP Monitor", StringComparison.OrdinalIgnoreCase)
                    && !name.Equals("Genel PnP Monitör", StringComparison.OrdinalIgnoreCase))
                {
                    return name;
                }
            }
        }
        catch
        {
            // Ignore display device query failure
        }

        return string.Empty;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _debounceTimer.Stop();
        if (_started)
        {
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        }
        if (ReferenceEquals(Current, this))
        {
            Current = null;
        }
    }
}
