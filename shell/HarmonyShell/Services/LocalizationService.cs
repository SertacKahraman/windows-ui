using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using HarmonyShell.Models;

namespace HarmonyShell.Services;

internal sealed class LocaleMetaDto
{
    [JsonPropertyName("code")]
    public string Code { get; set; } = "en";

    [JsonPropertyName("culture")]
    public string Culture { get; set; } = "en-US";

    [JsonPropertyName("nativeName")]
    public string NativeName { get; set; } = "English";

    [JsonPropertyName("englishName")]
    public string EnglishName { get; set; } = "English";

    [JsonPropertyName("rtl")]
    public bool Rtl { get; set; }
}

internal sealed class LocalePackDto
{
    [JsonPropertyName("_meta")]
    public LocaleMetaDto? Meta { get; set; }

    [JsonPropertyName("strings")]
    public Dictionary<string, string>? Strings { get; set; }
}

internal sealed record LocaleDescriptor(
    string Code,
    string Culture,
    string NativeName,
    string EnglishName,
    bool IsRtl,
    bool IsCustom);

/// <summary>
/// Single-source-of-truth JSON localization engine shared by all native WPF windows, C# services,
/// and WebView2 React surfaces. Automatically matches Windows display language when set to "auto",
/// falls back seamlessly to English for any missing keys, and discovers user-added JSON locale packs
/// in %APPDATA%\HarmonyShell\locales\ with zero recompilation.
/// </summary>
internal static class Loc
{
    private static readonly object Sync = new();
    private static readonly Dictionary<string, (LocaleDescriptor Info, Dictionary<string, string> Strings)> Packs =
        new(StringComparer.OrdinalIgnoreCase);

    private static Dictionary<string, string> _fallbackStrings = new(StringComparer.Ordinal);
    private static Dictionary<string, string> _activeStrings = new(StringComparer.Ordinal);
    private static string _requestedSetting = "auto";
    private static LocaleDescriptor _activeMeta = new("en", "en-US", "English", "English", false, false);
    private static CultureInfo _activeCulture = CultureInfo.GetCultureInfo("en-US");
    private static bool _initialized;

    public static event Action? Changed;

    public static string UserLocalesDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "HarmonyShell",
        "locales");

    public static string BuiltInLocalesDirectory => Path.Combine(AppContext.BaseDirectory, "locales");

    public static string RequestedSetting => _requestedSetting;
    public static string CurrentCode => _activeMeta.Code;
    public static string CurrentCultureTag => _activeMeta.Culture;
    public static bool IsRtl => _activeMeta.IsRtl;
    public static CultureInfo Culture => _activeCulture;

    public static IReadOnlyList<LocaleDescriptor> AvailableLanguages
    {
        get
        {
            EnsureInitialized();
            lock (Sync)
            {
                return Packs.Values
                    .Select(p => p.Info)
                    .OrderBy(i => i.NativeName, StringComparer.CurrentCultureIgnoreCase)
                    .ToList();
            }
        }
    }

    public static void Initialize(string? languageSetting)
    {
        lock (Sync)
        {
            ReloadAllPacksLocked();
            _initialized = true;
            ApplyLanguageLocked(string.IsNullOrWhiteSpace(languageSetting) ? "auto" : languageSetting.Trim());
        }
    }

    public static void ReloadAndApply(string? languageSetting = null)
    {
        lock (Sync)
        {
            ReloadAllPacksLocked();
            _initialized = true;
            ApplyLanguageLocked(string.IsNullOrWhiteSpace(languageSetting) ? _requestedSetting : languageSetting.Trim());
        }
        Changed?.Invoke();
    }

    public static void SetLanguage(string languageSetting)
    {
        string normalized = string.IsNullOrWhiteSpace(languageSetting) ? "auto" : languageSetting.Trim();
        lock (Sync)
        {
            if (!_initialized)
            {
                ReloadAllPacksLocked();
                _initialized = true;
            }
            ApplyLanguageLocked(normalized);
        }
        Changed?.Invoke();
    }

    public static string T(string key)
    {
        EnsureInitialized();
        if (_activeStrings.TryGetValue(key, out string? val) && !string.IsNullOrEmpty(val))
        {
            return val;
        }
        if (_fallbackStrings.TryGetValue(key, out string? fb) && !string.IsNullOrEmpty(fb))
        {
            return fb;
        }
        return key;
    }

    public static string T(string key, params object[] args)
    {
        string fmt = T(key);
        if (args.Length == 0) return fmt;
        try
        {
            return string.Format(_activeCulture, fmt, args);
        }
        catch
        {
            return fmt;
        }
    }

    public static string[] GetShortWeekdayHeadersMondayFirst()
    {
        EnsureInitialized();
        // Start from a known Monday (2024-01-01 was Monday)
        var monday = new DateTime(2024, 1, 1);
        var result = new string[7];
        for (int i = 0; i < 7; i++)
        {
            string abbrev = monday.AddDays(i).ToString("ddd", _activeCulture).TrimEnd('.');
            if (abbrev.Length > 2 && !IsCjkCulture(_activeCulture))
            {
                abbrev = abbrev.Substring(0, 2);
            }
            result[i] = abbrev;
        }
        return result;
    }

    public static UiLocaleBundleDto GetUiBundle()
    {
        EnsureInitialized();
        lock (Sync)
        {
            var merged = new Dictionary<string, string>(_fallbackStrings, StringComparer.Ordinal);
            foreach (var kv in _activeStrings)
            {
                if (!string.IsNullOrEmpty(kv.Value))
                {
                    merged[kv.Key] = kv.Value;
                }
            }
            return new UiLocaleBundleDto
            {
                Code = _activeMeta.Code,
                Culture = _activeMeta.Culture,
                IsRtl = _activeMeta.IsRtl,
                Strings = merged,
            };
        }
    }

    public static string GetSystemAutoDisplayName()
    {
        EnsureInitialized();
        string resolvedCode = ResolveSystemLanguageCodeLocked();
        if (Packs.TryGetValue(resolvedCode, out var pack))
        {
            return T("settings.lang.autoDetected", pack.Info.NativeName);
        }
        return T("settings.lang.auto");
    }

    private static void EnsureInitialized()
    {
        if (_initialized) return;
        lock (Sync)
        {
            if (_initialized) return;
            ReloadAllPacksLocked();
            _initialized = true;
            ApplyLanguageLocked("auto");
        }
    }

    private static void ReloadAllPacksLocked()
    {
        Packs.Clear();

        // 1. Load built-in shipped locale packs from <AppDir>/locales/*.json (and dev source fallback)
        string[] builtInDirs =
        {
            BuiltInLocalesDirectory,
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "Locales")),
        };

        foreach (string dir in builtInDirs)
        {
            if (!Directory.Exists(dir)) continue;
            LoadDirectoryLocked(dir, isCustom: false);
            if (Packs.Count > 0) break;
        }

        // 2. Load / override with user-contributed JSON packs in %APPDATA%\HarmonyShell\locales\*.json
        try
        {
            Directory.CreateDirectory(UserLocalesDirectory);
            LoadDirectoryLocked(UserLocalesDirectory, isCustom: true);
        }
        catch
        {
            // Ignore user directory access issues
        }

        _fallbackStrings = Packs.TryGetValue("en", out var enPack)
            ? new Dictionary<string, string>(enPack.Strings, StringComparer.Ordinal)
            : new Dictionary<string, string>(StringComparer.Ordinal);
    }

    private static void LoadDirectoryLocked(string dir, bool isCustom)
    {
        foreach (string file in Directory.EnumerateFiles(dir, "*.json"))
        {
            try
            {
                var dto = JsonSerializer.Deserialize<LocalePackDto>(File.ReadAllText(file));
                if (dto?.Strings == null || dto.Strings.Count == 0) continue;

                string fileCode = Path.GetFileNameWithoutExtension(file);
                string code = !string.IsNullOrWhiteSpace(dto.Meta?.Code) ? dto.Meta.Code.Trim() : fileCode;
                string culture = !string.IsNullOrWhiteSpace(dto.Meta?.Culture) ? dto.Meta.Culture.Trim() : code;
                string nativeName = !string.IsNullOrWhiteSpace(dto.Meta?.NativeName) ? dto.Meta.NativeName.Trim() : code;
                string englishName = !string.IsNullOrWhiteSpace(dto.Meta?.EnglishName) ? dto.Meta.EnglishName.Trim() : nativeName;
                bool rtl = dto.Meta?.Rtl ?? false;

                var info = new LocaleDescriptor(code, culture, nativeName, englishName, rtl, isCustom);

                if (isCustom && Packs.TryGetValue(code, out var existing))
                {
                    // Merge custom user overrides on top of built-in pack
                    var merged = new Dictionary<string, string>(existing.Strings, StringComparer.Ordinal);
                    foreach (var kv in dto.Strings) merged[kv.Key] = kv.Value;
                    Packs[code] = (info, merged);
                }
                else
                {
                    Packs[code] = (info, new Dictionary<string, string>(dto.Strings, StringComparer.Ordinal));
                }
            }
            catch (Exception ex)
            {
                ShellLogger.Error($"LocalizationService failed loading '{file}'", ex);
            }
        }
    }

    private static void ApplyLanguageLocked(string setting)
    {
        _requestedSetting = string.IsNullOrWhiteSpace(setting) ? "auto" : setting;
        string targetCode = _requestedSetting.Equals("auto", StringComparison.OrdinalIgnoreCase)
            ? ResolveSystemLanguageCodeLocked()
            : MatchAvailableCodeLocked(_requestedSetting);

        if (Packs.TryGetValue(targetCode, out var pack))
        {
            _activeMeta = pack.Info;
            _activeStrings = pack.Strings;
        }
        else if (Packs.TryGetValue("en", out var enPack))
        {
            _activeMeta = enPack.Info;
            _activeStrings = enPack.Strings;
        }
        else
        {
            _activeMeta = new LocaleDescriptor("en", "en-US", "English", "English", false, false);
            _activeStrings = new Dictionary<string, string>(StringComparer.Ordinal);
        }

        try
        {
            _activeCulture = CultureInfo.GetCultureInfo(_activeMeta.Culture);
        }
        catch
        {
            _activeCulture = CultureInfo.InvariantCulture;
        }

        ShellLogger.Info($"Localization active: setting='{_requestedSetting}' -> code='{_activeMeta.Code}' culture='{_activeCulture.Name}' packs={Packs.Count}");
    }

    private static string ResolveSystemLanguageCodeLocked()
    {
        var ui = CultureInfo.CurrentUICulture;
        return MatchAvailableCodeLocked(ui.Name, ui.TwoLetterISOLanguageName);
    }

    private static string MatchAvailableCodeLocked(string primary, string? fallbackTwoLetter = null)
    {
        if (Packs.ContainsKey(primary)) return primary;

        int dash = primary.IndexOf('-');
        string prefix = dash > 0 ? primary.Substring(0, dash) : primary;
        if (Packs.ContainsKey(prefix)) return prefix;

        if (!string.IsNullOrWhiteSpace(fallbackTwoLetter) && Packs.ContainsKey(fallbackTwoLetter))
        {
            return fallbackTwoLetter;
        }

        // Match regional variant sharing same language prefix (e.g., zh-Hans -> zh-CN, pt -> pt-BR)
        foreach (string key in Packs.Keys)
        {
            if (key.StartsWith(prefix + "-", StringComparison.OrdinalIgnoreCase))
            {
                return key;
            }
        }

        return "en";
    }

    private static bool IsCjkCulture(CultureInfo culture)
    {
        string lang = culture.TwoLetterISOLanguageName;
        return lang is "zh" or "ja" or "ko";
    }
}
