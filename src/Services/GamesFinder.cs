using Microsoft.Win32;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NexusOptimizer;

public static class GamesFinder
{
    public const string Cs2 = "cs2.exe";
    public const string Fortnite = "FortniteClient-Win64-Shipping.exe";
    public static bool Valid(string? path, string exe) => path != null && Path.IsPathFullyQualified(path) &&
        !path.StartsWith(@"\\") && Path.GetFileName(path).Equals(exe, StringComparison.OrdinalIgnoreCase) && File.Exists(path);

    public static string Find(Preferences prefs)
    {
        string? cs = Valid(prefs.Cs2, Cs2) ? prefs.Cs2 : null;
        string? fn = Valid(prefs.Fortnite, Fortnite) ? prefs.Fortnite : null;
        var steam = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam");
        var libraries = new List<string> { steam };
        var config = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
        if (File.Exists(config))
            TryRead(() =>
            {
                foreach (Match match in Regex.Matches(File.ReadAllText(config), "\"path\"\\s*\"([^\"]+)\""))
                    libraries.Add(match.Groups[1].Value.Replace(@"\\", @"\"));
            });
        foreach (var lib in libraries)
        {
            var path = Path.Combine(lib, @"steamapps\common\Counter-Strike Global Offensive\game\bin\win64", Cs2);
            if (Valid(path, Cs2)) cs ??= path;
        }

        var epic = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Epic\EpicGamesLauncher\Data\Manifests");
        var folders = new List<string> { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Epic Games\Fortnite") };
        if (Directory.Exists(epic))
            TryRead(() =>
            {
                foreach (var item in Directory.EnumerateFiles(epic, "*.item"))
                    TryRead(() =>
                    {
                        using var doc = JsonDocument.Parse(File.ReadAllText(item));
                        if (doc.RootElement.TryGetProperty("InstallLocation", out var p) && p.GetString() is string folder)
                            folders.Add(folder);
                    });
            });
        foreach (var folder in folders)
        {
            var path = Path.Combine(folder, @"FortniteGame\Binaries\Win64", Fortnite);
            if (Valid(path, Fortnite)) fn ??= path;
        }
        return $"CS2    {cs ?? "Укажите путь"}\nFortnite    {fn ?? "Укажите путь"}";
    }

    static void TryRead(Action read)
    {
        try { read(); }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or InvalidOperationException) { }
    }
}
