using FrameWise.Core;

namespace FrameWise.Games;

public sealed record Spec(string? Section, string Key, string Label, SettingOption[] Levels, double Weight, string Impact, string Kind = "quality", bool Editable = true)
{
    public string Id => $"{Section}/{Key}";
}

public sealed record Upscaling(string Name, double Scale);

public sealed record ConfigDefinition
{
    public required string Id { get; init; }
    public required ConfigFormat Format { get; init; }
    public required Func<GameRef, IEnumerable<string>> Files { get; init; }
    public Spec[] Specs { get; init; } = [];
    public Func<ConfigDocument, (int Width, int Height)?> Resolution { get; init; } = _ => null;
    public Func<ConfigDocument, string> Mode { get; init; } = _ => "";
    public Func<ConfigDocument, double?> Cap { get; init; } = _ => null;
    public Func<ConfigDocument, Upscaling?> Upscaler { get; init; } = _ => null;
    public Func<ConfigDocument, bool> FrameGeneration { get; init; } = _ => false;
}

public static class ConfigDefinitions
{
    private const string High = "high";
    private const string Medium = "medium";
    private const string Small = "low";

    private static readonly SettingOption[] OnOff = Options("0:Off", "1:On");
    private static readonly SettingOption[] TrueFalse = Options("False:Off", "True:On");
    private static readonly SettingOption[] TrueFalseLower = Options("false:Off", "true:On");
    private static readonly SettingOption[] YesNo = Options("no:Off", "yes:On");
    private static readonly SettingOption[] Four = Options("0:Low", "1:Medium", "2:High", "3:Ultra");
    private static readonly SettingOption[] Unreal = Options("0:Low", "1:Medium", "2:High", "3:Epic");
    private static readonly SettingOption[] WarThunder = Options("low:Low", "medium:Medium", "high:High", "ultrahigh:Ultra");
    private static readonly SettingOption[] WarThunderHigh = Options("low:Low", "medium:Medium", "high:High");

    public static ConfigDefinition[] All { get; } =
    [
        new()
        {
            Id = "warthunder",
            Format = ConfigFormat.Blk,
            Files = g => [Path.Combine(g.Directory, "config.blk")],
            Resolution = d => Split(d.Get("video", "resolution")),
            Mode = d => d.Get("video", "mode") switch { "fullscreen" => "Fullscreen", "fullscreenwindowed" => "Borderless window", "windowed" => "Windowed", var other => other ?? "" },
            Cap = d => Positive(d.Get("video", "fpsLimit")),
            Upscaler = d =>
            {
                var scale = d.Get("video", "antialiasing_upscaling");
                var mode = d.Get("video", "antialiasing_mode")?.ToUpperInvariant();
                return mode is null || scale is null or "native" ? null : new Upscaling($"{mode} ({scale})", ScaleByName(scale));
            },
            FrameGeneration = d => Positive(d.Get("video", "antialiasing_fgc")) is not null,
            Specs =
            [
                new("video", "vsync", "VSync", YesNo, 0, "", "vsync"),
                new("graphics", "enableBVH", "Ray tracing", YesNo, 0, High, "raytracing"),
                new("graphics", "giQuality", "Global illumination", WarThunderHigh, 1.5, High),
                new("graphics", "shadowQuality", "Shadows", WarThunder, 1.4, High),
                new("graphics", "fxTarget", "Effects", WarThunder, 0.9, Medium),
                new("graphics", "waterQuality", "Water", WarThunder, 0.8, Medium),
                new("graphics", "waterEffectsQuality", "Water effects", WarThunderHigh, 0.4, Small),
                new("graphics", "contactShadowsQuality", "Contact shadows", Options("0:Off", "1:Low", "2:High"), 0.6, Medium),
                new("graphics", "texquality", "Textures (VRAM)", WarThunderHigh, 0.3, "VRAM", "texture"),
                new("graphics", "landquality", "Terrain", Options("0:Minimal", "1:Low", "2:Medium", "3:High", "4:Ultra"), 0.6, Medium),
                new("graphics", "physicsQuality", "Physics (CPU)", Options("0:0", "1:1", "2:2", "3:3", "4:4", "5:5"), 0.3, "CPU")
            ]
        },
        new()
        {
            Id = "unreal",
            Format = ConfigFormat.Ini,
            Files = UnrealFiles,
            Resolution = d => Pair(d.Get(null, "ResolutionSizeX"), d.Get(null, "ResolutionSizeY")),
            Mode = d => (d.Get(null, "LastConfirmedFullscreenMode") ?? d.Get(null, "FullscreenMode")) switch { "0" => "Fullscreen", "1" => "Borderless window", "2" => "Windowed", _ => "" },
            Cap = d => Positive(d.Get(null, "FrameRateLimit")),
            Upscaler = d =>
            {
                var percent = Positive(d.Get("ScalabilityGroups", "sg.ResolutionQuality"));
                var method = d.Get(null, "FortAntiAliasingMethod");
                var name = method is "DLSS" or "FSR" or "XeSS" ? method : percent is < 99 ? "Resolution scaling" : null;
                return name is null ? null : new Upscaling(name, percent is > 0 and < 100 ? percent.Value / 100 : 1);
            },
            FrameGeneration = d => Truthy(d.Get(null, "bEnableDLSSFrameGeneration")),
            Specs =
            [
                new(null, "bUseVSync", "VSync", TrueFalse, 0, "", "vsync"),
                new(null, "bRayTracing", "Ray tracing", TrueFalse, 0, High, "raytracing"),
                new(null, "bUseNanite", "Nanite", TrueFalse, 1.0, High),
                new("ScalabilityGroups", "sg.GlobalIlluminationQuality", "Global illumination", Unreal, 2.0, High),
                new("ScalabilityGroups", "sg.ShadowQuality", "Shadows", Unreal, 1.5, High),
                new("ScalabilityGroups", "sg.ReflectionQuality", "Reflections", Unreal, 1.2, High),
                new("ScalabilityGroups", "sg.EffectsQuality", "Effects", Unreal, 0.9, Medium),
                new("ScalabilityGroups", "sg.FoliageQuality", "Foliage", Unreal, 0.7, Medium),
                new("ScalabilityGroups", "sg.PostProcessQuality", "Post-processing", Unreal, 0.7, Medium),
                new("ScalabilityGroups", "sg.ViewDistanceQuality", "View distance", Unreal, 0.5, "CPU"),
                new("ScalabilityGroups", "sg.ShadingQuality", "Shading", Unreal, 0.4, Small),
                new("ScalabilityGroups", "sg.TextureQuality", "Textures (VRAM)", Unreal, 0.3, "VRAM", "texture")
            ]
        },
        new()
        {
            Id = "cs2",
            Format = ConfigFormat.Valve,
            Files = g => SteamUserFiles(@"730\local\cfg\cs2_video.txt"),
            Resolution = d => Pair(d.Get(null, "setting.defaultres"), d.Get(null, "setting.defaultresheight")),
            Mode = d => d.Get(null, "setting.fullscreen") == "1" ? "Fullscreen" : d.Get(null, "setting.nowindowborder") == "1" ? "Borderless window" : "Windowed",
            Upscaler = d => d.Get(null, "setting.videocfg_fsr_detail") switch
            {
                "1" => new("FSR Ultra Quality", 0.77), "2" => new("FSR Quality", 0.667), "3" => new("FSR Balanced", 0.59), "4" => new("FSR Performance", 0.5), _ => null
            },
            Specs =
            [
                new(null, "setting.mat_vsync", "VSync", OnOff, 0, "", "vsync"),
                new(null, "setting.msaa_samples", "MSAA anti-aliasing", Options("0:Off", "2:2×", "4:4×", "8:8×"), 1.6, High),
                new(null, "setting.videocfg_shadow_quality", "Shadows", Four, 1.4, High),
                new(null, "setting.videocfg_ao_detail", "Ambient occlusion", Options("0:Off", "2:Medium", "3:High"), 0.9, Medium),
                new(null, "setting.videocfg_particle_detail", "Particles", Four, 0.6, Medium),
                new(null, "setting.shaderquality", "Shaders", Options("0:Low", "1:High"), 0.8, Medium),
                new(null, "setting.videocfg_dynamic_shadows", "Dynamic shadows", OnOff, 0.5, Medium),
                new(null, "setting.videocfg_texture_detail", "Textures (VRAM)", Options("0:Low", "1:Medium", "2:High"), 0.3, "VRAM", "texture")
            ]
        },
        new()
        {
            Id = "eafc",
            Format = ConfigFormat.Ini,
            Files = g => new[] { g.Name, g.Name.Replace("EA SPORTS ", "") }.SelectMany(n => new[] { Path.Combine(Paths.Local, n, "fcsetup.ini"), Path.Combine(Paths.Documents, n, "fcsetup.ini") }),
            Resolution = d => Pair(d.Get(null, "RESOLUTIONWIDTH"), d.Get(null, "RESOLUTIONHEIGHT")),
            Mode = d => d.Get(null, "FULLSCREEN") == "1" ? "Fullscreen" : d.Get(null, "WINDOWED_BORDERLESS") == "1" ? "Borderless window" : "Windowed",
            Cap = d => d.Get(null, "MAX_FRAME_RATE_ENABLE") == "1" ? Positive(d.Get(null, "MAX_FRAME_RATE")) : null,
            Specs =
            [
                new(null, "WAITFORVSYNC", "VSync", OnOff, 0, "", "vsync"),
                new(null, "MAX_FRAME_RATE_ENABLE", "FPS cap", OnOff, 0, "", "cap"),
                new(null, "DYNAMIC_RESOLUTION", "Dynamic resolution", OnOff, 0, "", "info", false),
                new(null, "STRAND_BASED_HAIR", "Strand-based hair", OnOff, 1.3, High),
                new(null, "GRAPHICS_QUALITY", "Rendering quality", Four, 1.2, High),
                new(null, "LIGHTING_QUALITY", "Lighting", Four, 1.2, High),
                new(null, "DYNAMIC_AO_QUALITY", "Ambient occlusion", Four, 0.9, Medium),
                new(null, "GRASS_QUALITY", "Grass", Four, 0.9, Medium),
                new(null, "CROWD_QUALITY", "Crowd", Four, 0.8, "CPU"),
                new(null, "EFFECTS_QUALITY", "Effects", Four, 0.6, Medium),
                new(null, "CLOTH_QUALITY", "Kits", Four, 0.4, "CPU"),
                new(null, "MOTION_BLUR", "Motion blur", OnOff, 0.3, Small)
            ]
        },
        new()
        {
            Id = "gtav",
            Format = ConfigFormat.Xml,
            Files = g => (g.Name.Contains("Enhanced") ? new[] { "GTAV Enhanced", "GTA V Enhanced" } : ["GTA V"]).Select(n => Path.Combine(Paths.Documents, "Rockstar Games", n, "settings.xml")),
            Resolution = d => Pair(d.Get("ScreenWidth", "value"), d.Get("ScreenHeight", "value")),
            Mode = d => d.Get("Windowed", "value") switch { "0" => "Fullscreen", "1" => "Windowed", "2" => "Borderless window", _ => "" },
            Specs =
            [
                new("VSync", "value", "VSync", OnOff, 0, "", "vsync"),
                new("MSAA", "value", "MSAA anti-aliasing", Options("0:Off", "2:2×", "4:4×", "8:8×"), 1.8, High),
                new("GrassQuality", "value", "Grass", Four, 1.6, High),
                new("ReflectionMSAA", "value", "Reflection MSAA", Options("0:Off", "2:2×", "4:4×", "8:8×"), 0.6, Medium),
                new("ShadowQuality", "value", "Shadows", Options("1:Normal", "2:High", "3:Very high"), 1.1, High),
                new("ReflectionQuality", "value", "Reflections", Four, 0.8, Medium),
                new("PostFX", "value", "Post-processing", Four, 0.8, Medium),
                new("Shadow_LongShadows", "value", "Long shadows", TrueFalseLower, 0.4, Small),
                new("TextureQuality", "value", "Textures (VRAM)", Options("0:Normal", "1:High", "2:Very high"), 0.3, "VRAM", "texture")
            ]
        },
        new()
        {
            Id = "f1",
            Format = ConfigFormat.Xml,
            Files = g => [Path.Combine(Paths.Documents, "My Games", g.Name, "hardwaresettings", "hardware_settings_config.xml")],
            Resolution = d => Pair(d.Get("resolution", "width"), d.Get("resolution", "height")),
            Mode = d => d.Get("resolution", "displayMode") switch { "0" => "Windowed", "1" => "Fullscreen", "2" => "Borderless window", _ => "" },
            Cap = d => d.Get("resolution", "frameRateLimiterEnabled") == "true" ? Positive(d.Get("resolution", "frameRateLimiterValue")) : null,
            Upscaler = d => d.Get("antialiasing", "dlss") == "true" ? new("DLSS", 0.667) : d.Get("antialiasing", "xess") == "true" ? new("XeSS", 0.667) : null,
            FrameGeneration = d => Positive(d.Get("frame_gen", "mode")) is not null,
            Specs =
            [
                new("resolution", "vsync", "VSync", TrueFalseLower, 0, "", "vsync"),
                new("resolution", "frameRateLimiterEnabled", "FPS cap", TrueFalseLower, 0, "", "cap"),
                new("ssrt", "enabled", "Screen-space reflections", TrueFalseLower, 1.0, High),
                new("lighting", "volumetricFog", "Volumetric fog", TrueFalseLower, 0.8, Medium),
                new("postprocess", "motionBlur", "Motion blur", TrueFalseLower, 0.3, Small),
                new("postprocess", "depthOfField", "Depth of field", TrueFalseLower, 0.3, Small)
            ]
        },
        new()
        {
            Id = "rocketleague",
            Format = ConfigFormat.Ini,
            Files = g => [Path.Combine(Paths.Documents, @"My Games\Rocket League\TAGame\Config\TASystemSettings.ini")],
            Resolution = d => Pair(d.Get("SystemSettings", "ResX"), d.Get("SystemSettings", "ResY")),
            Mode = d => Truthy(d.Get("SystemSettings", "Borderless")) ? "Borderless window" : Truthy(d.Get("SystemSettings", "Fullscreen")) ? "Fullscreen" : "Windowed",
            Specs =
            [
                new("SystemSettings", "UseVsync", "VSync", TrueFalse, 0, "", "vsync"),
                new("SystemSettings", "DynamicShadows", "Dynamic shadows", TrueFalse, 1.2, High),
                new("SystemSettings", "AmbientOcclusion", "Ambient occlusion", TrueFalse, 1.0, High),
                new("SystemSettings", "DetailMode", "World detail", Options("0:Low", "1:Medium", "2:High"), 0.8, Medium),
                new("SystemSettings", "Bloom", "Bloom", TrueFalse, 0.4, Small),
                new("SystemSettings", "DepthOfField", "Depth of field", TrueFalse, 0.5, Medium),
                new("SystemSettings", "MotionBlur", "Motion blur", TrueFalse, 0.4, Small)
            ]
        },
        new()
        {
            Id = "lol",
            Format = ConfigFormat.Ini,
            Files = g => [Path.Combine(g.Directory, "Config", "game.cfg"), Path.Combine(Path.GetDirectoryName(g.Directory) ?? "", "Config", "game.cfg")],
            Resolution = d => Pair(d.Get("General", "Width"), d.Get("General", "Height")),
            Mode = d => d.Get("General", "WindowMode") switch { "0" => "Fullscreen", "1" => "Windowed", "2" => "Borderless window", _ => "" },
            Specs =
            [
                new("General", "WaitForVerticalSync", "VSync", OnOff, 0, "", "vsync"),
                new("Performance", "ShadowQuality", "Shadows", Options("0:Off", "1:Low", "2:Medium", "3:High", "4:Very high"), 1.4, High),
                new("Performance", "EffectsQuality", "Effects", Options("0:Very low", "1:Low", "2:Medium", "3:High", "4:Very high"), 1.0, Medium),
                new("Performance", "EnvironmentQuality", "Environment", Options("0:Very low", "1:Low", "2:Medium", "3:High", "4:Very high"), 0.9, Medium),
                new("Performance", "CharacterQuality", "Characters", Options("0:Very low", "1:Low", "2:Medium", "3:High", "4:Very high"), 0.7, Medium)
            ]
        },
        new()
        {
            Id = "apex",
            Format = ConfigFormat.Valve,
            Files = g => [Path.Combine(Paths.UserProfile, @"Saved Games\Respawn\Apex\local\videoconfig.txt")],
            Resolution = d => Pair(d.Get(null, "setting.defaultres"), d.Get(null, "setting.defaultresheight")),
            Mode = d => d.Get(null, "setting.fullscreen") == "1" ? "Fullscreen" : "Borderless window",
            Specs =
            [
                new(null, "setting.volumetric_lighting", "Volumetric lighting", OnOff, 1.2, High),
                new(null, "setting.csm_enabled", "Sun shadows", OnOff, 1.2, High),
                new(null, "setting.ssao_enabled", "Ambient occlusion", OnOff, 1.0, High)
            ]
        },
        new()
        {
            Id = "minecraft",
            Format = ConfigFormat.Colon,
            Files = g => [Path.Combine(Paths.Roaming, ".minecraft", "options.txt")],
            Mode = d => d.Get(null, "fullscreen") == "true" ? "Fullscreen" : "Windowed",
            Cap = d => Positive(d.Get(null, "maxFps")) is { } fps and < 260 ? fps : null,
            Specs =
            [
                new(null, "enableVsync", "VSync", TrueFalseLower, 0, "", "vsync"),
                new(null, "renderDistance", "Render distance", Options("4:4", "6:6", "8:8", "10:10", "12:12", "16:16", "24:24", "32:32"), 2, High),
                new(null, "simulationDistance", "Simulation distance", Options("5:5", "8:8", "10:10", "12:12", "16:16", "24:24", "32:32"), 1, "CPU"),
                new(null, "graphicsMode", "Graphics", Options("0:Fast", "1:Fancy", "2:Fabulous"), 1, Medium)
            ]
        }
    ];

    public static SettingOption[] Options(params string[] items) => items.Select(i => new SettingOption(i[..i.IndexOf(':')], i[(i.IndexOf(':') + 1)..])).ToArray();

    public static bool Truthy(string? value) => value?.ToLowerInvariant() is "1" or "true" or "yes" or "on";

    public static double? Positive(string? value) =>
        double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var number) && number > 0 ? number : null;

    public static double ScaleByName(string name)
    {
        var value = name.ToLowerInvariant().Replace("_", "").Replace(" ", "");
        return value.Contains("ultraperformance") ? 0.333 : value.Contains("performance") ? 0.5 : value.Contains("balanced") ? 0.58 : value.Contains("ultraquality") ? 0.77 : value.Contains("quality") ? 0.667 : 1;
    }

    public static (int, int)? Pair(string? width, string? height) =>
        int.TryParse(width, out var w) && int.TryParse(height, out var h) && w > 0 && h > 0 ? (w, h) : null;

    public static (int, int)? Split(string? value)
    {
        var parts = value?.Split('x', StringSplitOptions.TrimEntries);
        return parts is { Length: 2 } ? Pair(parts[0], parts[1]) : null;
    }

    private static IEnumerable<string> SteamUserFiles(string relative)
    {
        var root = GameLibrary.SteamPath() is { } steam ? Path.Combine(steam, "userdata") : null;
        return root is null || !Directory.Exists(root) ? [] : Directory.EnumerateDirectories(root).Select(d => Path.Combine(d, relative));
    }

    private static IEnumerable<string> UnrealFiles(GameRef game)
    {
        var projects = new List<string>();
        if (game.Profile?.Project is { } known) projects.Add(known);
        var parts = game.ExePath?.Split('\\') ?? [];
        var binaries = Array.FindLastIndex(parts, p => p.Equals("Binaries", StringComparison.OrdinalIgnoreCase));
        if (binaries > 0) projects.Add(parts[binaries - 1]);
        var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true };
        foreach (var project in projects.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var root = Path.Combine(Paths.Local, project, "Saved", "Config");
            if (Directory.Exists(root))
                foreach (var file in Directory.EnumerateFiles(root, "GameUserSettings.ini", options)) yield return file;
        }
    }
}
