using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using HarmonyShell.Models;
using HarmonyShell.Native;
using Microsoft.Win32;
using PowerLineStatus = System.Windows.Forms.PowerLineStatus;

namespace HarmonyShell.Services;

internal enum IslandHudKind
{
    Volume,
    Brightness,
    BatteryCharging,
    BatteryDischarging,
    BatteryFull,
    BatteryLow,
    AudioDevice,
    UsbConnected,
    UsbRemoved,
    WifiConnected,
    WifiDisconnected,
    ClipboardImage,
    ClipboardText,
    ClipboardFiles,
    CapsLock,
    DownloadComplete,
}

internal sealed record IslandHudNotification(
    IslandHudKind Kind,
    string Title,
    string? Subtitle = null,
    int? Percent = null,
    bool Flag = false,
    int DurationMs = 2200,
    string? ActionLabel = null,
    Action? OnClickAction = null,
    BitmapSource? PreviewThumbnail = null);

/// <summary>
/// 100% event-driven system watcher that powers Dynamic Island animated HUD notifications
/// with zero idle CPU polling: CoreAudio callbacks (volume/mute + Bluetooth/headphone switching),
/// WMI brightness events, WM_POWERBROADCAST (charging/low battery), WM_DEVICECHANGE (USB drives),
/// NetworkChange (Wi-Fi/Ethernet), WM_CLIPBOARDUPDATE (screenshot/clipboard), and Caps Lock hook.
/// </summary>
internal sealed class IslandEventMonitor : IDisposable
{
    private readonly Dispatcher _dispatcher;
    private readonly SystemStatusService _systemStatus;
    private readonly DispatcherTimer _clipboardDebounceTimer;
    private readonly DispatcherTimer _networkDebounceTimer;
    private readonly Win32Native.LowLevelKeyboardProc _capsHookProc;
    private readonly DateTime _startedUtc = DateTime.UtcNow;

    private HwndSource? _messageSource;
    private IntPtr _msgHwnd;
    private bool _clipboardRegistered;
    private IntPtr _capsHook = IntPtr.Zero;
    private Thread? _brightnessThread;
    private volatile bool _stopBrightnessThread;

    private ShellSettingsDto _settings;
    private bool _started;
    private bool _disposed;

    // State deduplication baselines (prevents duplicate or startup-burst HUDs)
    private int _lastVolume = -1;
    private bool _lastMuted;
    private DateTime _lastAudioDeviceEventUtc = DateTime.MinValue;
    private string _lastAudioDeviceName = string.Empty;
    private int _lastBrightness = -1;
    private bool _hasBatteryBaseline;
    private bool _lastCharging;
    private int _lastBatteryPercent = -1;
    private bool _low15Notified;
    private bool _low10Notified;
    private bool _fullNotified;
    private bool _hasNetworkBaseline;
    private bool _lastNetConnected;
    private string _lastNetType = string.Empty;
    private string _lastNetSsid = string.Empty;

    public event Action<IslandHudNotification>? HudRequested;

    public IslandEventMonitor(
        Dispatcher dispatcher,
        SystemStatusService systemStatus,
        ShellSettingsDto initialSettings)
    {
        _dispatcher = dispatcher;
        _systemStatus = systemStatus;
        _settings = initialSettings;
        _capsHookProc = OnLowLevelKeyboard;

        _clipboardDebounceTimer = new DispatcherTimer(DispatcherPriority.Background, dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(150),
        };
        _clipboardDebounceTimer.Tick += (_, _) =>
        {
            _clipboardDebounceTimer.Stop();
            ProcessClipboardUpdate();
        };

        _networkDebounceTimer = new DispatcherTimer(DispatcherPriority.Background, dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(850),
        };
        _networkDebounceTimer.Tick += (_, _) =>
        {
            _networkDebounceTimer.Stop();
            ProcessNetworkChange();
        };
    }

    public void Start()
    {
        if (_started || _disposed) return;
        _started = true;

        // Capture initial baselines silently so startup never triggers false HUDs
        CaptureInitialBaselines();

        // Create invisible top-level tool window (message-only windows do NOT receive WM_DEVICECHANGE / WM_POWERBROADCAST broadcasts)
        var parameters = new HwndSourceParameters("HarmonyShell_EventSink")
        {
            Width = 0,
            Height = 0,
            ParentWindow = IntPtr.Zero,
            WindowStyle = unchecked((int)0x80000000), // WS_POPUP, never shown
            ExtendedWindowStyle = Win32Native.WS_EX_TOOLWINDOW | Win32Native.WS_EX_NOACTIVATE,
        };
        _messageSource = new HwndSource(parameters);
        _messageSource.AddHook(WndProc);
        _msgHwnd = _messageSource.Handle;

        _systemStatus.VolumeChanged += OnCoreAudioVolumeChanged;
        _systemStatus.DefaultAudioOutputIdChanged += OnCoreAudioDefaultDeviceChanged;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        NetworkChange.NetworkAvailabilityChanged += OnNetworkEvent;
        NetworkChange.NetworkAddressChanged += OnNetworkEvent;

        SyncDynamicHooks();
        StartBrightnessEventThread();
        ShellLogger.Info("IslandEventMonitor started (event-driven, 0 idle polling).");
    }

    public void UpdateSettings(ShellSettingsDto settings)
    {
        _settings = settings;
        if (_started && !_disposed)
        {
            SyncDynamicHooks();
        }
    }

    private void SyncDynamicHooks()
    {
        bool masterOn = _settings.IslandHudEnabled;

        // Clipboard listener
        bool wantClipboard = masterOn && _settings.IslandHudClipboard;
        if (wantClipboard && !_clipboardRegistered && _msgHwnd != IntPtr.Zero)
        {
            _clipboardRegistered = Win32Native.AddClipboardFormatListener(_msgHwnd);
        }
        else if (!wantClipboard && _clipboardRegistered && _msgHwnd != IntPtr.Zero)
        {
            Win32Native.RemoveClipboardFormatListener(_msgHwnd);
            _clipboardRegistered = false;
        }

        // Ultra-lightweight Caps Lock key-up hook
        bool wantCaps = masterOn && _settings.IslandHudCapsLock;
        if (wantCaps && _capsHook == IntPtr.Zero)
        {
            IntPtr hMod = Win32Native.GetModuleHandle(null);
            _capsHook = Win32Native.SetWindowsHookEx(Win32Native.WH_KEYBOARD_LL, _capsHookProc, hMod, 0);
        }
        else if (!wantCaps && _capsHook != IntPtr.Zero)
        {
            Win32Native.UnhookWindowsHookEx(_capsHook);
            _capsHook = IntPtr.Zero;
        }
    }

    private void CaptureInitialBaselines()
    {
        var power = SystemInformation.PowerStatus;
        bool hasBat = power.BatteryChargeStatus != BatteryChargeStatus.NoSystemBattery
            && power.BatteryChargeStatus != BatteryChargeStatus.Unknown;
        if (hasBat)
        {
            _hasBatteryBaseline = true;
            _lastCharging = power.PowerLineStatus == PowerLineStatus.Online;
            _lastBatteryPercent = Math.Clamp((int)Math.Round(power.BatteryLifePercent * 100f), 0, 100);
            _low15Notified = _lastBatteryPercent <= 15;
            _low10Notified = _lastBatteryPercent <= 10;
            _fullNotified = _lastCharging && _lastBatteryPercent >= 100;
        }

        var net = _systemStatus.ReadFreshNetworkSnapshot();
        _hasNetworkBaseline = true;
        _lastNetConnected = net.Connected;
        _lastNetType = net.NetworkType;
        _lastNetSsid = net.Ssid;

        if (SystemStatusService.TryGetBrightness(out int b))
        {
            _lastBrightness = b;
        }
    }

    /// <summary>
    /// Called by ShellController when the existing low-frequency battery cache refreshes,
    /// allowing 100% full & low-battery threshold detection with zero extra timers.
    /// </summary>
    public void CheckBatterySnapshot(bool hasBattery, int percent, bool charging)
    {
        if (_disposed || !_started || !hasBattery) return;
        EvaluateBatteryTransition(percent, charging);
    }

    private void OnCoreAudioVolumeChanged(int percent, bool muted)
    {
        if (_disposed) return;
        _dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            if (_disposed) return;
            if ((DateTime.UtcNow - _startedUtc).TotalMilliseconds < 1200)
            {
                _lastVolume = percent;
                _lastMuted = muted;
                return;
            }
            if (percent == _lastVolume && muted == _lastMuted) return;

            _lastVolume = percent;
            _lastMuted = muted;

            if (!_settings.IslandHudEnabled || !_settings.IslandHudVolumeBrightness) return;

            HudRequested?.Invoke(new IslandHudNotification(
                Kind: IslandHudKind.Volume,
                Title: muted ? Loc.T("hud.muted") : Loc.T("hud.volume"),
                Percent: percent,
                Flag: muted,
                DurationMs: 1750));
        }));
    }

    private void OnCoreAudioDefaultDeviceChanged(string? deviceId)
    {
        if (_disposed) return;
        _dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() =>
        {
            if (_disposed) return;
            var (name, isHeadsetOrBt) = _systemStatus.RebindAndDescribeAudioDevice(deviceId);
            if (string.IsNullOrWhiteSpace(name)) return;
            if ((DateTime.UtcNow - _startedUtc).TotalMilliseconds < 2000)
            {
                _lastAudioDeviceName = name;
                return;
            }

            // Debounce double-fires from Windows Multimedia + Console roles
            if (string.Equals(name, _lastAudioDeviceName, StringComparison.OrdinalIgnoreCase)
                && (DateTime.UtcNow - _lastAudioDeviceEventUtc).TotalMilliseconds < 1500)
            {
                return;
            }
            _lastAudioDeviceName = name;
            _lastAudioDeviceEventUtc = DateTime.UtcNow;

            if (!_settings.IslandHudEnabled || !_settings.IslandHudPowerDevices) return;

            HudRequested?.Invoke(new IslandHudNotification(
                Kind: IslandHudKind.AudioDevice,
                Title: isHeadsetOrBt ? Loc.T("hud.audioConnected") : Loc.T("hud.audioSwitched"),
                Subtitle: name,
                Flag: isHeadsetOrBt,
                DurationMs: 2600));
        }));
    }

    private void StartBrightnessEventThread()
    {
        _stopBrightnessThread = false;
        _brightnessThread = new Thread(RunBrightnessWmiLoop)
        {
            IsBackground = true,
            Name = "HarmonyShell-BrightnessEvent",
        };
        _brightnessThread.Start();
    }

    private void RunBrightnessWmiLoop()
    {
        object? locator = null;
        object? svc = null;
        object? eventSource = null;
        try
        {
            Type? locatorType = Type.GetTypeFromProgID("WbemScripting.SWbemLocator");
            if (locatorType == null) return;

            locator = Activator.CreateInstance(locatorType);
            if (locator == null) return;

            svc = ((dynamic)locator).ConnectServer(".", @"root\WMI");
            // Check if WmiMonitorBrightness exists on this machine (laptops/internal panels)
            if (!SystemStatusService.TryGetBrightness(out int initial)) return;
            _lastBrightness = initial;

            eventSource = ((dynamic)svc).ExecNotificationQuery("SELECT * FROM WmiMonitorBrightnessEvent");

            while (!_stopBrightnessThread && !_disposed)
            {
                try
                {
                    // Blocks in kernel wait with 0% CPU until brightness changes or 1200ms timeout for clean shutdown
                    dynamic evt = ((dynamic)eventSource).NextEvent(1200);
                    int nextLevel = Math.Clamp(Convert.ToInt32(evt.Properties_.Item("Brightness").Value), 0, 100);
                    if (Marshal.IsComObject(evt)) Marshal.ReleaseComObject(evt);

                    if (nextLevel != _lastBrightness)
                    {
                        _lastBrightness = nextLevel;
                        _dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
                        {
                            if (_disposed || !_settings.IslandHudEnabled || !_settings.IslandHudVolumeBrightness) return;
                            HudRequested?.Invoke(new IslandHudNotification(
                                Kind: IslandHudKind.Brightness,
                                Title: Loc.T("hud.brightness"),
                                Percent: nextLevel,
                                DurationMs: 1750));
                        }));
                    }
                }
                catch (COMException comEx) when ((uint)comEx.HResult == 0x80043001)
                {
                    // wbemErrTimedout — normal idle wakeup to check cancellation flag
                }
                catch
                {
                    // Transient WMI error; sleep briefly before retry
                    Thread.Sleep(1000);
                }
            }
        }
        catch
        {
            // Desktop PC without WMI internal brightness support -> exit thread cleanly (0 overhead)
        }
        finally
        {
            if (eventSource != null && Marshal.IsComObject(eventSource)) Marshal.ReleaseComObject(eventSource);
            if (svc != null && Marshal.IsComObject(svc)) Marshal.ReleaseComObject(svc);
            if (locator != null && Marshal.IsComObject(locator)) Marshal.ReleaseComObject(locator);
        }
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (_disposed || e.Mode != PowerModes.StatusChange) return;
        _dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(ReadAndEvaluateBattery));
    }

    private void ReadAndEvaluateBattery()
    {
        if (_disposed) return;
        var power = SystemInformation.PowerStatus;
        bool hasBat = power.BatteryChargeStatus != BatteryChargeStatus.NoSystemBattery
            && power.BatteryChargeStatus != BatteryChargeStatus.Unknown;
        if (!hasBat) return;

        int pct = Math.Clamp((int)Math.Round(power.BatteryLifePercent * 100f), 0, 100);
        bool charging = power.PowerLineStatus == PowerLineStatus.Online;
        EvaluateBatteryTransition(pct, charging);
    }

    private void EvaluateBatteryTransition(int pct, bool charging)
    {
        if (!_hasBatteryBaseline)
        {
            _hasBatteryBaseline = true;
            _lastCharging = charging;
            _lastBatteryPercent = pct;
            return;
        }

        bool chargingChanged = charging != _lastCharging;
        int prevPct = _lastBatteryPercent;
        _lastCharging = charging;
        _lastBatteryPercent = pct;

        if (charging)
        {
            _low15Notified = false;
            _low10Notified = false;
        }
        else
        {
            _fullNotified = false;
        }

        if (!_settings.IslandHudEnabled || !_settings.IslandHudPowerDevices) return;
        if ((DateTime.UtcNow - _startedUtc).TotalMilliseconds < 2000) return;

        if (chargingChanged && charging)
        {
            HudRequested?.Invoke(new IslandHudNotification(
                Kind: pct >= 99 ? IslandHudKind.BatteryFull : IslandHudKind.BatteryCharging,
                Title: pct >= 99 ? Loc.T("hud.batteryFull") : Loc.T("hud.charging"),
                Subtitle: $"{pct}%",
                Percent: pct,
                DurationMs: 2500));
            return;
        }

        if (chargingChanged && !charging)
        {
            HudRequested?.Invoke(new IslandHudNotification(
                Kind: IslandHudKind.BatteryDischarging,
                Title: Loc.T("hud.onBattery"),
                Subtitle: $"{pct}%",
                Percent: pct,
                DurationMs: 2100));
            return;
        }

        if (charging && pct >= 100 && prevPct < 100 && !_fullNotified)
        {
            _fullNotified = true;
            HudRequested?.Invoke(new IslandHudNotification(
                Kind: IslandHudKind.BatteryFull,
                Title: Loc.T("hud.batteryFull"),
                Subtitle: "100%",
                Percent: 100,
                DurationMs: 2600));
            return;
        }

        if (!charging && pct <= 10 && !_low10Notified)
        {
            _low10Notified = true;
            _low15Notified = true;
            HudRequested?.Invoke(new IslandHudNotification(
                Kind: IslandHudKind.BatteryLow,
                Title: Loc.T("hud.lowBattery"),
                Subtitle: Loc.T("hud.batteryRemainingPct", pct),
                Percent: pct,
                DurationMs: 3200));
        }
        else if (!charging && pct <= 15 && !_low15Notified)
        {
            _low15Notified = true;
            HudRequested?.Invoke(new IslandHudNotification(
                Kind: IslandHudKind.BatteryLow,
                Title: Loc.T("hud.lowBattery"),
                Subtitle: Loc.T("hud.batteryRemainingPct", pct),
                Percent: pct,
                DurationMs: 2800));
        }
    }

    private void OnNetworkEvent(object? sender, EventArgs e)
    {
        if (_disposed) return;
        _dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            if (_disposed) return;
            _networkDebounceTimer.Stop();
            _networkDebounceTimer.Start();
        }));
    }

    private void ProcessNetworkChange()
    {
        if (_disposed) return;
        var net = _systemStatus.ReadFreshNetworkSnapshot();
        if (!_hasNetworkBaseline)
        {
            _hasNetworkBaseline = true;
            _lastNetConnected = net.Connected;
            _lastNetType = net.NetworkType;
            _lastNetSsid = net.Ssid;
            return;
        }

        bool changed = net.Connected != _lastNetConnected
            || !string.Equals(net.NetworkType, _lastNetType, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(net.Ssid, _lastNetSsid, StringComparison.OrdinalIgnoreCase);

        _lastNetConnected = net.Connected;
        _lastNetType = net.NetworkType;
        _lastNetSsid = net.Ssid;

        if (!changed) return;
        if ((DateTime.UtcNow - _startedUtc).TotalMilliseconds < 3000) return;
        if (!_settings.IslandHudEnabled || !_settings.IslandHudPowerDevices) return;

        if (net.Connected)
        {
            bool isEth = string.Equals(net.NetworkType, "ethernet", StringComparison.OrdinalIgnoreCase);
            string sub = isEth
                ? Loc.T("system.ethernet")
                : (string.IsNullOrWhiteSpace(net.Ssid) ? Loc.T("hud.connected") : net.Ssid);
            HudRequested?.Invoke(new IslandHudNotification(
                Kind: IslandHudKind.WifiConnected,
                Title: isEth ? Loc.T("hud.ethernetConnected") : Loc.T("hud.wifiConnected"),
                Subtitle: sub,
                Flag: isEth,
                DurationMs: 2500));
        }
        else
        {
            HudRequested?.Invoke(new IslandHudNotification(
                Kind: IslandHudKind.WifiDisconnected,
                Title: Loc.T("hud.networkDisconnected"),
                Subtitle: Loc.T("hud.notConnected"),
                DurationMs: 2400));
        }
    }

    private void ProcessClipboardUpdate()
    {
        if (_disposed) return;
        if ((DateTime.UtcNow - _startedUtc).TotalMilliseconds < 2500) return;
        if (!_settings.IslandHudEnabled || !_settings.IslandHudClipboard) return;

        try
        {
            if (System.Windows.Clipboard.ContainsImage())
            {
                BitmapSource? raw = System.Windows.Clipboard.GetImage();
                BitmapSource? thumb = raw != null ? CreateSmallFrozenThumb(raw, 48) : null;
                HudRequested?.Invoke(new IslandHudNotification(
                    Kind: IslandHudKind.ClipboardImage,
                    Title: Loc.T("hud.screenshotCopied"),
                    Subtitle: Loc.T("hud.clipboardReady"),
                    DurationMs: 2100,
                    PreviewThumbnail: thumb));
                return;
            }

            if (System.Windows.Clipboard.ContainsFileDropList())
            {
                var files = System.Windows.Clipboard.GetFileDropList();
                int count = files?.Count ?? 0;
                if (count > 0)
                {
                    string sub = count == 1
                        ? Path.GetFileName(files![0] ?? string.Empty)
                        : Loc.T("hud.filesCount", count);
                    HudRequested?.Invoke(new IslandHudNotification(
                        Kind: IslandHudKind.ClipboardFiles,
                        Title: Loc.T("hud.copied"),
                        Subtitle: sub,
                        DurationMs: 1850));
                }
                return;
            }

            if (System.Windows.Clipboard.ContainsText())
            {
                string text = (System.Windows.Clipboard.GetText() ?? string.Empty).Trim();
                if (string.IsNullOrWhiteSpace(text)) return;
                string singleLine = text.Replace("\r", " ").Replace("\n", " ");
                while (singleLine.Contains("  ")) singleLine = singleLine.Replace("  ", " ");
                if (singleLine.Length > 34) singleLine = singleLine.Substring(0, 34) + "…";

                HudRequested?.Invoke(new IslandHudNotification(
                    Kind: IslandHudKind.ClipboardText,
                    Title: Loc.T("hud.copied"),
                    Subtitle: singleLine,
                    DurationMs: 1700));
            }
        }
        catch
        {
            // Clipboard can momentarily be locked by another app — ignore silently
        }
    }

    private static BitmapSource? CreateSmallFrozenThumb(BitmapSource source, int size)
    {
        try
        {
            double scale = Math.Max((double)size / Math.Max(1, source.PixelWidth), (double)size / Math.Max(1, source.PixelHeight));
            var tb = new TransformedBitmap(source, new ScaleTransform(scale, scale));
            tb.Freeze();
            return tb;
        }
        catch
        {
            return null;
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (_disposed) return IntPtr.Zero;

        if (msg == (int)Win32Native.WM_POWERBROADCAST && wParam.ToInt32() == Win32Native.PBT_APMPOWERSTATUSCHANGE)
        {
            ReadAndEvaluateBattery();
        }
        else if (msg == (int)Win32Native.WM_CLIPBOARDUPDATE)
        {
            _clipboardDebounceTimer.Stop();
            _clipboardDebounceTimer.Start();
        }
        else if (msg == (int)Win32Native.WM_DEVICECHANGE && lParam != IntPtr.Zero)
        {
            int evt = wParam.ToInt32();
            if (evt == Win32Native.DBT_DEVICEARRIVAL || evt == Win32Native.DBT_DEVICEREMOVECOMPLETE)
            {
                HandleDeviceVolumeChange(evt == Win32Native.DBT_DEVICEARRIVAL, lParam);
            }
        }

        return IntPtr.Zero;
    }

    private void HandleDeviceVolumeChange(bool arrived, IntPtr lParam)
    {
        if (!_settings.IslandHudEnabled || !_settings.IslandHudPowerDevices) return;
        if ((DateTime.UtcNow - _startedUtc).TotalMilliseconds < 2500) return;

        try
        {
            var hdr = Marshal.PtrToStructure<Win32Native.DEV_BROADCAST_HDR>(lParam);
            if (hdr.dbch_devicetype != Win32Native.DBT_DEVTYP_VOLUME) return;

            var vol = Marshal.PtrToStructure<Win32Native.DEV_BROADCAST_VOLUME>(lParam);
            string? driveRoot = ExtractFirstDriveLetter(vol.dbcv_unitmask);
            if (string.IsNullOrWhiteSpace(driveRoot)) return;

            string driveDisplay = driveRoot.TrimEnd('\\');
            if (arrived)
            {
                try
                {
                    var di = new DriveInfo(driveRoot);
                    if (di.IsReady && !string.IsNullOrWhiteSpace(di.VolumeLabel))
                    {
                        driveDisplay = $"{di.VolumeLabel} ({driveDisplay})";
                    }
                }
                catch
                {
                    // Fallback to drive letter only
                }

                string openTarget = driveRoot;
                HudRequested?.Invoke(new IslandHudNotification(
                    Kind: IslandHudKind.UsbConnected,
                    Title: Loc.T("hud.usbConnected"),
                    Subtitle: driveDisplay,
                    DurationMs: 3600,
                    ActionLabel: Loc.T("common.open"),
                    OnClickAction: () =>
                    {
                        try
                        {
                            Process.Start(new ProcessStartInfo { FileName = openTarget, UseShellExecute = true });
                        }
                        catch
                        {
                            // Ignore launch error
                        }
                    }));
            }
            else
            {
                HudRequested?.Invoke(new IslandHudNotification(
                    Kind: IslandHudKind.UsbRemoved,
                    Title: Loc.T("hud.usbRemoved"),
                    Subtitle: driveDisplay,
                    DurationMs: 2100));
            }
        }
        catch
        {
            // Ignore malformed broadcast struct
        }
    }

    private static string? ExtractFirstDriveLetter(uint mask)
    {
        for (int i = 0; i < 26; i++)
        {
            if ((mask & (1u << i)) != 0)
            {
                return $"{(char)('A' + i)}:\\";
            }
        }
        return null;
    }

    private IntPtr OnLowLevelKeyboard(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && !_disposed)
        {
            uint msg = (uint)wParam.ToInt64();
            if (msg == Win32Native.WM_KEYUP || msg == Win32Native.WM_SYSKEYUP)
            {
                uint vk = (uint)Marshal.ReadInt32(lParam);
                if (vk == Win32Native.VK_CAPITAL)
                {
                    _dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
                    {
                        if (_disposed || !_settings.IslandHudEnabled || !_settings.IslandHudCapsLock) return;
                        bool capsOn = (Win32Native.GetKeyState(Win32Native.VK_CAPITAL) & 0x0001) != 0;
                        HudRequested?.Invoke(new IslandHudNotification(
                            Kind: IslandHudKind.CapsLock,
                            Title: capsOn ? Loc.T("hud.capsOn") : Loc.T("hud.capsOff"),
                            Flag: capsOn,
                            DurationMs: 1350));
                    }));
                }
            }
        }

        return Win32Native.CallNextHookEx(_capsHook, nCode, wParam, lParam);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _stopBrightnessThread = true;
        _clipboardDebounceTimer.Stop();
        _networkDebounceTimer.Stop();

        if (_capsHook != IntPtr.Zero)
        {
            Win32Native.UnhookWindowsHookEx(_capsHook);
            _capsHook = IntPtr.Zero;
        }
        if (_clipboardRegistered && _msgHwnd != IntPtr.Zero)
        {
            Win32Native.RemoveClipboardFormatListener(_msgHwnd);
            _clipboardRegistered = false;
        }

        if (_started)
        {
            _systemStatus.VolumeChanged -= OnCoreAudioVolumeChanged;
            _systemStatus.DefaultAudioOutputIdChanged -= OnCoreAudioDefaultDeviceChanged;
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            NetworkChange.NetworkAvailabilityChanged -= OnNetworkEvent;
            NetworkChange.NetworkAddressChanged -= OnNetworkEvent;
        }

        if (_messageSource != null)
        {
            _messageSource.RemoveHook(WndProc);
            _messageSource.Dispose();
            _messageSource = null;
            _msgHwnd = IntPtr.Zero;
        }
    }
}
