using System.Text;
using System.Text.Json;
using FrameWise.Core;
using Microsoft.Win32;

namespace FrameWise.Games;

public static class GraphicsReader
{
    public static GraphicsConfig Read(GameRef game, SystemFacts facts)
    {
        try
        {
            var (definition, file) = Locate(game);
            if (definition is not null && file is not null) return WithDesktop(Parse(definition, ConfigDocument.Read(file).Text, file), facts);
            if (game.Profile?.Config == "cyberpunk" && Cyberpunk() is { } cyberpunk) return WithDesktop(cyberpunk, facts);
            if (game.Engine == "Unity" && game.ExePath is not null && Unity(game.ExePath) is { } unity) return WithDesktop(unity, facts);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or System.Security.SecurityException) { Log.Error("Graphics settings", ex); }
        return WithDesktop(new GraphicsConfig { Source = "No settings file found" }, facts);
    }

    public static (ConfigDefinition? Definition, string? File) Locate(GameRef game)
    {
        var id = game.Profile?.Config ?? (game.Engine == "Unreal Engine" ? "unreal" : null);
        var definition = ConfigDefinitions.All.FirstOrDefault(d => d.Id == id);
        var file = definition?.Files(game).Where(File.Exists).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
        return (definition, file);
    }

    public static GraphicsConfig Parse(ConfigDefinition definition, string text, string? file)
    {
        var document = new ConfigDocument(definition.Format, text);
        var items = new List<SettingItem>();
        double weighted = 0, total = 0;
        foreach (var spec in definition.Specs)
        {
            var raw = document.Get(spec.Section, spec.Key);
            if (raw is null) continue;
            var index = Array.FindIndex(spec.Levels, l => l.Raw.Equals(raw, StringComparison.OrdinalIgnoreCase));
            double? level = index >= 0 ? (double)index / (spec.Levels.Length - 1) : Interpolate(spec.Levels, raw);
            var lowerIndex = index >= 0 ? index - 1 : LowerNeighbour(spec.Levels, raw);
            var lower = lowerIndex >= 0 ? spec.Levels[lowerIndex] : null;
            if (level is { } value && spec.Weight > 0)
            {
                weighted += value * spec.Weight;
                total += spec.Weight;
            }
            items.Add(new SettingItem
            {
                Id = spec.Id,
                Label = spec.Label,
                Raw = raw,
                Display = index >= 0 ? spec.Levels[index].Label : raw,
                Kind = spec.Kind,
                Level = level,
                Weight = spec.Weight,
                Impact = spec.Impact,
                Editable = spec.Editable,
                Options = spec.Levels.ToList(),
                LowerRaw = lower?.Raw,
                LowerDisplay = lower?.Label
            });
        }
        var resolution = definition.Resolution(document);
        var upscaler = definition.Upscaler(document);
        var vsync = items.FirstOrDefault(i => i.Kind == "vsync");
        return new GraphicsConfig
        {
            File = file,
            Source = file is null ? "" : Path.GetFileName(file),
            Width = resolution?.Width ?? 0,
            Height = resolution?.Height ?? 0,
            DisplayMode = definition.Mode(document),
            VSync = vsync is null ? null : ConfigDefinitions.Truthy(vsync.Raw),
            FpsCap = definition.Cap(document),
            Quality = total > 0 ? Math.Round(weighted / total, 3) : 0.85,
            QualityKnown = total > 0,
            RayTracing = items.Any(i => i.Kind == "raytracing" && ConfigDefinitions.Truthy(i.Raw)),
            Upscaler = upscaler?.Name,
            RenderScale = upscaler?.Scale ?? 1,
            FrameGeneration = definition.FrameGeneration(document),
            Items = items
        };
    }

    private static double? Interpolate(SettingOption[] levels, string raw)
    {
        if (!double.TryParse(raw, out var value) || !double.TryParse(levels[0].Raw, out var min) || !double.TryParse(levels[^1].Raw, out var max) || max <= min) return null;
        return Math.Clamp((value - min) / (max - min), 0, 1);
    }

    private static int LowerNeighbour(SettingOption[] levels, string raw) =>
        double.TryParse(raw, out var value) ? Array.FindLastIndex(levels, l => double.TryParse(l.Raw, out var candidate) && candidate < value) : -1;

    private static GraphicsConfig WithDesktop(GraphicsConfig config, SystemFacts facts) =>
        config.Width > 0 ? config : config with { Width = facts.DesktopWidth, Height = facts.DesktopHeight, ResolutionFromDesktop = true };

    private static GraphicsConfig? Unity(string exe)
    {
        var info = Directory.EnumerateDirectories(Path.GetDirectoryName(exe)!, "*_Data").Select(d => Path.Combine(d, "app.info")).FirstOrDefault(File.Exists);
        if (info is null) return null;
        var lines = File.ReadAllLines(info);
        if (lines.Length < 2) return null;
        using var key = Registry.CurrentUser.OpenSubKey($@"Software\{lines[0].Trim()}\{lines[1].Trim()}");
        if (key is null) return null;
        int? Read(string prefix) => key.GetValueNames().FirstOrDefault(n => n.StartsWith(prefix + "_h", StringComparison.Ordinal)) is { } name ? key.GetValue(name) as int? : null;
        var items = new List<SettingItem>();
        foreach (var (prefix, label) in new[] { ("CustomTier.ShadowQuality", "Shadows"), ("CustomTier.TextureQuality", "Textures"), ("CustomTier.MeshQuality", "Models"), ("CustomTier.MSAAQuality", "Anti-aliasing"), ("CustomTier.CrowdQuality", "Crowd") })
        {
            if (Read(prefix) is not { } value) continue;
            items.Add(new SettingItem { Id = prefix, Label = label, Raw = value.ToString(), Display = $"Level {value}", Level = null });
        }
        return new GraphicsConfig
        {
            Source = "Unity registry settings",
            Width = Read("Screenmanager Resolution Width") ?? 0,
            Height = Read("Screenmanager Resolution Height") ?? 0,
            DisplayMode = Read("Screenmanager Fullscreen mode") switch { 0 => "Fullscreen", 1 => "Borderless window", 2 => "Maximized window", 3 => "Windowed", _ => "" },
            Items = items
        };
    }

    private static GraphicsConfig? Cyberpunk()
    {
        var file = Path.Combine(Paths.Local, @"CD Projekt Red\Cyberpunk 2077\UserSettings.json");
        if (!File.Exists(file)) return null;
        using var json = JsonDocument.Parse(File.ReadAllText(file, Encoding.UTF8));
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in json.RootElement.GetProperty("data").EnumerateArray())
            foreach (var option in group.GetProperty("options").EnumerateArray())
                if (option.TryGetProperty("name", out var name) && option.TryGetProperty("value", out var value)) values.TryAdd(name.GetString() ?? "", value.ToString());
        var resolution = ConfigDefinitions.Split(values.GetValueOrDefault("Resolution"));
        var dlss = values.GetValueOrDefault("DLSS");
        var upscaled = dlss is not null and not "Off";
        var items = new List<SettingItem>();
        double sum = 0;
        var levels = new[] { "Low", "Medium", "High", "Ultra", "Psycho" };
        foreach (var (key, label) in new[] { ("ScreenSpaceReflectionsQuality", "Screen-space reflections"), ("VolumetricFogResolution", "Volumetric fog"), ("VolumetricCloudsQuality", "Clouds"), ("AmbientOcclusion", "Ambient occlusion"), ("CascadedShadowsResolution", "Shadow resolution"), ("CrowdDensity", "Crowd") })
        {
            if (!values.TryGetValue(key, out var raw)) continue;
            var index = Array.IndexOf(levels, raw);
            double? level = index < 0 ? null : Math.Min(1, index / 3d);
            if (level is { } known) sum += known;
            items.Add(new SettingItem { Id = key, Label = label, Raw = raw, Display = raw, Level = level, Weight = 1, Impact = "medium" });
        }
        var ranked = items.Count(i => i.Level is not null);
        return new GraphicsConfig
        {
            File = file,
            Source = Path.GetFileName(file),
            Width = resolution?.Item1 ?? 0,
            Height = resolution?.Item2 ?? 0,
            DisplayMode = values.GetValueOrDefault("WindowMode") ?? "",
            VSync = values.TryGetValue("VSync", out var vsync) ? vsync is not ("0" or "Off" or "False") : null,
            FpsCap = ConfigDefinitions.Truthy(values.GetValueOrDefault("MaximumFPS_OnOff")) ? ConfigDefinitions.Positive(values.GetValueOrDefault("MaximumFPS_Value")) : null,
            RayTracing = ConfigDefinitions.Truthy(values.GetValueOrDefault("RayTracing")),
            Upscaler = upscaled ? $"DLSS {dlss}" : null,
            RenderScale = upscaled ? ConfigDefinitions.ScaleByName(dlss!) : 1,
            FrameGeneration = values.TryGetValue("DLSSFrameGen", out var fg) && ConfigDefinitions.Truthy(fg),
            Quality = ranked > 0 ? sum / ranked : 0.85,
            QualityKnown = ranked > 0,
            Items = items
        };
    }
}
