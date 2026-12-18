using System.IO;

namespace SertachUI.Services;

internal static class ShellLogger
{
    private static readonly object Sync = new();
    public static string LogFilePath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "sertachUI",
        "sertachui.log");

    public static void Reset()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LogFilePath)!);
            File.WriteAllText(LogFilePath, $"=== Sertach UI started at {DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} (PID {Environment.ProcessId}) ==={Environment.NewLine}");
        }
        catch
        {
            // Ignore logging failures
        }
    }

    public static void Info(string message)
    {
        Write("INFO", message);
    }

    public static void Error(string message, Exception? ex = null)
    {
        string text = ex == null ? message : $"{message} | {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}";
        Write("ERROR", text);
    }

    private static void Write(string level, string message)
    {
        try
        {
            lock (Sync)
            {
                File.AppendAllText(LogFilePath, $"[{DateTime.Now:HH:mm:ss.fff}] [{level}] {message}{Environment.NewLine}");
            }
        }
        catch
        {
            // Ignore logging failures
        }
    }
}
