using System.Text.Json;
using System.Text.RegularExpressions;
using FrameWise.Core;
using Microsoft.Win32;

namespace FrameWise.Games;

public static partial class GameLibrary
{
    private static readonly string[] IgnoredNames = ["steamworks", "redistributable", "proton", "steam linux", "soundtrack", "dedicated server", "steamvr"];
    private static readonly string[] IgnoredExes =
    [
        "crash", "report", "launcher", "setup", "install", "unins", "redist", "prereq", "anticheat", "easyanti", "eac", "battleye", "beservice", "_be.exe",
        "helper", "cef", "webview", "overlay", "bootstrap", "updater", "update", "service", "dotnet", "createdump", "bpreport", "downloader", "touchup",
        "cleanup", "activation", "benchmarktool", "vc_", "dxsetup", "shadercompileworker", "epicwebhelper", "mlauncher"
    ];

    public static List<GameProfile> Profiles { get; } = Json.Resource<List<GameProfile>>("games.json");

    public static List<InstalledGame> Scan()
    {
        var games = new List<InstalledGame>();
        foreach (var source in new Func<IEnumerable<(string Name, string Dir, string Platform)>>[] { Steam, Epic, Gog, Riot, ElectronicArts, Uninstall, Xbox, LooseFolders })
        {
            try
            {
                foreach (var (name, dir, platform) in source())
                {
                    var full = Normalize(dir);
                    if (full.Length < 4 || !Directory.Exists(full)) continue;
                    if (IgnoredNames.Any(i => name.Contains(i, StringComparison.OrdinalIgnoreCase))) continue;
                    if (games.Any(g => IsInside(full, g.Directory) || IsInside(g.Directory, full))) continue;
                    games.Add(new InstalledGame { Id = full.ToLowerInvariant(), Name = CleanName(name), Directory = full, Platform = platform, Known = FindProfile(name, null) is not null });
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or System.Security.SecurityException) { Log.Error("Game library", ex); }
        }
        return games.OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public static GameProfile? FindProfile(string name, string? exe)
    {
        if (exe is not null)
        {
            var file = Path.GetFileName(exe);
            var byExe = Profiles.FirstOrDefault(p => p.Exes.Contains(file, StringComparer.OrdinalIgnoreCase));
            if (byExe is not null) return byExe;
        }
        var plain = CleanName(name);
        return Profiles.FirstOrDefault(p => p.Match.Any(m => p.Exact
            ? plain.Equals(m, StringComparison.OrdinalIgnoreCase)
            : plain.Contains(m, StringComparison.OrdinalIgnoreCase)));
    }

    public static bool IsIgnoredExe(string path)
    {
        var name = Path.GetFileName(path);
        return IgnoredExes.Any(i => name.Contains(i, StringComparison.OrdinalIgnoreCase));
    }

    public static bool IsInside(string path, string directory) =>
        path.Equals(directory, StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith(directory.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);

    public static string? FindExecutable(InstalledGame game)
    {
        var profile = FindProfile(game.Name, null);
        var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 5, IgnoreInaccessible = true };
        FileInfo? best = null;
        foreach (var path in Directory.EnumerateFiles(game.Directory, "*.exe", options))
        {
            if (path.Contains("arm64", StringComparison.OrdinalIgnoreCase)) continue;
            if (profile?.Exes.Contains(Path.GetFileName(path), StringComparer.OrdinalIgnoreCase) == true) return path;
            if (IsIgnoredExe(path)) continue;
            var file = new FileInfo(path);
            var shipping = path.EndsWith("-Shipping.exe", StringComparison.OrdinalIgnoreCase);
            var bestShipping = best?.Name.EndsWith("-Shipping.exe", StringComparison.OrdinalIgnoreCase) ?? false;
            if (best is null || (shipping && !bestShipping) || (shipping == bestShipping && file.Length > best.Length)) best = file;
        }
        return best?.FullName;
    }

    public static string DetectEngine(string directory, string? exe)
    {
        var folder = exe is null ? directory : Path.GetDirectoryName(exe)!;
        if (File.Exists(Path.Combine(folder, "UnityPlayer.dll"))) return "Unity";
        if (exe is not null && exe.Contains(@"\Binaries\Win", StringComparison.OrdinalIgnoreCase)) return "Unreal Engine";
        if (folder.Contains(@"\bin\win64", StringComparison.OrdinalIgnoreCase) && File.Exists(Path.Combine(folder, "engine2.dll"))) return "Source 2";
        if (Directory.Exists(Path.Combine(directory, "Data")) && File.Exists(Path.Combine(directory, "Engine.Render.Core2.PlatformPcDx12.dll"))) return "Frostbite";
        return "";
    }

    private static IEnumerable<(string, string, string)> Steam()
    {
        if (SteamPath() is not { } steam) yield break;
        var index = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { steam };
        if (File.Exists(index))
            foreach (Match match in VdfPath().Matches(File.ReadAllText(index))) roots.Add(Normalize(match.Groups[1].Value.Replace(@"\\", @"\")));
        foreach (var root in roots)
        {
            var apps = Path.Combine(root, "steamapps");
            if (!Directory.Exists(apps)) continue;
            foreach (var manifest in Directory.EnumerateFiles(apps, "appmanifest_*.acf"))
            {
                var text = File.ReadAllText(manifest);
                var name = VdfName().Match(text).Groups[1].Value;
                var dir = VdfInstallDir().Match(text).Groups[1].Value;
                if (name.Length > 0 && dir.Length > 0) yield return (name, Path.Combine(apps, "common", dir), "Steam");
            }
        }
    }

    public static string? SteamPath()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
        return key?.GetValue("SteamPath") is string path ? Normalize(path) : null;
    }

    private static IEnumerable<(string, string, string)> Epic()
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Epic\EpicGamesLauncher\Data\Manifests");
        if (!Directory.Exists(folder)) yield break;
        foreach (var file in Directory.EnumerateFiles(folder, "*.item"))
        {
            using var json = JsonDocument.Parse(File.ReadAllText(file));
            var root = json.RootElement;
            if (root.TryGetProperty("DisplayName", out var name) && root.TryGetProperty("InstallLocation", out var dir))
                yield return (name.GetString() ?? "", dir.GetString() ?? "", "Epic Games");
        }
    }

    private static IEnumerable<(string, string, string)> Gog()
    {
        using var root = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\GOG.com\Games");
        foreach (var id in root?.GetSubKeyNames() ?? [])
        {
            using var key = root!.OpenSubKey(id);
            if (key?.GetValue("gameName") is string name && key.GetValue("path") is string path) yield return (name, path, "GOG");
        }
    }

    private static IEnumerable<(string, string, string)> Riot()
    {
        var file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Riot Games\RiotClientInstalls.json");
        if (!File.Exists(file)) yield break;
        using var json = JsonDocument.Parse(File.ReadAllText(file));
        if (!json.RootElement.TryGetProperty("associated_client", out var clients)) yield break;
        foreach (var client in clients.EnumerateObject())
        {
            var path = Normalize(client.Name);
            var name = path.Contains("VALORANT", StringComparison.OrdinalIgnoreCase) ? "VALORANT" : Path.GetFileName(path);
            yield return (name, path, "Riot Games");
        }
    }

    private static IEnumerable<(string, string, string)> ElectronicArts()
    {
        foreach (var root in new[] { @"SOFTWARE\EA Games", @"SOFTWARE\EA Sports", @"SOFTWARE\WOW6432Node\EA Games", @"SOFTWARE\WOW6432Node\EA Sports" })
        {
            using var parent = Registry.LocalMachine.OpenSubKey(root);
            foreach (var id in parent?.GetSubKeyNames() ?? [])
            {
                using var key = parent!.OpenSubKey(id);
                if (key?.GetValue("Install Dir") is string path) yield return (key.GetValue("DisplayName") as string ?? id, path, "EA");
            }
        }
    }

    private static IEnumerable<(string, string, string)> Uninstall()
    {
        string[] publishers = ["Blizzard", "Activision", "Ubisoft", "Rockstar", "Electronic Arts", "Bethesda", "Mojang"];
        string[] tools = ["launcher", "battle.net", "connect", "social club", "ea app", "origin", "overlay"];
        foreach (var root in new[] { @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall" })
        {
            using var parent = Registry.LocalMachine.OpenSubKey(root);
            foreach (var id in parent?.GetSubKeyNames() ?? [])
            {
                using var key = parent!.OpenSubKey(id);
                if (key?.GetValue("DisplayName") is not string name || key.GetValue("InstallLocation") is not string { Length: > 3 } path) continue;
                var publisher = key.GetValue("Publisher") as string ?? "";
                if (!publishers.Any(p => publisher.Contains(p, StringComparison.OrdinalIgnoreCase)) || tools.Any(t => name.Contains(t, StringComparison.OrdinalIgnoreCase))) continue;
                yield return (name, path, publisher.Split(' ')[0]);
            }
        }
    }

    private static IEnumerable<(string, string, string)> Xbox()
    {
        foreach (var drive in FixedDrives())
        {
            var root = Path.Combine(drive, "XboxGames");
            if (!Directory.Exists(root)) continue;
            foreach (var dir in Directory.EnumerateDirectories(root))
                if (Directory.Exists(Path.Combine(dir, "Content")) && !dir.EndsWith("GameSave", StringComparison.OrdinalIgnoreCase)) yield return (Path.GetFileName(dir), dir, "Xbox");
        }
    }

    private static IEnumerable<(string, string, string)> LooseFolders()
    {
        foreach (var drive in FixedDrives())
            foreach (var parent in new[] { "Games", "Gry", @"Program Files\EA Games", @"Program Files (x86)\Ubisoft\Ubisoft Game Launcher\games" })
            {
                var root = Path.Combine(drive, parent);
                if (!Directory.Exists(root)) continue;
                foreach (var dir in Directory.EnumerateDirectories(root))
                    if (Directory.EnumerateFiles(dir, "*.exe").Any()) yield return (Path.GetFileName(dir), dir, "Local folder");
            }
    }

    private static IEnumerable<string> FixedDrives() => DriveInfo.GetDrives().Where(d => d is { DriveType: DriveType.Fixed, IsReady: true }).Select(d => d.RootDirectory.FullName);

    private static string Normalize(string path)
    {
        try { return path.Length == 0 ? "" : Path.GetFullPath(path.Trim('"').Replace('/', '\\')).TrimEnd('\\'); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException) { return ""; }
    }

    private static string CleanName(string name) => name.Replace("™", "").Replace("®", "").Replace("©", "").Trim();

    [GeneratedRegex("\"path\"\\s+\"([^\"]+)\"")] private static partial Regex VdfPath();
    [GeneratedRegex("\"name\"\\s+\"([^\"]+)\"")] private static partial Regex VdfName();
    [GeneratedRegex("\"installdir\"\\s+\"([^\"]+)\"")] private static partial Regex VdfInstallDir();
}
