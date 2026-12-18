using System.IO;
using System.Security;
using Microsoft.Win32;

namespace SertachUI.Services;

/// <summary>
/// Manages native Windows per-user autostart via HKCU\Software\Microsoft\Windows\CurrentVersion\Run.
/// Uses the running executable path dynamically (zero hardcoded paths; safe for public distribution).
/// </summary>
internal static class AutostartService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "sertachUI";

    public static string? GetCurrentExecutablePath()
    {
        string? exe = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(exe)
            && exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            && File.Exists(exe))
        {
            return exe;
        }
        return null;
    }

    public static bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            string? raw = key?.GetValue(ValueName) as string;
            if (string.IsNullOrWhiteSpace(raw)) return false;

            string cleaned = raw.Trim().Trim('"');
            int exeIdx = cleaned.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (exeIdx > 0)
            {
                cleaned = cleaned.Substring(0, exeIdx + 4);
            }
            return File.Exists(cleaned);
        }
        catch
        {
            return false;
        }
    }

    public static string? GetRegisteredCommand()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            return key?.GetValue(ValueName) as string;
        }
        catch
        {
            return null;
        }
    }

    public static bool SetEnabled(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true)
                ?? Registry.CurrentUser.CreateSubKey(RunKeyPath);
            if (key == null) return false;

            if (enabled)
            {
                string? exe = GetCurrentExecutablePath();
                if (string.IsNullOrWhiteSpace(exe)) return false;
                key.SetValue(ValueName, $"\"{exe}\"", RegistryValueKind.String);
                ShellLogger.Info($"Autostart enabled: \"{exe}\"");
            }
            else
            {
                if (key.GetValue(ValueName) != null)
                {
                    key.DeleteValue(ValueName, throwOnMissingValue: false);
                    ShellLogger.Info("Autostart disabled.");
                }
            }
            return true;
        }
        catch (Exception ex)
        {
            ShellLogger.Error("AutostartService.SetEnabled failed", ex);
            return false;
        }
    }
}
