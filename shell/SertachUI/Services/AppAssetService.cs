using System.IO;
using System.Reflection;

namespace SertachUI.Services;

internal static class AppAssetService
{
    private const string UiResourcePrefix = "SertachUI.Ui.";
    private const string LocaleResourcePrefix = "SertachUI.Locales.";

    private static readonly string AppDataDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "sertachUI",
        "App");

    public static string UiDirectory => Path.Combine(AppDataDirectory, "ui");
    public static string LocalesDirectory => Path.Combine(AppDataDirectory, "locales");

    public static void EnsureExtracted()
    {
        Assembly assembly = typeof(AppAssetService).Assembly;
        string[] resources = assembly.GetManifestResourceNames();
        string[] bundledResources = resources
            .Where(name => name.StartsWith(UiResourcePrefix, StringComparison.Ordinal)
                || name.StartsWith(LocaleResourcePrefix, StringComparison.Ordinal))
            .ToArray();
        ShellLogger.Info($"Embedded app resource count={bundledResources.Length}: {string.Join(", ", bundledResources)}");
        int extracted = 0;

        foreach (string resourceName in resources)
        {
            string? relativePath = null;
            string? destinationRoot = null;

            if (resourceName.StartsWith(UiResourcePrefix, StringComparison.Ordinal))
            {
                relativePath = resourceName[UiResourcePrefix.Length..].Replace('\\', Path.DirectorySeparatorChar);
                destinationRoot = UiDirectory;
            }
            else if (resourceName.StartsWith(LocaleResourcePrefix, StringComparison.Ordinal))
            {
                relativePath = resourceName[LocaleResourcePrefix.Length..];
                destinationRoot = LocalesDirectory;
            }

            if (relativePath == null || destinationRoot == null)
            {
                continue;
            }

            string destination = Path.GetFullPath(Path.Combine(destinationRoot, relativePath));
            string normalizedRoot = Path.GetFullPath(destinationRoot) + Path.DirectorySeparatorChar;
            if (!destination.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"Bundled asset has an invalid path: {resourceName}");
            }

            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            using Stream source = assembly.GetManifestResourceStream(resourceName)
                ?? throw new InvalidDataException($"Bundled asset could not be opened: {resourceName}");
            using var target = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.Read);
            source.CopyTo(target);
            extracted++;
        }

        if (extracted == 0 || !File.Exists(Path.Combine(UiDirectory, "index.html")))
        {
            throw new InvalidOperationException("Sertach UI's embedded interface files are missing from this executable.");
        }
        ShellLogger.Info($"Extracted {extracted} embedded UI and locale file(s).");
    }
}
