using System.Diagnostics;
using System.Text;
using System.Windows.Forms;
using System.Windows.Threading;
using HarmonyShell.Native;

namespace HarmonyShell.Services;

internal enum NativeWindowsFlyoutKind
{
    QuickSettings,      // Win+A (ShellHost / ControlCenterWindow)
    NotificationCenter, // Win+N (ShellExperienceHost / CoreWindow)
    Search,             // Win+S (SearchHost / CoreWindow)
    StartMenu,          // Win   (StartMenuExperienceHost / CoreWindow)
}

/// <summary>
/// Opens Windows 11's own authentic native shell flyouts (Win+A Quick Settings, Win+N Notifications/Calendar,
/// Win+S Search, Win Start Menu) and repositions their real HWND to match HarmonyShell's current layout
/// (top-right in Standart Mod; bottom-right in Ters Mod). Zero idle timers when not actively opening a flyout.
/// </summary>
internal sealed class NativeFlyoutPositioner : IDisposable
{
    private readonly uint _ownPid = (uint)Environment.ProcessId;
    private int _activeOpId;
    private IntPtr _startMenuHwnd;
    private bool _startMenuOpen;
    private bool _alreadyConsumedCurrentClose;
    private DateTime _startMenuClosedUtc = DateTime.MinValue;
    private DateTime _startMenuDismissedByDockClickUtc = DateTime.MinValue;
    private bool _disposed;

    public void NotifyStartMenuOpened(IntPtr hwnd)
    {
        if (hwnd != IntPtr.Zero) _startMenuHwnd = hwnd;
        _startMenuOpen = true;
        _alreadyConsumedCurrentClose = false;
        _startMenuClosedUtc = DateTime.MinValue;
        _startMenuDismissedByDockClickUtc = DateTime.MinValue;
    }

    public void NotifyStartMenuClosed()
    {
        _startMenuOpen = false;
        if (_alreadyConsumedCurrentClose)
        {
            // Tail end of the Start-button toggle-close we already suppressed; don't block the next open click
            _alreadyConsumedCurrentClose = false;
            return;
        }
        _startMenuClosedUtc = DateTime.UtcNow;
    }

    public void NotifyDockInteracted()
    {
        IntPtr startHwnd = FindStartMenuCoreWindow();
        if (_startMenuOpen || IsStartMenuForeground(startHwnd) || IsStartMenuUncloaked(startHwnd))
        {
            _startMenuDismissedByDockClickUtc = DateTime.UtcNow;
            _startMenuOpen = false;
        }
    }

    public void ClearPendingStartDismiss()
    {
        _startMenuDismissedByDockClickUtc = DateTime.MinValue;
    }

    private IntPtr FindStartMenuCoreWindow()
    {
        if (_startMenuHwnd != IntPtr.Zero && Win32Native.IsWindow(_startMenuHwnd))
        {
            return _startMenuHwnd;
        }

        try
        {
            var procs = Process.GetProcessesByName("StartMenuExperienceHost");
            if (procs.Length == 0) return IntPtr.Zero;
            uint startPid = (uint)procs[0].Id;
            foreach (var p in procs) p.Dispose();

            IntPtr h = IntPtr.Zero;
            var cls = new StringBuilder(64);
            while ((h = Win32Native.FindWindowEx(IntPtr.Zero, h, "Windows.UI.Core.CoreWindow", null)) != IntPtr.Zero)
            {
                Win32Native.GetWindowThreadProcessId(h, out uint pid);
                if (pid == startPid)
                {
                    _startMenuHwnd = h;
                    return h;
                }
            }
        }
        catch
        {
            // Ignore process inspection failure
        }

        return IntPtr.Zero;
    }

    private bool IsStartMenuForeground(IntPtr startHwnd)
    {
        IntPtr fg = Win32Native.GetForegroundWindow();
        if (fg == IntPtr.Zero) return false;
        if (startHwnd != IntPtr.Zero && fg == startHwnd) return true;
        if (MatchesFlyout(fg, NativeWindowsFlyoutKind.StartMenu))
        {
            _startMenuHwnd = fg;
            return true;
        }
        return false;
    }

    private static bool IsStartMenuUncloaked(IntPtr startHwnd)
    {
        if (startHwnd == IntPtr.Zero || !Win32Native.IsWindowVisible(startHwnd)) return false;
        return Win32Native.DwmGetWindowAttribute(startHwnd, Win32Native.DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0
            && cloaked == 0;
    }

    public void OpenAndPosition(
        NativeWindowsFlyoutKind kind,
        bool invertedLayout,
        bool hasMedia,
        Win32Native.RECT statusBarRectPx,
        Win32Native.RECT dockRectPx)
    {
        if (_disposed) return;

        int opId = ++_activeOpId;

        if (kind == NativeWindowsFlyoutKind.StartMenu)
        {
            IntPtr startHwnd = FindStartMenuCoreWindow();
            bool isForeground = IsStartMenuForeground(startHwnd);
            bool isUncloaked = IsStartMenuUncloaked(startHwnd);
            var now = DateTime.UtcNow;

            if (isForeground)
            {
                // Still foreground -> explicitly toggle Start Menu closed
                _startMenuOpen = false;
                _alreadyConsumedCurrentClose = true;
                _startMenuClosedUtc = DateTime.MinValue;
                _startMenuDismissedByDockClickUtc = DateTime.MinValue;
                Win32Native.SendKeyCombo(Win32Native.VK_LWIN);
                return;
            }

            if (isUncloaked)
            {
                // Start Menu already lost foreground to our Dock click and is CURRENTLY playing its ~200ms
                // close animation (still cloaked==0). Do NOT send VK_LWIN, otherwise it cancels the close and re-opens!
                _startMenuOpen = false;
                _alreadyConsumedCurrentClose = true;
                _startMenuClosedUtc = DateTime.MinValue;
                _startMenuDismissedByDockClickUtc = DateTime.MinValue;
                return;
            }

            if ((now - _startMenuDismissedByDockClickUtc).TotalMilliseconds < 650
                || (now - _startMenuClosedUtc).TotalMilliseconds < 400)
            {
                // Start Menu already finished cloaking during this click -> keep it closed!
                _startMenuOpen = false;
                _alreadyConsumedCurrentClose = false;
                _startMenuClosedUtc = DateTime.MinValue;
                _startMenuDismissedByDockClickUtc = DateTime.MinValue;
                return;
            }

            _alreadyConsumedCurrentClose = false;
            _startMenuClosedUtc = DateTime.MinValue;
            _startMenuDismissedByDockClickUtc = DateTime.MinValue;
        }

        // 1. Trigger Windows's own authentic shortcut
        switch (kind)
        {
            case NativeWindowsFlyoutKind.QuickSettings:
                Win32Native.SendKeyCombo(Win32Native.VK_LWIN, Win32Native.VK_A);
                break;
            case NativeWindowsFlyoutKind.NotificationCenter:
                Win32Native.SendKeyCombo(Win32Native.VK_LWIN, Win32Native.VK_N);
                break;
            case NativeWindowsFlyoutKind.Search:
                Win32Native.SendKeyCombo(Win32Native.VK_LWIN, Win32Native.VK_S);
                break;
            case NativeWindowsFlyoutKind.StartMenu:
                Win32Native.SendKeyCombo(Win32Native.VK_LWIN);
                break;
        }

        // 2. Briefly watch for the native flyout HWND to become foreground and snap it to our layout edge
        _ = RepositionAsync(opId, kind, invertedLayout, hasMedia, statusBarRectPx, dockRectPx);
    }

    private async Task RepositionAsync(
        int opId,
        NativeWindowsFlyoutKind kind,
        bool invertedLayout,
        bool hasMedia,
        Win32Native.RECT statusBarRectPx,
        Win32Native.RECT dockRectPx)
    {
        IntPtr foundHwnd = IntPtr.Zero;

        // Poll up to ~750ms (30 x 25ms) for the real Windows flyout window to appear
        for (int attempt = 0; attempt < 30; attempt++)
        {
            await Task.Delay(25);
            if (_disposed || opId != _activeOpId) return;

            IntPtr candidate = FindActiveFlyoutHwnd(kind);
            if (candidate != IntPtr.Zero)
            {
                foundHwnd = candidate;
                if (kind == NativeWindowsFlyoutKind.StartMenu)
                {
                    NotifyStartMenuOpened(foundHwnd);
                }
                ApplyTargetBounds(foundHwnd, kind, invertedLayout, hasMedia, statusBarRectPx, dockRectPx);
                break;
            }
        }

        if (foundHwnd == IntPtr.Zero) return;

        // Re-assert briefly during Windows XAML entrance animation so ShellHost doesn't snap it back
        int[] settleDelays = { 45, 70, 110, 160 };
        foreach (int delayMs in settleDelays)
        {
            await Task.Delay(delayMs);
            if (_disposed || opId != _activeOpId) return;
            if (!Win32Native.IsWindowVisible(foundHwnd)) return;
            ApplyTargetBounds(foundHwnd, kind, invertedLayout, hasMedia, statusBarRectPx, dockRectPx);
        }
    }

    private IntPtr FindActiveFlyoutHwnd(NativeWindowsFlyoutKind kind)
    {
        IntPtr fg = Win32Native.GetForegroundWindow();
        if (fg != IntPtr.Zero && MatchesFlyout(fg, kind))
        {
            return fg;
        }
        return IntPtr.Zero;
    }

    private bool MatchesFlyout(IntPtr hwnd, NativeWindowsFlyoutKind kind)
    {
        Win32Native.GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == 0 || pid == _ownPid) return false;

        var clsSb = new StringBuilder(128);
        Win32Native.GetClassName(hwnd, clsSb, clsSb.Capacity);
        string cls = clsSb.ToString();

        string procName = string.Empty;
        try
        {
            using var proc = Process.GetProcessById((int)pid);
            procName = proc.ProcessName;
        }
        catch
        {
            return false;
        }

        return kind switch
        {
            NativeWindowsFlyoutKind.QuickSettings =>
                cls.Equals("ControlCenterWindow", StringComparison.OrdinalIgnoreCase)
                || procName.Equals("ShellHost", StringComparison.OrdinalIgnoreCase)
                || (procName.Equals("ShellExperienceHost", StringComparison.OrdinalIgnoreCase) && cls.Contains("CoreWindow", StringComparison.OrdinalIgnoreCase)),

            NativeWindowsFlyoutKind.NotificationCenter =>
                procName.Equals("ShellExperienceHost", StringComparison.OrdinalIgnoreCase)
                && cls.Contains("CoreWindow", StringComparison.OrdinalIgnoreCase),

            NativeWindowsFlyoutKind.Search =>
                procName.Equals("SearchHost", StringComparison.OrdinalIgnoreCase)
                && cls.Contains("CoreWindow", StringComparison.OrdinalIgnoreCase),

            NativeWindowsFlyoutKind.StartMenu =>
                procName.Equals("StartMenuExperienceHost", StringComparison.OrdinalIgnoreCase)
                && cls.Contains("CoreWindow", StringComparison.OrdinalIgnoreCase),

            _ => false,
        };
    }

    private static void ApplyTargetBounds(
        IntPtr hwnd,
        NativeWindowsFlyoutKind kind,
        bool invertedLayout,
        bool hasMedia,
        Win32Native.RECT statusBarRectPx,
        Win32Native.RECT dockRectPx)
    {
        if (!Win32Native.GetWindowRect(hwnd, out var rc)) return;
        int curW = rc.Right - rc.Left;
        int curH = rc.Bottom - rc.Top;
        if (curW < 100 || curH < 100) return;

        var mon = MonitorService.GetTargetMonitor();
        var screen = mon.Bounds;
        double dpiScale = mon.DpiScaleX;
        if (dpiScale <= 0.5 || dpiScale > 4.0) dpiScale = 1.0;

        int pad = (int)Math.Round(8 * dpiScale);
        int statusBottom = statusBarRectPx.Bottom > statusBarRectPx.Top
            ? statusBarRectPx.Bottom
            : (screen.Top + (int)Math.Round(AppBarManager.TopBarDipHeight * dpiScale));
        int statusTop = statusBarRectPx.Bottom > statusBarRectPx.Top
            ? statusBarRectPx.Top
            : (screen.Bottom - (int)Math.Round(AppBarManager.TopBarDipHeight * dpiScale));

        int dockBottom = dockRectPx.Bottom > dockRectPx.Top
            ? dockRectPx.Bottom
            : (screen.Top + (int)Math.Round(AppBarManager.BottomBarDipHeight * dpiScale));
        int dockTop = dockRectPx.Bottom > dockRectPx.Top
            ? dockRectPx.Top
            : (screen.Bottom - (int)Math.Round(AppBarManager.BottomBarDipHeight * dpiScale));

        int availableH = !invertedLayout
            ? Math.Max(360, screen.Bottom - statusBottom - pad)
            : Math.Max(360, statusTop - screen.Top - pad);

        switch (kind)
        {
            case NativeWindowsFlyoutKind.QuickSettings:
                {
                    // NEVER shrink ControlCenterWindow's native 384x816 DIP viewport (shrinking slices off the bottom-aligned card!).
                    // Instead, keep full natural height and shift Y upward so the transparent top offset moves off-screen
                    // and the entire Quick Settings card sits cleanly right below the top-right Status Bar.
                    int targetW = (int)Math.Round(384 * dpiScale);
                    int targetH = (int)Math.Round(816 * dpiScale);
                    int targetX = screen.Right - targetW;

                    int targetY;
                    if (!invertedLayout)
                    {
                        // Measured on Windows 11: card starts at ~430 DIP (537px) when idle, ~295 DIP (369px) with media card stacked above
                        int emptyTopDip = hasMedia ? 292 : 422;
                        targetY = statusBottom + pad - (int)Math.Round(emptyTopDip * dpiScale);
                    }
                    else
                    {
                        // Ters Mod (Status Bar at BOTTOM): full card sits snugly right above the bottom Status Bar
                        targetY = statusTop - targetH;
                    }

                    Win32Native.SetWindowPos(
                        hwnd,
                        IntPtr.Zero,
                        targetX,
                        targetY,
                        targetW,
                        targetH,
                        Win32Native.SWP_NOZORDER | Win32Native.SWP_NOACTIVATE);
                    break;
                }

            case NativeWindowsFlyoutKind.NotificationCenter:
                {
                    // Full unclipped native size (360x790 DIP) so BOTH Notifications and Calendar fit completely
                    int targetW = (int)Math.Round(360 * dpiScale);
                    int targetH = Math.Min(availableH, (int)Math.Round(790 * dpiScale));
                    int targetX = screen.Right - targetW;
                    int targetY = !invertedLayout
                        ? (statusBottom + pad / 2)
                        : Math.Max(screen.Top + pad, statusTop - targetH - pad / 2);
                    Win32Native.SetWindowPos(
                        hwnd,
                        IntPtr.Zero,
                        targetX,
                        targetY,
                        targetW,
                        targetH,
                        Win32Native.SWP_NOZORDER | Win32Native.SWP_NOACTIVATE);
                    break;
                }

            case NativeWindowsFlyoutKind.Search:
                {
                    // Full unclipped native size (800x750 DIP) positioned right below/above the Status Bar Search button
                    int targetW = Math.Min(screen.Width - pad * 2, (int)Math.Round(800 * dpiScale));
                    int targetH = Math.Min(availableH - pad, (int)Math.Round(750 * dpiScale));
                    int targetX = Math.Clamp(screen.Right - targetW - pad, screen.Left + pad, screen.Right - targetW);
                    int targetY = !invertedLayout
                        ? (statusBottom + pad)
                        : Math.Max(screen.Top + pad, statusTop - targetH - pad);
                    Win32Native.SetWindowPos(
                        hwnd,
                        IntPtr.Zero,
                        targetX,
                        targetY,
                        targetW,
                        targetH,
                        Win32Native.SWP_NOZORDER | Win32Native.SWP_NOACTIVATE);
                    break;
                }

            case NativeWindowsFlyoutKind.StartMenu:
                {
                    // Preserve Start Menu's full native size; snap right below top dock in Ters Mod or above bottom dock in Standart Mod
                    int targetX = screen.Left + (screen.Width - curW) / 2;
                    int targetY = invertedLayout
                        ? (dockBottom + pad)
                        : Math.Max(screen.Top + pad, dockTop - curH - pad);
                    Win32Native.SetWindowPos(
                        hwnd,
                        IntPtr.Zero,
                        targetX,
                        targetY,
                        0,
                        0,
                        Win32Native.SWP_NOSIZE | Win32Native.SWP_NOZORDER | Win32Native.SWP_NOACTIVATE);
                    break;
                }
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _activeOpId++;
    }
}
