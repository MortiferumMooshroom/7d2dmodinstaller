using Microsoft.Win32;
using ModManager.Api.Models;

namespace ModManager.Api.Services;

public sealed class GamePathService
{
    private static readonly string[] KnownRelativePaths =
    [
        @"steamapps\common\7 Days To Die",
        @"steamapps\common\7DaysToDie"
    ];

    public DetectGamePathResponse Detect()
    {
        foreach (var path in EnumerateCandidatePaths())
        {
            if (IsValidGamePath(path))
            {
                return new DetectGamePathResponse(true, path, Path.Combine(path, "Mods"));
            }
        }

        return new DetectGamePathResponse(false, null, null);
    }

    public static bool IsValidGamePath(string path)
    {
        if (!Directory.Exists(path))
            return false;

        var exe = Path.Combine(path, "7DaysToDie.exe");
        return File.Exists(exe) || Directory.Exists(Path.Combine(path, "Mods"));
    }

    private static IEnumerable<string> EnumerateCandidatePaths()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var steamRoot in GetSteamInstallPaths())
        {
            foreach (var relative in KnownRelativePaths)
            {
                var candidate = Path.Combine(steamRoot, relative);
                if (seen.Add(candidate))
                    yield return candidate;
            }

            foreach (var libraryRoot in GetSteamLibraryRoots(steamRoot))
            {
                foreach (var relative in KnownRelativePaths)
                {
                    var candidate = Path.Combine(libraryRoot, relative);
                    if (seen.Add(candidate))
                        yield return candidate;
                }
            }
        }
    }

    private static IEnumerable<string> GetSteamInstallPaths()
    {
        string? steamPath = null;

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            steamPath = key?.GetValue("SteamPath") as string;
        }
        catch
        {
            // ignored
        }

        if (string.IsNullOrWhiteSpace(steamPath))
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Valve\Steam");
                steamPath = key?.GetValue("InstallPath") as string;
            }
            catch
            {
                // ignored
            }
        }

        if (!string.IsNullOrWhiteSpace(steamPath) && Directory.Exists(steamPath))
            yield return steamPath;
    }

    private static IEnumerable<string> GetSteamLibraryRoots(string steamPath)
    {
        var vdfPath = Path.Combine(steamPath, "steamapps", "libraryfolders.vdf");
        if (!File.Exists(vdfPath))
            yield break;

        foreach (var line in File.ReadLines(vdfPath))
        {
            var trimmed = line.Trim();
            if (!trimmed.StartsWith("\"path\"", StringComparison.OrdinalIgnoreCase))
                continue;

            var start = trimmed.IndexOf('"', 6);
            if (start < 0)
                continue;

            var end = trimmed.LastIndexOf('"');
            if (end <= start)
                continue;

            var libraryPath = trimmed[start..end].Replace(@"\\", @"\");
            if (Directory.Exists(libraryPath))
                yield return libraryPath;
        }
    }
}
