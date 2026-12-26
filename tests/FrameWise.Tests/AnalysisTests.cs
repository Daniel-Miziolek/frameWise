using FrameWise.Analysis;
using FrameWise.Core;
using FrameWise.Games;
using FrameWise.Monitoring;
using FrameWise.Optimization;

namespace FrameWise.Tests;

public class AnalysisTests
{
    private static readonly SystemSpecs Specs = new() { Cpu = "Intel Core i7-14700KF", Gpu = "NVIDIA GeForce RTX 4070", CpuScore = 100, GpuScore = 100, CpuScoreKnown = true, GpuScoreKnown = true, RamGb = 32, VramGb = 12, RamModules = [new(16, 3200, 3200, "", ""), new(16, 3200, 3200, "", "")] };
    private static readonly SystemFacts Facts = new() { RefreshRate = 144, MaxRefreshRate = 144, SystemDriveFreeGb = 300, SystemDriveTotalGb = 1000, DesktopWidth = 2560, DesktopHeight = 1440 };
    private static readonly GraphicsConfig Config = new() { Width = 2560, Height = 1440, Quality = 1, QualityKnown = true };
    private static GameProfile Profile(string id) => GameLibrary.Profiles.First(p => p.Id == id);

    [Theory]
    [InlineData("KF3200C16D4/32GX", 3200)]
    [InlineData("KF432C16BBK2/32", 3200)]
    [InlineData("KF560C36BBEK2-32", 6000)]
    [InlineData("CMK32GX4M2B3600C18", 3600)]
    [InlineData("F5-6000J3038F16G", 6000)]
    [InlineData("BL8G32C16U4B.M8FE", 3200)]
    [InlineData("M378A1K43CB2-CTD", null)]
    public void Reads_rated_memory_speed(string part, int? expected) => Assert.Equal(expected, SystemInspector.RatedSpeed(part));

    [Theory]
    [InlineData("NVIDIA GeForce RTX 4070", 100)]
    [InlineData("NVIDIA GeForce RTX 4070 Ti SUPER", 131)]
    [InlineData("NVIDIA GeForce RTX 4070 Laptop GPU", 66)]
    [InlineData("AMD Radeon RX 7900 XTX", 160)]
    public void Scores_gpu(string name, double score) => Assert.Equal((score, true), HardwareScores.Gpu(name));

    [Theory]
    [InlineData("AMD Ryzen 7 5800X3D 8-Core Processor", 92)]
    [InlineData("Intel Core i5-9600K", 56)]
    [InlineData("AMD Ryzen 5 9600X 6-Core Processor", 91)]
    [InlineData("Intel Core i7-7700K", 51)]
    [InlineData("AMD Ryzen 7 7700X", 90)]
    [InlineData("Intel Core Ultra 7 265K", 95)]
    public void Scores_cpu_by_vendor(string name, double score) => Assert.Equal((score, true), HardwareScores.Cpu(name, 8));

    [Fact]
    public void Estimate_reacts_to_settings()
    {
        var profile = Profile("cyberpunk");
        var full = FpsEstimator.Estimate(Specs, Facts, profile, Config);
        Assert.True(FpsEstimator.Estimate(Specs, Facts, profile, Config with { Quality = 0.3 }).Expected > full.Expected);
        Assert.True(FpsEstimator.Estimate(Specs, Facts, profile, Config with { RayTracing = true }).Expected < full.Expected);
        Assert.True(FpsEstimator.Estimate(Specs, Facts, profile, Config with { Width = 3840, Height = 2160 }).Expected < full.Expected);
        Assert.True(FpsEstimator.Estimate(Specs, Facts, profile, Config with { RenderScale = 0.667 }).Expected > full.Expected);
    }

    [Fact]
    public void Estimate_respects_cap_and_vsync()
    {
        var cs = Profile("cs2");
        var vsync = FpsEstimator.Estimate(Specs, Facts, cs, Config with { VSync = true });
        Assert.Equal(144, vsync.Expected);
        Assert.Equal("cap", vsync.Limiter);
        Assert.Equal(60, FpsEstimator.Estimate(Specs, Facts, cs, Config with { FpsCap = 60 }).Expected);
    }

    [Fact]
    public void Frame_statistics_find_average_low_and_stutter()
    {
        var times = new List<double> { 0 };
        for (var i = 1; i <= 1000; i++) times.Add(times[^1] + (i % 250 == 0 ? 60 : 10));
        var stats = FrameMonitor.Compute([.. times], false, "DirectX")!;
        Assert.InRange(stats.AverageFps, 97, 100);
        Assert.InRange(stats.Low1Percent, 30, 40);
        Assert.Equal(4, stats.StutterCount);
    }

    [Fact]
    public void Picks_busiest_swapchain()
    {
        using var monitor = new FrameMonitor();
        for (var i = 0; i < 400; i++)
        {
            monitor.Add(7, false, 1, 0, i * 5, "DirectX");
            if (i % 10 == 0) monitor.Add(7, false, 2, 1, i * 5, "DirectX");
        }
        Assert.InRange(monitor.Stats(7)!.AverageFps, 199, 201);
    }

    private static DiagnosticContext Slow(HardwareWindow window) => new()
    {
        Specs = Specs, Facts = Facts, Window = window, Config = Config,
        Game = new GameRef { Name = "Test", Directory = @"D:\Test", Running = true, Foreground = true, Profile = Profile("cs2") },
        Estimate = FpsEstimator.Estimate(Specs, Facts, Profile("cs2"), Config),
        Frames = new FrameStats { AverageFps = 60, Fps = 60, Low1Percent = 45, WindowSeconds = 30 }
    };

    private static string Cause(DiagnosticContext context) => PerformanceDoctor.Analyze(context).First(i => i.Cause).Id;

    [Fact]
    public void Finds_main_cause()
    {
        Assert.Equal("gpu_thermal", Cause(Slow(new HardwareWindow { Samples = 30, GpuLoad = 97, GpuTemp = 89, ThermalThrottleShare = 0.8 })));
        Assert.Equal("vram", Cause(Slow(new HardwareWindow { Samples = 30, GpuLoad = 80, VramPercent = 98 })));
        Assert.Equal("cpu_bound", Cause(Slow(new HardwareWindow { Samples = 30, GpuLoad = 45, CpuMaxThread = 97 })));
        Assert.Equal("gpu_bound", Cause(Slow(new HardwareWindow { Samples = 30, GpuLoad = 98, CpuMaxThread = 40 })));
        Assert.Equal("waiting", Cause(Slow(new HardwareWindow { Samples = 30, GpuLoad = 30, CpuMaxThread = 40 })));
    }

    [Fact]
    public void Slow_memory_is_the_cause_only_when_gpu_has_headroom()
    {
        var specs = Specs with { RamModules = [new(16, 2400, 3200, "KF", ""), new(16, 2400, 3200, "KF", "")] };
        var slow = new FrameStats { AverageFps = 150, Fps = 150, Low1Percent = 80, WindowSeconds = 30 };
        var cpu = Slow(new HardwareWindow { Samples = 30, GpuLoad = 50, CpuMaxThread = 97 }) with { Specs = specs, Frames = slow };
        var gpu = Slow(new HardwareWindow { Samples = 30, GpuLoad = 98 }) with { Specs = specs };
        Assert.Equal("xmp", Cause(cpu));
        Assert.Equal("gpu_bound", Cause(gpu));
    }

    [Fact]
    public void Even_pacing_means_external_cap_not_slow_memory()
    {
        var specs = Specs with { RamModules = [new(16, 2400, 3200, "KF", ""), new(16, 2400, 3200, "KF", "")] };
        var context = Slow(new HardwareWindow { Samples = 30, GpuLoad = 12, CpuMaxThread = 97 }) with { Specs = specs, Frames = new FrameStats { AverageFps = 60, Fps = 60, Low1Percent = 57, WindowSeconds = 30 } };
        Assert.Equal("external_cap", Cause(context));
        Assert.Single(PerformanceDoctor.Analyze(context), i => i.Cause);
    }

    [Fact]
    public void Background_game_is_not_judged()
    {
        var context = Slow(new HardwareWindow { Samples = 30, GpuLoad = 10 });
        context = context with { Game = context.Game! with { Foreground = false } };
        Assert.DoesNotContain(PerformanceDoctor.Analyze(context), i => i.Cause);
        Assert.Equal("background", PerformanceDoctor.Judge(context, [], true).State);
    }

    [Theory]
    [InlineData("close_program", "process", "lsass")]
    [InlineData("lower_priority", "process", "csrss")]
    [InlineData("change_game_setting", "setting", "../x")]
    [InlineData("format_disk", "x", "y")]
    public void Blocks_actions_outside_the_catalog(string id, string key, string value)
    {
        var context = new ActionContext(null, Config, Facts, [new("lsass", "", 1, 1, 0, 1, false, false)], []);
        Assert.False(ActionCatalog.Apply(new ActionCall(id, new() { [key] = value }), context).Ok);
    }

    [Fact]
    public void Refuses_to_edit_settings_of_running_game()
    {
        var item = new SettingItem { Id = "a/b", Raw = "2", Editable = true, Options = [new("1", "Low"), new("2", "High")] };
        var context = new ActionContext(new GameRef { Running = true }, Config with { File = "x", Items = [item] }, Facts, [], []);
        Assert.Contains("Close the game", ActionCatalog.Blocked(new ActionCall("change_game_setting", new() { ["setting"] = "a/b", ["value"] = "1" }), context));
    }

    [Theory]
    [InlineData("Rust", "rust")]
    [InlineData("Trust", null)]
    [InlineData("Grand Theft Auto V Enhanced", "gtave")]
    [InlineData("Grand Theft Auto V", "gtav")]
    public void Matches_profile_by_name(string name, string? id) => Assert.Equal(id, GameLibrary.FindProfile(name, null)?.Id);
}
