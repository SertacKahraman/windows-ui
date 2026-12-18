using System.Text.Json.Serialization;

namespace SertachUI.Models;

public sealed class DockAppDto
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("windowTitle")]
    public string? WindowTitle { get; set; }

    [JsonPropertyName("glyphId")]
    public string GlyphId { get; set; } = "files";

    [JsonPropertyName("iconDataUrl")]
    public string? IconDataUrl { get; set; }

    [JsonPropertyName("iconAccentHex")]
    public string? IconAccentHex { get; set; }

    [JsonPropertyName("iconFullBleed")]
    public bool IconFullBleed { get; set; }

    [JsonPropertyName("iconLightMono")]
    public bool IconLightMono { get; set; }

    [JsonPropertyName("pinned")]
    public bool Pinned { get; set; }

    [JsonPropertyName("running")]
    public bool Running { get; set; }

    [JsonPropertyName("focused")]
    public bool Focused { get; set; }

    [JsonPropertyName("minimized")]
    public bool Minimized { get; set; }

    [JsonPropertyName("windowCount")]
    public int WindowCount { get; set; }

    [JsonPropertyName("badgeCount")]
    public int? BadgeCount { get; set; }
}

public sealed class HiddenTrayItemDto
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("status")]
    public string Status { get; set; } = string.Empty;

    [JsonPropertyName("accent")]
    public string Accent { get; set; } = "blue";
}

public sealed class DriveUsageDto
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("label")]
    public string Label { get; set; } = string.Empty;

    [JsonPropertyName("usedGb")]
    public double UsedGb { get; set; }

    [JsonPropertyName("totalGb")]
    public double TotalGb { get; set; }

    [JsonPropertyName("usedPercent")]
    public int UsedPercent { get; set; }
}

public sealed class SystemStatusDto
{
    [JsonPropertyName("wifiConnected")]
    public bool WifiConnected { get; set; }

    [JsonPropertyName("networkType")]
    public string NetworkType { get; set; } = "none"; // "none" | "wifi" | "ethernet"

    [JsonPropertyName("wifiSsid")]
    public string WifiSsid { get; set; } = string.Empty;

    [JsonPropertyName("wifiStrength")]
    public int WifiStrength { get; set; }

    [JsonPropertyName("wifiSignalPercent")]
    public int WifiSignalPercent { get; set; }

    [JsonPropertyName("volume")]
    public int Volume { get; set; }

    [JsonPropertyName("muted")]
    public bool Muted { get; set; }

    [JsonPropertyName("hasBattery")]
    public bool HasBattery { get; set; } = true;

    [JsonPropertyName("batteryPercent")]
    public int BatteryPercent { get; set; } = 100;

    [JsonPropertyName("batteryCharging")]
    public bool BatteryCharging { get; set; }

    [JsonPropertyName("batteryRemainingText")]
    public string BatteryRemainingText { get; set; } = string.Empty;

    [JsonPropertyName("keyboardLayout")]
    public string KeyboardLayout { get; set; } = "TR";

    [JsonPropertyName("hiddenTrayApps")]
    public List<HiddenTrayItemDto> HiddenTrayApps { get; set; } = new();

    [JsonPropertyName("windowsTaskbarHidden")]
    public bool WindowsTaskbarHidden { get; set; }

    [JsonPropertyName("cpuPercent")]
    public int CpuPercent { get; set; }

    [JsonPropertyName("ramPercent")]
    public int RamPercent { get; set; }

    [JsonPropertyName("systemUsesLightTheme")]
    public bool SystemUsesLightTheme { get; set; }

    [JsonPropertyName("netDownBps")]
    public double NetDownBps { get; set; }

    [JsonPropertyName("netUpBps")]
    public double NetUpBps { get; set; }

    [JsonPropertyName("drives")]
    public List<DriveUsageDto>? Drives { get; set; }
}

public sealed class DesktopGridPosDto
{
    [JsonPropertyName("col")]
    public int Col { get; set; }

    [JsonPropertyName("row")]
    public int Row { get; set; }
}

public sealed class DesktopItemDto
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("path")]
    public string Path { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("extension")]
    public string Extension { get; set; } = string.Empty;

    [JsonPropertyName("kind")]
    public string Kind { get; set; } = "file"; // "folder" | "image" | "app" | "file"

    [JsonPropertyName("isPublic")]
    public bool IsPublic { get; set; }

    [JsonPropertyName("iconDataUrl")]
    public string? IconDataUrl { get; set; }

    [JsonPropertyName("col")]
    public int? Col { get; set; }

    [JsonPropertyName("row")]
    public int? Row { get; set; }

    [JsonPropertyName("maxCols")]
    public int? MaxCols { get; set; }

    [JsonPropertyName("maxRows")]
    public int? MaxRows { get; set; }

    [JsonPropertyName("moves")]
    public List<DesktopMoveEntryDto>? Moves { get; set; }

    [JsonIgnore]
    public long ModifiedTicks { get; set; }
}

public sealed class ShellSettingsDto
{
    [JsonPropertyName("theme")]
    public string Theme { get; set; } = "adaptive"; // "adaptive" | "scrim" | "dark" | "light"

    [JsonPropertyName("iconStyle")]
    public string IconStyle { get; set; } = "original"; // "original" | "light-tile" | "dark-tile"

    [JsonPropertyName("dockMode")]
    public string DockMode { get; set; } = "intellihide"; // "intellihide" | "autohide" | "always"

    [JsonPropertyName("dockMagnification")]
    public bool DockMagnification { get; set; } = true;

    [JsonPropertyName("showDesktopWidgets")]
    public bool ShowDesktopWidgets { get; set; } = true;

    [JsonPropertyName("showDesktopIcons")]
    public bool ShowDesktopIcons { get; set; } = true;

    [JsonPropertyName("invertedLayout")]
    public bool InvertedLayout { get; set; }

    [JsonPropertyName("language")]
    public string Language { get; set; } = "auto";

    [JsonPropertyName("targetMonitorDevice")]
    public string TargetMonitorDevice { get; set; } = "primary";

    [JsonPropertyName("islandHudEnabled")]
    public bool IslandHudEnabled { get; set; } = true;

    [JsonPropertyName("islandHudVolumeBrightness")]
    public bool IslandHudVolumeBrightness { get; set; } = true;

    [JsonPropertyName("islandHudPowerDevices")]
    public bool IslandHudPowerDevices { get; set; } = true;

    [JsonPropertyName("islandHudClipboard")]
    public bool IslandHudClipboard { get; set; } = true;

    [JsonPropertyName("islandHudCapsLock")]
    public bool IslandHudCapsLock { get; set; } = true;

    [JsonPropertyName("islandLiveDownloads")]
    public bool IslandLiveDownloads { get; set; } = true;

    [JsonPropertyName("islandLiveTimer")]
    public bool IslandLiveTimer { get; set; } = true;

    [JsonPropertyName("showCalendarWidget")]
    public bool ShowCalendarWidget { get; set; } = true;

    [JsonPropertyName("showWeatherWidget")]
    public bool ShowWeatherWidget { get; set; } = true;

    [JsonPropertyName("showClockWidget")]
    public bool ShowClockWidget { get; set; } = true;

    [JsonPropertyName("showSystemWidget")]
    public bool ShowSystemWidget { get; set; } = true;

    [JsonPropertyName("showTimerWidget")]
    public bool ShowTimerWidget { get; set; } = true;

    [JsonPropertyName("showNotesWidget")]
    public bool ShowNotesWidget { get; set; } = true;

    [JsonPropertyName("showPhotoWidget")]
    public bool ShowPhotoWidget { get; set; } = true;

    [JsonPropertyName("weatherUnit")]
    public string WeatherUnit { get; set; } = "c"; // "c" | "f"

    [JsonPropertyName("clockStyle")]
    public string ClockStyle { get; set; } = "flip"; // "flip" | "analog" | "digital"

    [JsonPropertyName("widgetPhotoPaths")]
    public List<string> WidgetPhotoPaths { get; set; } = new();

    [JsonPropertyName("widgetPositions")]
    public Dictionary<string, WidgetPositionDto> WidgetPositions { get; set; } = new();

    [JsonPropertyName("activeWidgets")]
    public List<string>? ActiveWidgets { get; set; }
}

public sealed class WidgetPositionDto
{
    [JsonPropertyName("x")]
    public double X { get; set; }

    [JsonPropertyName("y")]
    public double Y { get; set; }
}

public sealed class TimerStateDto
{
    [JsonPropertyName("isActive")]
    public bool IsActive { get; set; }

    [JsonPropertyName("isPaused")]
    public bool IsPaused { get; set; }

    [JsonPropertyName("isFinished")]
    public bool IsFinished { get; set; }

    [JsonPropertyName("totalSeconds")]
    public double TotalSeconds { get; set; }

    [JsonPropertyName("remainingSeconds")]
    public double RemainingSeconds { get; set; }

    [JsonPropertyName("label")]
    public string Label { get; set; } = string.Empty;
}

public sealed class UiLocaleBundleDto
{
    [JsonPropertyName("code")]
    public string Code { get; set; } = "en";

    [JsonPropertyName("culture")]
    public string Culture { get; set; } = "en-US";

    [JsonPropertyName("isRtl")]
    public bool IsRtl { get; set; }

    [JsonPropertyName("strings")]
    public Dictionary<string, string> Strings { get; set; } = new();
}

public sealed class AdaptiveZonesDto
{
    [JsonPropertyName("left")]
    public string Left { get; set; } = "dark"; // "dark" = light text on dark bg | "light" = dark text on bright bg

    [JsonPropertyName("center")]
    public string Center { get; set; } = "dark";

    [JsonPropertyName("right")]
    public string Right { get; set; } = "dark";
}

public sealed class ActiveAppDto
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = "Desktop";

    [JsonPropertyName("windowTitle")]
    public string? WindowTitle { get; set; }

    [JsonPropertyName("hasActiveWindow")]
    public bool HasActiveWindow { get; set; }

    [JsonPropertyName("isTopmost")]
    public bool IsTopmost { get; set; }

    [JsonPropertyName("isMaximized")]
    public bool IsMaximized { get; set; }
}

public sealed class MediaSessionDto
{
    [JsonPropertyName("hasMedia")]
    public bool HasMedia { get; set; }

    [JsonPropertyName("isPlaying")]
    public bool IsPlaying { get; set; }

    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("artist")]
    public string Artist { get; set; } = string.Empty;

    [JsonPropertyName("sourceApp")]
    public string SourceApp { get; set; } = string.Empty;

    [JsonPropertyName("thumbnailDataUrl")]
    public string? ThumbnailDataUrl { get; set; }

    [JsonPropertyName("siteIconDataUrl")]
    public string? SiteIconDataUrl { get; set; }

    [JsonPropertyName("accentHex")]
    public string AccentHex { get; set; } = "#38BDF8";

    [JsonPropertyName("positionSeconds")]
    public double PositionSeconds { get; set; }

    [JsonPropertyName("durationSeconds")]
    public double DurationSeconds { get; set; }

    [JsonPropertyName("canSeek")]
    public bool CanSeek { get; set; }
}

public sealed class SertachUIStateDto
{
    [JsonPropertyName("isNativeHost")]
    public bool? IsNativeHost { get; set; }

    [JsonPropertyName("apps")]
    public List<DockAppDto>? Apps { get; set; }

    [JsonPropertyName("activeApp")]
    public ActiveAppDto? ActiveApp { get; set; }

    [JsonPropertyName("media")]
    public MediaSessionDto? Media { get; set; }

    [JsonPropertyName("desktopItems")]
    public List<DesktopItemDto>? DesktopItems { get; set; }

    [JsonPropertyName("system")]
    public SystemStatusDto? System { get; set; }

    [JsonPropertyName("settings")]
    public ShellSettingsDto? Settings { get; set; }

    [JsonPropertyName("adaptiveZones")]
    public AdaptiveZonesDto? AdaptiveZones { get; set; }

    [JsonPropertyName("topAdaptiveZones")]
    public AdaptiveZonesDto? TopAdaptiveZones { get; set; }

    [JsonPropertyName("dockHidden")]
    public bool? DockHidden { get; set; }

    [JsonPropertyName("islandExpanded")]
    public bool? IslandExpanded { get; set; }

    [JsonPropertyName("locale")]
    public UiLocaleBundleDto? Locale { get; set; }

    [JsonPropertyName("timer")]
    public TimerStateDto? Timer { get; set; }

    [JsonPropertyName("widgetPhotoDataUrls")]
    public List<string>? WidgetPhotoDataUrls { get; set; }
}

public sealed class PinnedAppRecord
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string ExecutablePath { get; set; } = string.Empty;
    public string? Arguments { get; set; }
    public string? WorkingDirectory { get; set; }
    public string? IconPath { get; set; }
}

public sealed class DesktopMoveEntryDto
{
    [JsonPropertyName("path")]
    public string Path { get; set; } = string.Empty;

    [JsonPropertyName("col")]
    public int Col { get; set; }

    [JsonPropertyName("row")]
    public int Row { get; set; }
}

public sealed class IncomingBridgeMessage
{
    [JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;

    [JsonPropertyName("appId")]
    public string? AppId { get; set; }

    [JsonPropertyName("volume")]
    public int? Volume { get; set; }

    [JsonPropertyName("payload")]
    public string? Payload { get; set; }

    [JsonPropertyName("x")]
    public double? X { get; set; }

    [JsonPropertyName("label")]
    public string? Label { get; set; }

    [JsonPropertyName("detail")]
    public string? Detail { get; set; }

    [JsonPropertyName("status")]
    public string? Status { get; set; }

    [JsonPropertyName("muted")]
    public bool? Muted { get; set; }

    [JsonPropertyName("menu")]
    public string? Menu { get; set; }

    [JsonPropertyName("fromTop")]
    public bool? FromTop { get; set; }

    [JsonPropertyName("path")]
    public string? Path { get; set; }

    [JsonPropertyName("newName")]
    public string? NewName { get; set; }

    [JsonPropertyName("col")]
    public int? Col { get; set; }

    [JsonPropertyName("row")]
    public int? Row { get; set; }

    [JsonPropertyName("maxCols")]
    public int? MaxCols { get; set; }

    [JsonPropertyName("maxRows")]
    public int? MaxRows { get; set; }

    [JsonPropertyName("moves")]
    public List<DesktopMoveEntryDto>? Moves { get; set; }

    [JsonPropertyName("y")]
    public double? Y { get; set; }

    [JsonPropertyName("sessionId")]
    public int? SessionId { get; set; }

    [JsonPropertyName("cmdId")]
    public int? CmdId { get; set; }

    [JsonPropertyName("submenuKey")]
    public string? SubmenuKey { get; set; }

    [JsonPropertyName("orderedIds")]
    public List<string>? OrderedIds { get; set; }

    [JsonPropertyName("targetIndex")]
    public int? TargetIndex { get; set; }

    [JsonPropertyName("targetFolderPath")]
    public string? TargetFolderPath { get; set; }

    [JsonPropertyName("sourcePaths")]
    public List<string>? SourcePaths { get; set; }

    [JsonPropertyName("ctrlKey")]
    public bool? CtrlKey { get; set; }

    [JsonPropertyName("shiftKey")]
    public bool? ShiftKey { get; set; }

    [JsonPropertyName("altKey")]
    public bool? AltKey { get; set; }

    [JsonPropertyName("widgetId")]
    public string? WidgetId { get; set; }

    [JsonPropertyName("minutes")]
    public int? Minutes { get; set; }
}

public sealed class ShellMenuItemDto
{
    [JsonPropertyName("id")]
    public int Id { get; set; }

    [JsonPropertyName("label")]
    public string Label { get; set; } = string.Empty;

    [JsonPropertyName("shortcut")]
    public string? Shortcut { get; set; }

    [JsonPropertyName("kind")]
    public string Kind { get; set; } = "item"; // "item" | "separator" | "submenu"

    [JsonPropertyName("verb")]
    public string? Verb { get; set; }

    [JsonPropertyName("iconDataUrl")]
    public string? IconDataUrl { get; set; }

    [JsonPropertyName("checked")]
    public bool Checked { get; set; }

    [JsonPropertyName("disabled")]
    public bool Disabled { get; set; }

    [JsonPropertyName("isDefault")]
    public bool IsDefault { get; set; }

    [JsonPropertyName("submenuKey")]
    public string? SubmenuKey { get; set; }

    [JsonPropertyName("children")]
    public List<ShellMenuItemDto>? Children { get; set; }
}

public sealed class ShellMenuSessionDto
{
    [JsonPropertyName("sessionId")]
    public int SessionId { get; set; }

    [JsonPropertyName("x")]
    public double X { get; set; }

    [JsonPropertyName("y")]
    public double Y { get; set; }

    [JsonPropertyName("title")]
    public string? Title { get; set; }

    [JsonPropertyName("items")]
    public List<ShellMenuItemDto> Items { get; set; } = new();
}
