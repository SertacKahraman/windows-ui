using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SertachUI.Native;
using Interop.UIAutomationClient;
using Microsoft.Win32;

namespace SertachUI.Services;

internal sealed record TrayAppEntry(
    string DisplayName,
    string Tooltip,
    string RawTooltip,
    string ExecutablePath,
    string[] MatchTokens,
    int PrimaryPid,
    List<int> AllPids,
    string? AppUserModelId,
    bool IsPromoted);

/// <summary>
/// 100% dynamic Windows 11 system tray app discovery & native menu bridge (zero hardcoded apps, zero idle CPU).
/// Discovers live background tray apps via HKCU\Control Panel\NotifyIconSettings intersected with running
/// processes, and bridges left-click (InvokePattern) & right-click (IUIAutomationElement3.ShowContextMenu)
/// directly to Windows 11's native Shell_TrayWnd / TopLevelWindowForOverflowXamlIsland so every app opens
/// its own 100% authentic native Windows tray menu with all its real options.
/// </summary>
internal sealed class TrayAppsService
{
    private const int UIA_InvokePatternId = 10000;
    private const int UIA_AutomationIdPropertyId = 30011;
    private const int MaxIconCacheEntries = 64;

    private readonly IconExtractor _iconExtractor;
    private readonly uint _ownPid = (uint)Environment.ProcessId;
    private readonly Dictionary<string, ImageSource?> _iconCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> _iconCacheOrder = new();
    private readonly object _uiaLock = new();
    private int _interactionOpId;

    public TrayAppsService(IconExtractor iconExtractor)
    {
        _iconExtractor = iconExtractor;
    }

    public List<TrayAppEntry> GetRunningTrayApps()
    {
        var results = new List<TrayAppEntry>();

        // 1. Snapshot running user-session processes using fast PROCESS_QUERY_LIMITED_INFORMATION
        var pidsByPath = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
        var pathByExeName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var aumidByPath = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var proc in Process.GetProcesses())
        {
            try
            {
                if ((uint)proc.Id == _ownPid) continue;
                string? exePath = Win32Native.GetProcessExecutablePath((uint)proc.Id);
                if (string.IsNullOrWhiteSpace(exePath)) continue;

                string exeName = Path.GetFileName(exePath);
                if (exeName.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase)) continue;

                if (!pidsByPath.TryGetValue(exePath, out var list))
                {
                    list = new List<int>();
                    pidsByPath[exePath] = list;
                }
                list.Add(proc.Id);
                pathByExeName.TryAdd(exeName, exePath);

                if (!aumidByPath.ContainsKey(exePath)
                    && exePath.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase))
                {
                    string? aumid = TryGetProcessAumid((uint)proc.Id);
                    if (!string.IsNullOrWhiteSpace(aumid))
                    {
                        aumidByPath[exePath] = aumid;
                    }
                }
            }
            catch
            {
                // Skip protected kernel processes cleanly
            }
            finally
            {
                proc.Dispose();
            }
        }

        // 2. Dynamically intersect Windows 11's NotifyIconSettings registry entries with running processes
        try
        {
            using var root = Registry.CurrentUser.OpenSubKey(@"Control Panel\NotifyIconSettings");
            if (root == null) return results;

            var matchedByPath = new Dictionary<string, (string Tooltip, bool Promoted)>(StringComparer.OrdinalIgnoreCase);

            foreach (string subName in root.GetSubKeyNames())
            {
                try
                {
                    using var sub = root.OpenSubKey(subName);
                    if (sub == null) continue;

                    string? rawPath = sub.GetValue("ExecutablePath") as string;
                    if (string.IsNullOrWhiteSpace(rawPath)) continue;

                    string resolved = ResolveKnownFolderPath(rawPath);
                    if (string.IsNullOrWhiteSpace(resolved)) continue;

                    string exeName = Path.GetFileName(resolved);
                    if (string.IsNullOrWhiteSpace(exeName)
                        || exeName.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    string? livePath = null;
                    if (pidsByPath.ContainsKey(resolved))
                    {
                        livePath = resolved;
                    }
                    else if (pathByExeName.TryGetValue(exeName, out string? altPath))
                    {
                        livePath = altPath;
                    }

                    if (livePath == null) continue;

                    string rawTip = (sub.GetValue("InitialTooltip") as string ?? string.Empty).Trim();
                    bool promoted = sub.GetValue("IsPromoted") is int promVal && promVal != 0;

                    if (!matchedByPath.TryGetValue(livePath, out var existing))
                    {
                        matchedByPath[livePath] = (rawTip, promoted);
                    }
                    else
                    {
                        string betterTip = rawTip.Length > existing.Tooltip.Length ? rawTip : existing.Tooltip;
                        matchedByPath[livePath] = (betterTip, existing.Promoted || promoted);
                    }
                }
                catch
                {
                    // Skip unreadable subkey
                }
            }

            foreach (var kv in matchedByPath)
            {
                string exePath = kv.Key;
                string rawTip = kv.Value.Tooltip;
                bool promoted = kv.Value.Promoted;
                var pids = pidsByPath[exePath];

                var (displayName, matchTokens) = ResolveMetadata(exePath, rawTip);
                string tooltip = !string.IsNullOrWhiteSpace(rawTip) && rawTip.Length >= 3
                    && !string.Equals(rawTip, displayName, StringComparison.OrdinalIgnoreCase)
                    ? rawTip
                    : displayName;

                aumidByPath.TryGetValue(exePath, out string? aumid);

                results.Add(new TrayAppEntry(
                    displayName,
                    tooltip,
                    rawTip,
                    exePath,
                    matchTokens,
                    pids[0],
                    pids,
                    aumid,
                    promoted));
            }
        }
        catch (Exception ex)
        {
            ShellLogger.Error("TrayAppsService.GetRunningTrayApps failed", ex);
        }

        return results
            .OrderByDescending(r => r.IsPromoted)
            .ThenBy(r => r.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Bridges left-click (InvokePattern) or right-click (IUIAutomationElement3.ShowContextMenu) directly
    /// to Windows 11's native NotifyItemIcon. Starts the popup watcher IN PARALLEL *before* ShowContextMenu()
    /// so synchronous TrackPopupMenu menus are immediately positioned at clickPointPx and pushed strictly
    /// above SertachUI's SystemTray drawer without blocking or timing out!
    /// </summary>
    public Task<bool> TriggerNativeTrayInteractionAsync(
        TrayAppEntry entry,
        bool rightClick,
        Win32Native.POINT clickPointPx,
        bool invertedLayout,
        bool isDarkTheme,
        Win32Native.RECT statusBarRectPx,
        Action<IntPtr>? onPopupDetected = null)
    {
        int opId = Interlocked.Increment(ref _interactionOpId);

        return Task.Run(() =>
        {
            bool watcherCancelled = false;
            var detectedSignal = new ManualResetEventSlim(false);

            try
            {
                var beforeVisible = SnapshotVisibleTopLevelWindows();

                IUIAutomationElement? targetIcon = null;
                IUIAutomationInvokePattern? chevronInvoke = null;
                IntPtr ovHwnd = IntPtr.Zero;
                bool usedOverflow = false;

                lock (_uiaLock)
                {
                    var uia = new CUIAutomation();
                    IntPtr trayHwnd = Win32Native.FindWindow("Shell_TrayWnd", null);
                    if (trayHwnd == IntPtr.Zero) return false;

                    IntPtr trayBridge = FindDesktopWindowContentBridge(trayHwnd);
                    if (trayBridge == IntPtr.Zero) return false;

                    var trayRoot = uia.ElementFromHandle(trayBridge);
                    if (trayRoot == null) return false;

                    // 1. Fast path: check promoted tray icons directly on Shell_TrayWnd (0ms overflow)
                    targetIcon = FindBestMatchingNotifyIcon(uia, trayRoot, entry);

                    // 2. Hidden overflow path: reuse ALREADY-OPEN overflow if present (never toggle it closed!)
                    if (targetIcon == null)
                    {
                        var chevron = FindOverflowChevron(uia, trayRoot);
                        chevronInvoke = chevron?.GetCurrentPattern(UIA_InvokePatternId) as IUIAutomationInvokePattern;

                        ovHwnd = FindVisibleOverflowWindow();
                        if (ovHwnd == IntPtr.Zero && chevronInvoke != null)
                        {
                            chevronInvoke.Invoke();
                            for (int attempt = 0; attempt < 30; attempt++)
                            {
                                ovHwnd = FindVisibleOverflowWindow();
                                if (ovHwnd != IntPtr.Zero) break;
                                Thread.Sleep(10);
                            }
                        }

                        if (ovHwnd != IntPtr.Zero)
                        {
                            usedOverflow = true;
                            MakeWindowInvisibleTemp(ovHwnd);
                            beforeVisible.Add(ovHwnd);

                            // Wait briefly for XAML Island children to hydrate if freshly spawned
                            for (int wait = 0; wait < 8; wait++)
                            {
                                IntPtr ovBridge = FindDesktopWindowContentBridge(ovHwnd);
                                if (ovBridge != IntPtr.Zero)
                                {
                                    var ovRoot = uia.ElementFromHandle(ovBridge);
                                    if (ovRoot != null)
                                    {
                                        targetIcon = FindBestMatchingNotifyIcon(uia, ovRoot, entry);
                                        if (targetIcon != null) break;
                                    }
                                }
                                Thread.Sleep(20);
                            }

                            if (targetIcon != null)
                            {
                                TryAlignOverflowIconToCursor(ovHwnd, targetIcon, clickPointPx);
                            }
                        }
                    }
                }

                if (targetIcon == null)
                {
                    if (usedOverflow && ovHwnd != IntPtr.Zero && Win32Native.IsWindowVisible(ovHwnd) && chevronInvoke != null)
                    {
                        try { chevronInvoke.Invoke(); } catch { }
                    }
                    ShellLogger.Info($"TrayAppsService: no UIA NotifyItemIcon match for '{entry.DisplayName}'.");
                    return false;
                }

                // Grant both Explorer and the target tray app (plus helper child processes) foreground permission
                // before invoking ShowContextMenu/Invoke so Win32 TrackPopupMenu and WinUI MenuFlyout never auto-dismiss!
                Win32Native.AllowSetForegroundWindow(Win32Native.ASFW_ANY);

                // CRITICAL: Start popup detector/positioner CONCURRENTLY *BEFORE* ShowContextMenu()
                // because Win32 TrackPopupMenu apps can block ShowContextMenu() synchronously!
                _ = Task.Run(() =>
                {
                    try
                    {
                        WatchAndRepositionSpawnedPopup(
                            beforeVisible,
                            entry,
                            clickPointPx,
                            invertedLayout,
                            isDarkTheme,
                            statusBarRectPx,
                            opId,
                            () => Volatile.Read(ref watcherCancelled),
                            popupHwnd =>
                            {
                                try { detectedSignal.Set(); } catch { }
                                if (opId == Volatile.Read(ref _interactionOpId))
                                {
                                    onPopupDetected?.Invoke(popupHwnd);
                                }
                            });
                    }
                    catch
                    {
                        // Ignore background watcher failure
                    }
                });

                ShellLogger.Info($"TrayAppsService: invoking {(rightClick ? "ShowContextMenu" : "Invoke")} for '{entry.DisplayName}' (overflow={usedOverflow}) at ({clickPointPx.X},{clickPointPx.Y})");
                bool invoked = ExecuteUiaAction(targetIcon, rightClick);

                if (!invoked)
                {
                    Volatile.Write(ref watcherCancelled, true);
                    if (usedOverflow && ovHwnd != IntPtr.Zero && Win32Native.IsWindowVisible(ovHwnd) && chevronInvoke != null)
                    {
                        try { chevronInvoke.Invoke(); } catch { }
                    }
                    return false;
                }

                if (!rightClick && usedOverflow && ovHwnd != IntPtr.Zero)
                {
                    Thread.Sleep(70);
                    if (Win32Native.IsWindowVisible(ovHwnd) && chevronInvoke != null)
                    {
                        try { chevronInvoke.Invoke(); } catch { }
                    }
                }

                // Wait briefly until popup is detected (if ShowContextMenu returned asynchronously),
                // but return right away once detected so settle checks continue silently in background.
                if (rightClick && !detectedSignal.IsSet)
                {
                    detectedSignal.Wait(TimeSpan.FromMilliseconds(450));
                }

                return true;
            }
            catch (Exception ex)
            {
                Volatile.Write(ref watcherCancelled, true);
                ShellLogger.Error("TrayAppsService.TriggerNativeTrayInteractionAsync failed", ex);
                return false;
            }
        });
    }

    public void EnsureOverflowClosedAsync()
    {
        _ = Task.Run(() =>
        {
            try
            {
                IntPtr ovHwnd = FindVisibleOverflowWindow();
                if (ovHwnd == IntPtr.Zero) return;

                lock (_uiaLock)
                {
                    var uia = new CUIAutomation();
                    IntPtr trayHwnd = Win32Native.FindWindow("Shell_TrayWnd", null);
                    if (trayHwnd == IntPtr.Zero) return;
                    IntPtr trayBridge = FindDesktopWindowContentBridge(trayHwnd);
                    if (trayBridge == IntPtr.Zero) return;
                    var trayRoot = uia.ElementFromHandle(trayBridge);
                    var chevron = trayRoot != null ? FindOverflowChevron(uia, trayRoot) : null;
                    if (chevron?.GetCurrentPattern(UIA_InvokePatternId) is IUIAutomationInvokePattern inv
                        && FindVisibleOverflowWindow() != IntPtr.Zero)
                    {
                        inv.Invoke();
                    }
                }
            }
            catch
            {
                // Ignore cleanup failure
            }
        });
    }

    private static HashSet<IntPtr> SnapshotVisibleTopLevelWindows()
    {
        var set = new HashSet<IntPtr>();
        Win32Native.EnumWindows((h, _) =>
        {
            // Exclude cloaked windows so pre-created XAML/WinUI/Electron tray popups
            // are immediately detected the instant they uncloak on right-click!
            if (Win32Native.IsWindowVisible(h) && !IsWindowCloaked(h))
            {
                set.Add(h);
            }
            return true;
        }, IntPtr.Zero);
        return set;
    }

    private static bool IsWindowCloaked(IntPtr hwnd)
    {
        return Win32Native.DwmGetWindowAttribute(
            hwnd,
            Win32Native.DWMWA_CLOAKED,
            out int cloaked,
            sizeof(int)) == 0 && cloaked != 0;
    }

    private static void TryAlignOverflowIconToCursor(
        IntPtr ovHwnd,
        IUIAutomationElement targetIcon,
        Win32Native.POINT clickPt)
    {
        try
        {
            var iconRect = targetIcon.CurrentBoundingRectangle;
            if (iconRect.right <= iconRect.left || iconRect.bottom <= iconRect.top) return;
            if (!Win32Native.GetWindowRect(ovHwnd, out var ovRc)) return;

            int iconCenterX = (iconRect.left + iconRect.right) / 2;
            int iconCenterY = (iconRect.top + iconRect.bottom) / 2;
            int dx = clickPt.X - iconCenterX;
            int dy = clickPt.Y - iconCenterY;

            if (Math.Abs(dx) < 3 && Math.Abs(dy) < 3) return;

            var screen = MonitorService.GetTargetMonitor().Bounds;

            int newX = Math.Clamp(ovRc.Left + dx, screen.Left - 240, screen.Right - 40);
            int newY = Math.Clamp(ovRc.Top + dy, screen.Top - 40, screen.Bottom - 40);

            Win32Native.SetWindowPos(
                ovHwnd,
                IntPtr.Zero,
                newX,
                newY,
                0,
                0,
                Win32Native.SWP_NOSIZE | Win32Native.SWP_NOZORDER | Win32Native.SWP_NOACTIVATE);

            // Allow XAML Island 1 composition frame so NOTIFYICON_VERSION_4 receives clickPt natively
            Thread.Sleep(15);
        }
        catch
        {
            // Safe fallback: concurrent popup watcher still snaps the spawned popup to clickPt
        }
    }

    private void WatchAndRepositionSpawnedPopup(
        HashSet<IntPtr> beforeVisible,
        TrayAppEntry entry,
        Win32Native.POINT clickPt,
        bool invertedLayout,
        bool isDarkTheme,
        Win32Native.RECT statusBarRectPx,
        int opId,
        Func<bool> isCancelled,
        Action<IntPtr> onDetected)
    {
        var pidSet = new HashSet<uint>(entry.AllPids.Select(p => (uint)p));
        IntPtr foundPopup = IntPtr.Zero;
        bool isWin32Menu = false;
        bool isXamlPopup = false;
        string foundClass = string.Empty;

        // Fast 8ms poll up to ~1200ms running IN PARALLEL with ShowContextMenu()
        for (int attempt = 0; attempt < 150; attempt++)
        {
            if (isCancelled() || opId != Volatile.Read(ref _interactionOpId)) return;

            IntPtr candidate = FindNewlySpawnedPopup(beforeVisible, pidSet, out bool win32Menu, out bool xamlPopup, out string cls);
            if (candidate != IntPtr.Zero)
            {
                foundPopup = candidate;
                isWin32Menu = win32Menu;
                isXamlPopup = xamlPopup;
                foundClass = cls;
                break;
            }
            Thread.Sleep(8);
        }

        if (foundPopup == IntPtr.Zero)
        {
            ShellLogger.Info($"TrayAppsService: no popup HWND detected for '{entry.DisplayName}'.");
            return;
        }

        Win32Native.GetWindowRect(foundPopup, out var initialRc);
        ShellLogger.Info($"TrayAppsService: detected popup 0x{foundPopup.ToInt64():X} cls='{foundClass}' win32={isWin32Menu} xaml={isXamlPopup} rect=({initialRc.Left},{initialRc.Top},{initialRc.Right},{initialRc.Bottom})");

        // Notify StatusFlyoutWindow IMMEDIATELY so it locks onto this popup HWND before any settle delays
        onDetected(foundPopup);

        // CRITICAL: WinUI / UWP XAML Island popups (Xaml_WindowedPopupClass) light-dismiss IMMEDIATELY
        // if an external process calls SetWindowPos on them! Because TryAlignOverflowIconToCursor already
        // positioned the icon at clickPt, XAML popups natively open right next to the cursor untouched.
        if (isXamlPopup)
        {
            return;
        }

        ApplyPopupPositionAndChrome(foundPopup, isWin32Menu, clickPt, invertedLayout, isDarkTheme, statusBarRectPx, firstPass: true);

        // Gently re-assert only if dynamic Electron/Qt/Flutter menus resize or jump back to bottom-right
        int[] settleDelays = { 25, 65, 130 };
        foreach (int ms in settleDelays)
        {
            Thread.Sleep(ms);
            if (isCancelled() || opId != Volatile.Read(ref _interactionOpId)) break;
            if (!Win32Native.IsWindow(foundPopup) || !Win32Native.IsWindowVisible(foundPopup) || IsWindowCloaked(foundPopup)) break;
            ApplyPopupPositionAndChrome(foundPopup, isWin32Menu, clickPt, invertedLayout, isDarkTheme, statusBarRectPx, firstPass: false);
        }
    }

    private IntPtr FindNewlySpawnedPopup(
        HashSet<IntPtr> beforeVisible,
        HashSet<uint> appPids,
        out bool isWin32Menu,
        out bool isXamlPopup,
        out string matchedClass)
    {
        IntPtr win32MenuCandidate = IntPtr.Zero;
        IntPtr xamlPopupCandidate = IntPtr.Zero;
        IntPtr ownedPopupCandidate = IntPtr.Zero;
        string ownedPopupClass = string.Empty;
        IntPtr foregroundRelatedCandidate = IntPtr.Zero;
        string foregroundRelatedClass = string.Empty;
        IntPtr fallbackPopupCandidate = IntPtr.Zero;
        string fallbackPopupClass = string.Empty;

        IntPtr fgHwnd = Win32Native.GetForegroundWindow();
        uint fgPid = 0;
        if (fgHwnd != IntPtr.Zero)
        {
            Win32Native.GetWindowThreadProcessId(fgHwnd, out fgPid);
        }

        Win32Native.EnumWindows((h, _) =>
        {
            if (beforeVisible.Contains(h) || !Win32Native.IsWindowVisible(h) || IsWindowCloaked(h)) return true;

            Win32Native.GetWindowThreadProcessId(h, out uint pid);
            if (pid == 0 || pid == _ownPid) return true;

            var clsSb = new StringBuilder(128);
            Win32Native.GetClassName(h, clsSb, clsSb.Capacity);
            string cls = clsSb.ToString();

            if (cls.Equals("TopLevelWindowForOverflowXamlIsland", StringComparison.Ordinal)
                || cls.Equals("Shell_TrayWnd", StringComparison.Ordinal)
                || cls.Equals("Shell_SecondaryTrayWnd", StringComparison.Ordinal)
                || cls.Equals("TrayWindow", StringComparison.Ordinal)
                || cls.Equals("tooltips_class32", StringComparison.OrdinalIgnoreCase)
                || cls.Equals("Progman", StringComparison.Ordinal)
                || cls.Equals("WorkerW", StringComparison.Ordinal))
            {
                return true;
            }

            if (!Win32Native.GetWindowRect(h, out var rc)) return true;
            int w = rc.Right - rc.Left;
            int hPx = rc.Bottom - rc.Top;
            // Require >= 85px width so tiny 40x40 / 50x50 XAML anchor host windows are never mistaken for menus
            if (w < 85 || hPx < 28 || w > 760 || hPx > 960) return true;

            // Priority 1: Classic Win32 context menu (#32768) — any PID (handles child/helper processes too!)
            if (cls == "#32768")
            {
                win32MenuCandidate = h;
                return false;
            }

            // Priority 2: Native WinUI / UWP XAML Island flyout menu (Xaml_WindowedPopupClass)
            if (cls.Equals("Xaml_WindowedPopupClass", StringComparison.Ordinal))
            {
                if (xamlPopupCandidate == IntPtr.Zero) xamlPopupCandidate = h;
                return true;
            }

            // Priority 3: Direct popup owned by the app's PID or known popup/menu classes
            if (appPids.Contains(pid)
                || cls.Contains("Popup", StringComparison.OrdinalIgnoreCase)
                || cls.Contains("Menu", StringComparison.OrdinalIgnoreCase)
                || cls.Contains("DropDown", StringComparison.OrdinalIgnoreCase)
                || cls.Contains("Flyout", StringComparison.OrdinalIgnoreCase))
            {
                if (ownedPopupCandidate == IntPtr.Zero)
                {
                    ownedPopupCandidate = h;
                    ownedPopupClass = cls;
                }
                return true;
            }

            // Priority 4: Popup belonging to foreground helper process or owned by hidden notify foreground window (MSDN Q135788)
            if (h == fgHwnd
                || (fgPid != 0 && fgPid != _ownPid && pid == fgPid)
                || (fgHwnd != IntPtr.Zero && Win32Native.GetWindow(h, Win32Native.GW_OWNER) == fgHwnd))
            {
                if (foregroundRelatedCandidate == IntPtr.Zero)
                {
                    foregroundRelatedCandidate = h;
                    foregroundRelatedClass = cls;
                }
                return true;
            }

            // Priority 5: Any newly spawned top-level popup/tool/topmost window (catches Qt/Electron/Flutter helper procs)
            long style = Win32Native.GetWindowLongPtr(h, Win32Native.GWL_STYLE).ToInt64();
            long exStyle = Win32Native.GetWindowLongPtr(h, Win32Native.GWL_EXSTYLE).ToInt64();
            bool looksLikePopup = (style & Win32Native.WS_POPUP) != 0
                || (exStyle & Win32Native.WS_EX_TOPMOST) != 0
                || (exStyle & Win32Native.WS_EX_TOOLWINDOW) != 0;
            if (looksLikePopup && fallbackPopupCandidate == IntPtr.Zero)
            {
                fallbackPopupCandidate = h;
                fallbackPopupClass = cls;
            }

            return true;
        }, IntPtr.Zero);

        if (win32MenuCandidate != IntPtr.Zero)
        {
            isWin32Menu = true;
            isXamlPopup = false;
            matchedClass = "#32768";
            return win32MenuCandidate;
        }
        if (xamlPopupCandidate != IntPtr.Zero)
        {
            isWin32Menu = false;
            isXamlPopup = true;
            matchedClass = "Xaml_WindowedPopupClass";
            return xamlPopupCandidate;
        }
        if (ownedPopupCandidate != IntPtr.Zero)
        {
            isWin32Menu = false;
            isXamlPopup = false;
            matchedClass = ownedPopupClass;
            return ownedPopupCandidate;
        }
        if (foregroundRelatedCandidate != IntPtr.Zero)
        {
            isWin32Menu = false;
            isXamlPopup = false;
            matchedClass = foregroundRelatedClass;
            return foregroundRelatedCandidate;
        }
        isWin32Menu = false;
        isXamlPopup = false;
        matchedClass = fallbackPopupClass;
        return fallbackPopupCandidate;
    }

    private static void ApplyPopupPositionAndChrome(
        IntPtr hwnd,
        bool isWin32Menu,
        Win32Native.POINT clickPt,
        bool invertedLayout,
        bool isDarkTheme,
        Win32Native.RECT statusBarRectPx,
        bool firstPass)
    {
        if (!Win32Native.GetWindowRect(hwnd, out var rc)) return;
        int w = rc.Right - rc.Left;
        int h = rc.Bottom - rc.Top;
        if (w < 60 || h < 24) return;

        var mon = MonitorService.GetTargetMonitor();
        var screen = mon.Bounds;
        double dpiScale = mon.DpiScaleX;
        if (dpiScale <= 0.5 || dpiScale > 4.0) dpiScale = 1.0;

        int pad = (int)Math.Round(10 * dpiScale);
        int cursorOffset = Math.Max(2, (int)Math.Round(2 * dpiScale));
        int statusBottom = statusBarRectPx.Bottom > statusBarRectPx.Top
            ? statusBarRectPx.Bottom
            : (screen.Top + (int)Math.Round(AppBarManager.TopBarDipHeight * dpiScale));
        int statusTop = statusBarRectPx.Bottom > statusBarRectPx.Top
            ? statusBarRectPx.Top
            : (screen.Bottom - (int)Math.Round(AppBarManager.TopBarDipHeight * dpiScale));

        int safeTop = invertedLayout ? (screen.Top + pad) : (statusBottom + pad);
        int safeBottom = invertedLayout ? (statusTop - pad) : (screen.Bottom - pad);

        // Anchor cleanly near where the user clicked with slight cursor clearance (avoiding right-edge overflow)
        int targetX = clickPt.X + cursorOffset + w + pad <= screen.Right
            ? clickPt.X + cursorOffset
            : clickPt.X - w - cursorOffset;
        targetX = Math.Clamp(targetX, screen.Left + pad, Math.Max(screen.Left + pad, screen.Right - w - pad));

        // In Standart Mod (top bar): open cleanly downward from clickPt (clamped below Status Bar)
        // In Ters Mod (bottom bar): open cleanly upward from clickPt (clamped above Status Bar)
        int targetY = invertedLayout
            ? clickPt.Y - h - cursorOffset
            : clickPt.Y + cursorOffset;
        targetY = Math.Clamp(targetY, safeTop, Math.Max(safeTop, safeBottom - h));

        // Check if popup ALREADY spawned cleanly near clickPt and inside the safe viewport
        bool inSafeViewport = rc.Left >= screen.Left
            && rc.Right <= screen.Right
            && rc.Top >= safeTop - 4
            && rc.Bottom <= safeBottom + 4;
        bool alreadyNearClick = inSafeViewport
            && Math.Abs(rc.Left - targetX) <= (int)Math.Round(90 * dpiScale)
            && Math.Abs(rc.Top - targetY) <= (int)Math.Round(90 * dpiScale);

        if (!alreadyNearClick)
        {
            Win32Native.SetWindowPos(
                hwnd,
                Win32Native.HWND_TOPMOST,
                targetX,
                targetY,
                0,
                0,
                Win32Native.SWP_NOSIZE | Win32Native.SWP_NOACTIVATE);
        }
        else if (firstPass)
        {
            // Already cleanly positioned -> only ensure Z-order stays strictly above StatusFlyoutWindow
            Win32Native.SetWindowPos(
                hwnd,
                Win32Native.HWND_TOPMOST,
                0,
                0,
                0,
                0,
                Win32Native.SWP_NOMOVE | Win32Native.SWP_NOSIZE | Win32Native.SWP_NOACTIVATE);
        }

        // Align classic Win32 menu (#32768) chrome with SertachUI's rounded corners & theme
        if (firstPass && isWin32Menu)
        {
            int darkMode = isDarkTheme ? 1 : 0;
            Win32Native.DwmSetWindowAttribute(hwnd, Win32Native.DWMWA_USE_IMMERSIVE_DARK_MODE, ref darkMode, sizeof(int));

            int corner = Win32Native.DWMWCP_ROUND;
            Win32Native.DwmSetWindowAttribute(hwnd, Win32Native.DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int));

            int borderColor = isDarkTheme ? 0x003D3D3D : 0x00D6D6D6;
            Win32Native.DwmSetWindowAttribute(hwnd, Win32Native.DWMWA_BORDER_COLOR, ref borderColor, sizeof(int));
        }
    }

    private static bool ExecuteUiaAction(IUIAutomationElement element, bool rightClick)
    {
        if (rightClick)
        {
            if (element is IUIAutomationElement3 el3)
            {
                el3.ShowContextMenu();
                return true;
            }
            return false;
        }

        if (element.GetCurrentPattern(UIA_InvokePatternId) is IUIAutomationInvokePattern inv)
        {
            inv.Invoke();
            return true;
        }
        return false;
    }

    private static IUIAutomationElement? FindOverflowChevron(CUIAutomation uia, IUIAutomationElement trayRoot)
    {
        var cond = uia.CreatePropertyCondition(UIA_AutomationIdPropertyId, "SystemTrayIcon");
        var all = trayRoot.FindAll(TreeScope.TreeScope_Descendants, cond);
        if (all == null) return null;

        for (int i = 0; i < all.Length; i++)
        {
            var el = all.GetElement(i);
            if (el == null) continue;
            if (string.Equals(el.CurrentClassName, "SystemTray.NormalButton", StringComparison.Ordinal))
            {
                return el;
            }
        }
        return null;
    }

    private static IUIAutomationElement? FindBestMatchingNotifyIcon(
        CUIAutomation uia,
        IUIAutomationElement containerRoot,
        TrayAppEntry entry)
    {
        var cond = uia.CreatePropertyCondition(UIA_AutomationIdPropertyId, "NotifyItemIcon");
        var all = containerRoot.FindAll(TreeScope.TreeScope_Descendants, cond);
        if (all == null) return null;

        IUIAutomationElement? bestEl = null;
        int bestScore = 0;

        for (int i = 0; i < all.Length; i++)
        {
            var el = all.GetElement(i);
            if (el == null) continue;

            string name = (el.CurrentName ?? string.Empty).Replace("\r", " ").Replace("\n", " ").Trim();
            if (string.IsNullOrEmpty(name)) continue;

            int score = ScoreUiaNameMatch(entry, name);
            if (score > bestScore)
            {
                bestScore = score;
                bestEl = el;
            }
        }

        return bestScore >= 35 ? bestEl : null;
    }

    private static int ScoreUiaNameMatch(TrayAppEntry entry, string uiaName)
    {
        int score = 0;
        string normUia = uiaName.Trim();

        if (!string.IsNullOrWhiteSpace(entry.RawTooltip) && entry.RawTooltip.Length >= 3)
        {
            if (normUia.Equals(entry.RawTooltip, StringComparison.OrdinalIgnoreCase)) return 120;
            if (normUia.Contains(entry.RawTooltip, StringComparison.OrdinalIgnoreCase)) score = Math.Max(score, 95);
        }

        if (!string.IsNullOrWhiteSpace(entry.DisplayName) && entry.DisplayName.Length >= 3)
        {
            if (normUia.Equals(entry.DisplayName, StringComparison.OrdinalIgnoreCase)) return 115;
            if (normUia.Contains(entry.DisplayName, StringComparison.OrdinalIgnoreCase)) score = Math.Max(score, 90);
            if (entry.DisplayName.Contains(normUia, StringComparison.OrdinalIgnoreCase) && normUia.Length >= 4)
            {
                score = Math.Max(score, 80);
            }
        }

        int tokenHits = 0;
        foreach (string token in entry.MatchTokens)
        {
            if (token.Length < 3) continue;
            if (normUia.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                tokenHits++;
                score = Math.Max(score, token.Length >= 6 ? 70 : 50);
            }
        }

        if (tokenHits >= 2) score = Math.Max(score, 85);

        // Localized Windows Security notification tray exe fallback (e.g., Turkish "Windows Güvenliği")
        if (score == 0
            && entry.ExecutablePath.EndsWith("SecurityHealthSystray.exe", StringComparison.OrdinalIgnoreCase)
            && (normUia.Contains("Windows", StringComparison.OrdinalIgnoreCase)
                || normUia.Contains("Security", StringComparison.OrdinalIgnoreCase)
                || normUia.Contains("Güvenli", StringComparison.OrdinalIgnoreCase)))
        {
            score = 65;
        }

        return score;
    }

    private static IntPtr FindVisibleOverflowWindow()
    {
        IntPtr found = IntPtr.Zero;
        Win32Native.EnumWindows((h, _) =>
        {
            if (!Win32Native.IsWindowVisible(h)) return true;
            var sb = new StringBuilder(128);
            Win32Native.GetClassName(h, sb, sb.Capacity);
            if (sb.ToString().Equals("TopLevelWindowForOverflowXamlIsland", StringComparison.Ordinal))
            {
                found = h;
                return false;
            }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    private static IntPtr FindDesktopWindowContentBridge(IntPtr parent)
    {
        IntPtr found = IntPtr.Zero;
        Win32Native.EnumChildWindows(parent, (h, _) =>
        {
            var sb = new StringBuilder(128);
            Win32Native.GetClassName(h, sb, sb.Capacity);
            if (sb.ToString().Equals("Windows.UI.Composition.DesktopWindowContentBridge", StringComparison.Ordinal))
            {
                found = h;
                return false;
            }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    private static void MakeWindowInvisibleTemp(IntPtr hwnd)
    {
        long ex = Win32Native.GetWindowLongPtr(hwnd, Win32Native.GWL_EXSTYLE).ToInt64();
        Win32Native.SetWindowLongPtr(
            hwnd,
            Win32Native.GWL_EXSTYLE,
            new IntPtr(ex | Win32Native.WS_EX_LAYERED | Win32Native.WS_EX_TRANSPARENT));
        Win32Native.SetLayeredWindowAttributes(hwnd, 0, 0, Win32Native.LWA_ALPHA);
    }

    public ImageSource? GetTrayAppIcon(TrayAppEntry entry)
    {
        if (_iconCache.TryGetValue(entry.ExecutablePath, out var cached))
        {
            return cached;
        }

        ImageSource? icon = null;

        if (entry.ExecutablePath.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase))
        {
            icon = TryDataUrlToBitmapSource(_iconExtractor.GetIconInfoForFile(entry.ExecutablePath).DataUrl);
        }

        if (icon == null)
        {
            icon = TryExtractSystemImageListIcon(entry.ExecutablePath);
        }

        if (icon == null)
        {
            icon = TryDataUrlToBitmapSource(_iconExtractor.GetIconInfoForFile(entry.ExecutablePath).DataUrl);
        }

        if (_iconCache.TryAdd(entry.ExecutablePath, icon))
        {
            _iconCacheOrder.Enqueue(entry.ExecutablePath);
        }
        while (_iconCache.Count > MaxIconCacheEntries && _iconCacheOrder.TryDequeue(out string? oldestPath))
        {
            _iconCache.Remove(oldestPath);
        }
        return icon;
    }

    public bool ActivateOrWakeApp(TrayAppEntry entry)
    {
        var pidSet = new HashSet<uint>(entry.AllPids.Select(p => (uint)p));
        IntPtr visibleCandidate = IntPtr.Zero;
        IntPtr hiddenCandidate = IntPtr.Zero;

        Win32Native.EnumWindows((hwnd, _) =>
        {
            Win32Native.GetWindowThreadProcessId(hwnd, out uint pid);
            if (!pidSet.Contains(pid)) return true;

            long ex = Win32Native.GetWindowLongPtr(hwnd, Win32Native.GWL_EXSTYLE).ToInt64();
            if ((ex & Win32Native.WS_EX_TOOLWINDOW) != 0) return true;

            var sb = new StringBuilder(128);
            int len = Win32Native.GetWindowText(hwnd, sb, sb.Capacity);
            if (len <= 0) return true;

            if (Win32Native.IsWindowVisible(hwnd))
            {
                visibleCandidate = hwnd;
                return false;
            }

            if (hiddenCandidate == IntPtr.Zero)
            {
                hiddenCandidate = hwnd;
            }
            return true;
        }, IntPtr.Zero);

        IntPtr targetHwnd = visibleCandidate != IntPtr.Zero ? visibleCandidate : hiddenCandidate;
        if (targetHwnd != IntPtr.Zero)
        {
            Win32Native.ShowWindow(targetHwnd, Win32Native.IsIconic(targetHwnd) ? Win32Native.SW_RESTORE : Win32Native.SW_SHOW);
            Win32Native.SetForegroundWindow(targetHwnd);
            return true;
        }

        if (!string.IsNullOrWhiteSpace(entry.AppUserModelId))
        {
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"shell:AppsFolder\\{entry.AppUserModelId}",
                    UseShellExecute = true,
                });
                return true;
            }
            catch
            {
                // Fall through
            }
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = entry.ExecutablePath,
                UseShellExecute = true,
            });
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static void CloseApp(TrayAppEntry entry)
    {
        var pidSet = new HashSet<uint>(entry.AllPids.Select(p => (uint)p));

        Win32Native.EnumWindows((hwnd, _) =>
        {
            Win32Native.GetWindowThreadProcessId(hwnd, out uint pid);
            if (pidSet.Contains(pid))
            {
                Win32Native.PostMessage(hwnd, Win32Native.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
            }
            return true;
        }, IntPtr.Zero);

        foreach (int pid in entry.AllPids)
        {
            try
            {
                using var proc = Process.GetProcessById(pid);
                if (!proc.HasExited)
                {
                    if (!proc.CloseMainWindow())
                    {
                        proc.Kill();
                    }
                    else if (!proc.WaitForExit(350))
                    {
                        proc.Kill();
                    }
                }
            }
            catch
            {
                // Ignore access denied / already exited
            }
        }
    }

    private static string ResolveKnownFolderPath(string rawPath)
    {
        string trimmed = rawPath.Trim().Trim('"');
        if (!trimmed.StartsWith("{", StringComparison.Ordinal)) return trimmed;

        int closeIdx = trimmed.IndexOf('}');
        if (closeIdx <= 1) return trimmed;

        if (Guid.TryParse(trimmed.Substring(0, closeIdx + 1), out Guid folderGuid))
        {
            if (Win32Native.SHGetKnownFolderPath(ref folderGuid, 0, IntPtr.Zero, out IntPtr ppsz) == 0
                && ppsz != IntPtr.Zero)
            {
                try
                {
                    string? baseDir = Marshal.PtrToStringUni(ppsz);
                    if (!string.IsNullOrWhiteSpace(baseDir))
                    {
                        string remainder = trimmed.Substring(closeIdx + 1).TrimStart('\\', '/');
                        return Path.Combine(baseDir, remainder);
                    }
                }
                finally
                {
                    Win32Native.CoTaskMemFree(ppsz);
                }
            }
        }

        return trimmed;
    }

    private static (string DisplayName, string[] MatchTokens) ResolveMetadata(string exePath, string rawTooltip)
    {
        string cleanedTip = rawTooltip.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault()?.Trim() ?? string.Empty;

        string? desc = null;
        string? product = null;
        try
        {
            var vi = FileVersionInfo.GetVersionInfo(exePath);
            desc = vi.FileDescription?.Trim();
            product = vi.ProductName?.Trim();
        }
        catch
        {
            // Ignore metadata read errors
        }

        string fileStem = Path.GetFileNameWithoutExtension(exePath);
        if (fileStem.EndsWith(".Root", StringComparison.OrdinalIgnoreCase))
        {
            fileStem = fileStem.Substring(0, fileStem.Length - 5);
        }

        string? parentDir = Path.GetFileName(Path.GetDirectoryName(exePath));

        string displayName;
        if (!string.IsNullOrWhiteSpace(cleanedTip)
            && cleanedTip.Length >= 4
            && cleanedTip.Length <= 42
            && !cleanedTip.Contains(":\\", StringComparison.Ordinal))
        {
            int dashIdx = cleanedTip.IndexOf(" - ", StringComparison.Ordinal);
            displayName = dashIdx >= 3 ? cleanedTip.Substring(0, dashIdx).Trim() : cleanedTip;
        }
        else if (!string.IsNullOrWhiteSpace(product)
            && !product.Equals("Microsoft® Windows® Operating System", StringComparison.OrdinalIgnoreCase)
            && !product.Equals("Operating System", StringComparison.OrdinalIgnoreCase)
            && product.Length <= 40)
        {
            displayName = product;
        }
        else if (!string.IsNullOrWhiteSpace(desc) && desc.Length <= 42)
        {
            displayName = desc;
        }
        else
        {
            displayName = fileStem;
        }

        var tokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void AddTokensFrom(string? src)
        {
            if (string.IsNullOrWhiteSpace(src)) return;
            foreach (string part in src.Split(new[] { ' ', '-', '_', '.', '(', ')', '/', '\\' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (part.Length >= 3
                    && !part.Equals("exe", StringComparison.OrdinalIgnoreCase)
                    && !part.Equals("app", StringComparison.OrdinalIgnoreCase)
                    && !part.Equals("the", StringComparison.OrdinalIgnoreCase)
                    && !part.Equals("microsoft", StringComparison.OrdinalIgnoreCase)
                    && !part.Equals("windows", StringComparison.OrdinalIgnoreCase)
                    && !part.Equals("client", StringComparison.OrdinalIgnoreCase)
                    && !part.Equals("service", StringComparison.OrdinalIgnoreCase)
                    && !part.Equals("services", StringComparison.OrdinalIgnoreCase)
                    && !part.Equals("system32", StringComparison.OrdinalIgnoreCase)
                    && !part.Equals("program", StringComparison.OrdinalIgnoreCase)
                    && !part.Equals("files", StringComparison.OrdinalIgnoreCase))
                {
                    tokens.Add(part);
                }
            }
        }

        AddTokensFrom(cleanedTip);
        AddTokensFrom(displayName);
        AddTokensFrom(product);
        AddTokensFrom(desc);
        AddTokensFrom(fileStem);
        AddTokensFrom(parentDir);

        return (displayName, tokens.ToArray());
    }

    private static string? TryGetProcessAumid(uint pid)
    {
        IntPtr hProc = Win32Native.OpenProcess(Win32Native.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (hProc == IntPtr.Zero) return null;
        try
        {
            uint len = 256;
            var sb = new StringBuilder((int)len);
            if (Win32Native.GetApplicationUserModelId(hProc, ref len, sb) == 0 && sb.Length > 0)
            {
                return sb.ToString();
            }
        }
        catch
        {
            // Not packaged UWP/MSIX
        }
        finally
        {
            Win32Native.CloseHandle(hProc);
        }
        return null;
    }

    private static ImageSource? TryExtractSystemImageListIcon(string path)
    {
        if (!File.Exists(path)) return null;
        try
        {
            IntPtr idxRes = Win32Native.SHGetFileInfo(
                path,
                0,
                out var shfi,
                (uint)Marshal.SizeOf<Win32Native.SHFILEINFO>(),
                Win32Native.SHGFI_SYSICONINDEX);

            if (idxRes != IntPtr.Zero)
            {
                Guid iid = typeof(Win32Native.IImageList).GUID;
                if (Win32Native.SHGetImageList(Win32Native.SHIL_EXTRALARGE, ref iid, out var imageList) == 0
                    && imageList != null)
                {
                    IntPtr hIcon = IntPtr.Zero;
                    try
                    {
                        if (imageList.GetIcon(shfi.iIcon, Win32Native.ILD_TRANSPARENT, out hIcon) == 0
                            && hIcon != IntPtr.Zero)
                        {
                            var bmp = Imaging.CreateBitmapSourceFromHIcon(
                                hIcon,
                                Int32Rect.Empty,
                                BitmapSizeOptions.FromEmptyOptions());
                            bmp.Freeze();
                            return bmp;
                        }
                    }
                    finally
                    {
                        if (hIcon != IntPtr.Zero) Win32Native.DestroyIcon(hIcon);
                        if (Marshal.IsComObject(imageList)) Marshal.ReleaseComObject(imageList);
                    }
                }
            }
        }
        catch
        {
            // Fallback handled by caller
        }
        return null;
    }

    private static ImageSource? TryDataUrlToBitmapSource(string? dataUrl)
    {
        if (string.IsNullOrWhiteSpace(dataUrl)) return null;
        int comma = dataUrl.IndexOf(',');
        if (comma < 0) return null;
        try
        {
            byte[] bytes = Convert.FromBase64String(dataUrl.Substring(comma + 1));
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = new MemoryStream(bytes);
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }
}
