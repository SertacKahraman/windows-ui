using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;
using HarmonyShell.Native;

namespace HarmonyShell.Services;

/// <summary>
/// Safely puts Windows Shell_TrayWnd into ABS_AUTOHIDE (freeing the bottom work area natively),
/// renders it zero-opacity + click-through (WS_EX_LAYERED alpha=0 + WS_EX_TRANSPARENT) + SW_HIDE,
/// and hooks EVENT_OBJECT_SHOW on Explorer's PID so moving the cursor to the bottom edge NEVER
/// flashes the native Windows taskbar even for a single frame. Guaranteed full restoration on exit.
/// </summary>
internal sealed class TaskbarGuard : IDisposable
{
    private static uint? _savedOriginalState;
    private static readonly Dictionary<IntPtr, long> _savedOriginalExStyles = new();

    private readonly DispatcherTimer _explorerWatchdogTimer;
    private readonly Win32Native.WinEventDelegate _showHookCallback;
    private IntPtr _showHook = IntPtr.Zero;
    private IntPtr _hookedTrayHwnd = IntPtr.Zero;
    private uint _hookedTrayPid;
    private bool _disposed;

    public bool IsTaskbarHidden { get; private set; }

    public TaskbarGuard()
    {
        _showHookCallback = OnTrayShowEvent;
        _explorerWatchdogTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(4000),
        };
        _explorerWatchdogTimer.Tick += (_, _) =>
        {
            if (!IsTaskbarHidden || _disposed) return;

            IntPtr primary = Win32Native.FindWindow("Shell_TrayWnd", null);
            if (primary != IntPtr.Zero && primary != _hookedTrayHwnd)
            {
                // Explorer restarted and created a new taskbar HWND -> re-hook and hide immediately
                InstallShowHook(primary);
            }
            ApplyTaskbarVisibility(show: false);
        };
    }

    public void HideTaskbar()
    {
        IsTaskbarHidden = true;
        SetWindowsTaskbarAutoHide(enable: true);
        ApplyTaskbarVisibility(show: false);

        IntPtr primary = Win32Native.FindWindow("Shell_TrayWnd", null);
        if (primary != IntPtr.Zero)
        {
            InstallShowHook(primary);
        }
        _explorerWatchdogTimer.Start();
    }

    public void RestoreTaskbar()
    {
        IsTaskbarHidden = false;
        _explorerWatchdogTimer.Stop();
        RemoveShowHook();
        SetWindowsTaskbarAutoHide(enable: false);
        ApplyTaskbarVisibility(show: true);
    }

    public bool ToggleTaskbar()
    {
        if (IsTaskbarHidden)
        {
            RestoreTaskbar();
        }
        else
        {
            HideTaskbar();
        }
        return IsTaskbarHidden;
    }

    public static void ForceRestoreImmediate()
    {
        SetWindowsTaskbarAutoHide(enable: false);
        ApplyTaskbarVisibility(show: true);
    }

    private void InstallShowHook(IntPtr primaryTray)
    {
        RemoveShowHook();
        Win32Native.GetWindowThreadProcessId(primaryTray, out uint trayPid);
        if (trayPid == 0) return;

        _hookedTrayHwnd = primaryTray;
        _hookedTrayPid = trayPid;
        _showHook = Win32Native.SetWinEventHook(
            Win32Native.EVENT_OBJECT_SHOW,
            Win32Native.EVENT_OBJECT_SHOW,
            IntPtr.Zero,
            _showHookCallback,
            trayPid,
            0,
            Win32Native.WINEVENT_OUTOFCONTEXT);
    }

    private void RemoveShowHook()
    {
        if (_showHook != IntPtr.Zero)
        {
            Win32Native.UnhookWinEvent(_showHook);
            _showHook = IntPtr.Zero;
        }
        _hookedTrayHwnd = IntPtr.Zero;
        _hookedTrayPid = 0;
    }

    private void OnTrayShowEvent(
        IntPtr hWinEventHook,
        uint eventType,
        IntPtr hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime)
    {
        if (!IsTaskbarHidden || _disposed || hwnd == IntPtr.Zero || idObject != 0 || idChild != 0) return;

        if (hwnd == _hookedTrayHwnd)
        {
            HideSingleTaskbar(hwnd);
            return;
        }

        var cls = new StringBuilder(40);
        Win32Native.GetClassName(hwnd, cls, cls.Capacity);
        string name = cls.ToString();
        if (name.Equals("Shell_TrayWnd", StringComparison.Ordinal)
            || name.Equals("Shell_SecondaryTrayWnd", StringComparison.Ordinal))
        {
            HideSingleTaskbar(hwnd);
        }
        else if (name.Equals("TopLevelWindowForOverflowXamlIsland", StringComparison.Ordinal))
        {
            // Keep Windows 11 native tray overflow zero-opacity & click-through (without SW_HIDE)
            // so HarmonyShell's System Tray drawer can invoke its UIA items with zero visual flash.
            MakeOverflowInvisible(hwnd);
        }
    }

    private static void SetWindowsTaskbarAutoHide(bool enable)
    {
        IntPtr primary = Win32Native.FindWindow("Shell_TrayWnd", null);
        if (primary == IntPtr.Zero) return;

        var data = new Win32Native.APPBARDATA
        {
            cbSize = Marshal.SizeOf<Win32Native.APPBARDATA>(),
            hWnd = primary,
        };

        if (enable)
        {
            if (_savedOriginalState == null)
            {
                _savedOriginalState = Win32Native.SHAppBarMessage(Win32Native.ABM_GETSTATE, ref data);
            }
            data.lParam = new IntPtr((long)(_savedOriginalState.Value | Win32Native.ABS_AUTOHIDE));
            Win32Native.SHAppBarMessage(Win32Native.ABM_SETSTATE, ref data);
        }
        else if (_savedOriginalState != null)
        {
            data.lParam = new IntPtr((long)_savedOriginalState.Value);
            Win32Native.SHAppBarMessage(Win32Native.ABM_SETSTATE, ref data);
            _savedOriginalState = null;
        }
    }

    private static void ApplyTaskbarVisibility(bool show)
    {
        IntPtr primary = Win32Native.FindWindow("Shell_TrayWnd", null);
        if (primary != IntPtr.Zero)
        {
            if (show) RestoreSingleTaskbar(primary);
            else HideSingleTaskbar(primary);
        }

        // Also handle secondary monitor taskbars
        IntPtr secondary = IntPtr.Zero;
        while (true)
        {
            secondary = Win32Native.FindWindowEx(IntPtr.Zero, secondary, "Shell_SecondaryTrayWnd", null);
            if (secondary == IntPtr.Zero) break;
            if (show) RestoreSingleTaskbar(secondary);
            else HideSingleTaskbar(secondary);
        }

        if (show)
        {
            RestoreOverflowWindows();
        }
    }

    private static void MakeOverflowInvisible(IntPtr hwnd)
    {
        long currentEx = Win32Native.GetWindowLongPtr(hwnd, Win32Native.GWL_EXSTYLE).ToInt64();
        if (!_savedOriginalExStyles.ContainsKey(hwnd))
        {
            _savedOriginalExStyles[hwnd] = currentEx;
        }

        long hiddenEx = currentEx | Win32Native.WS_EX_LAYERED | Win32Native.WS_EX_TRANSPARENT;
        if (hiddenEx != currentEx)
        {
            Win32Native.SetWindowLongPtr(hwnd, Win32Native.GWL_EXSTYLE, new IntPtr(hiddenEx));
        }
        Win32Native.SetLayeredWindowAttributes(hwnd, 0, 0, Win32Native.LWA_ALPHA);
    }

    private static void RestoreOverflowWindows()
    {
        Win32Native.EnumWindows((hwnd, _) =>
        {
            var sb = new StringBuilder(64);
            Win32Native.GetClassName(hwnd, sb, sb.Capacity);
            if (!sb.ToString().Equals("TopLevelWindowForOverflowXamlIsland", StringComparison.Ordinal))
            {
                return true;
            }

            long currentEx = Win32Native.GetWindowLongPtr(hwnd, Win32Native.GWL_EXSTYLE).ToInt64();
            if ((currentEx & Win32Native.WS_EX_LAYERED) != 0)
            {
                Win32Native.SetLayeredWindowAttributes(hwnd, 0, 255, Win32Native.LWA_ALPHA);
            }

            if (_savedOriginalExStyles.TryGetValue(hwnd, out long originalEx))
            {
                Win32Native.SetWindowLongPtr(hwnd, Win32Native.GWL_EXSTYLE, new IntPtr(originalEx));
                _savedOriginalExStyles.Remove(hwnd);
            }
            else
            {
                long cleanedEx = currentEx & ~(long)(Win32Native.WS_EX_TRANSPARENT | Win32Native.WS_EX_LAYERED);
                if (cleanedEx != currentEx)
                {
                    Win32Native.SetWindowLongPtr(hwnd, Win32Native.GWL_EXSTYLE, new IntPtr(cleanedEx));
                }
            }
            return true;
        }, IntPtr.Zero);
    }

    private static void HideSingleTaskbar(IntPtr hwnd)
    {
        long currentEx = Win32Native.GetWindowLongPtr(hwnd, Win32Native.GWL_EXSTYLE).ToInt64();
        if (!_savedOriginalExStyles.ContainsKey(hwnd))
        {
            _savedOriginalExStyles[hwnd] = currentEx;
        }

        long hiddenEx = currentEx | Win32Native.WS_EX_LAYERED | Win32Native.WS_EX_TRANSPARENT;
        if (hiddenEx != currentEx)
        {
            Win32Native.SetWindowLongPtr(hwnd, Win32Native.GWL_EXSTYLE, new IntPtr(hiddenEx));
        }

        // Zero opacity guarantees Explorer can NEVER flash a single frame when the cursor touches the screen edge
        Win32Native.SetLayeredWindowAttributes(hwnd, 0, 0, Win32Native.LWA_ALPHA);

        if (Win32Native.IsWindowVisible(hwnd))
        {
            Win32Native.ShowWindow(hwnd, Win32Native.SW_HIDE);
        }
    }

    private static void RestoreSingleTaskbar(IntPtr hwnd)
    {
        long currentEx = Win32Native.GetWindowLongPtr(hwnd, Win32Native.GWL_EXSTYLE).ToInt64();
        if ((currentEx & Win32Native.WS_EX_LAYERED) != 0)
        {
            Win32Native.SetLayeredWindowAttributes(hwnd, 0, 255, Win32Native.LWA_ALPHA);
        }

        if (_savedOriginalExStyles.TryGetValue(hwnd, out long originalEx))
        {
            Win32Native.SetWindowLongPtr(hwnd, Win32Native.GWL_EXSTYLE, new IntPtr(originalEx));
            _savedOriginalExStyles.Remove(hwnd);
        }
        else
        {
            long cleanedEx = currentEx & ~(long)(Win32Native.WS_EX_TRANSPARENT | Win32Native.WS_EX_LAYERED);
            if (cleanedEx != currentEx)
            {
                Win32Native.SetWindowLongPtr(hwnd, Win32Native.GWL_EXSTYLE, new IntPtr(cleanedEx));
            }
        }

        Win32Native.SetWindowPos(
            hwnd,
            IntPtr.Zero,
            0,
            0,
            0,
            0,
            Win32Native.SWP_NOMOVE | Win32Native.SWP_NOSIZE | Win32Native.SWP_NOZORDER | Win32Native.SWP_NOACTIVATE | Win32Native.SWP_FRAMECHANGED);

        if (!Win32Native.IsWindowVisible(hwnd))
        {
            Win32Native.ShowWindow(hwnd, Win32Native.SW_SHOW);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        RestoreTaskbar();
    }
}
