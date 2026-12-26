using FrameWise.Core;
using FrameWise.Monitoring;

namespace FrameWise.Analysis;

public sealed record HardwareWindow
{
    public int Samples { get; init; }
    public double CpuLoad { get; init; }
    public double CpuMaxThread { get; init; }
    public double? CpuTemp { get; init; }
    public double? CpuTempPeak { get; init; }
    public double? CpuClockMhz { get; init; }
    public double GpuLoad { get; init; }
    public double? GpuTemp { get; init; }
    public double? GpuHotspot { get; init; }
    public double? GpuPowerW { get; init; }
    public double VramPercent { get; init; }
    public double RamPercent { get; init; }
    public double ThermalThrottleShare { get; init; }
    public double SlowdownShare { get; init; }

    public static HardwareWindow From(IReadOnlyCollection<HardwareSample> samples)
    {
        if (samples.Count == 0) return new HardwareWindow();
        double? Average(Func<HardwareSample, double?> pick)
        {
            var values = samples.Select(pick).OfType<double>().ToArray();
            return values.Length == 0 ? null : Math.Round(values.Average(), 1);
        }
        return new HardwareWindow
        {
            Samples = samples.Count,
            CpuLoad = Average(s => s.CpuLoad) ?? 0,
            CpuMaxThread = Average(s => s.CpuMaxThread) ?? 0,
            CpuTemp = Average(s => s.CpuTemp),
            CpuTempPeak = samples.Max(s => s.CpuTemp),
            CpuClockMhz = Average(s => s.CpuClockMhz),
            GpuLoad = Average(s => s.GpuLoad) ?? 0,
            GpuTemp = Average(s => s.GpuTemp),
            GpuHotspot = Average(s => s.GpuHotspot),
            GpuPowerW = Average(s => s.GpuPowerW),
            VramPercent = Average(s => s.VramTotalMb is > 0 ? s.VramUsedMb / s.VramTotalMb * 100 : null) ?? 0,
            RamPercent = Average(s => s.RamTotalGb > 0 ? s.RamUsedGb / s.RamTotalGb * 100 : null) ?? 0,
            ThermalThrottleShare = samples.Count(s => s.GpuThermalThrottle) / (double)samples.Count,
            SlowdownShare = samples.Count(s => s.GpuHardwareSlowdown) / (double)samples.Count
        };
    }
}

public sealed record DiagnosticContext
{
    public required SystemSpecs Specs { get; init; }
    public required SystemFacts Facts { get; init; }
    public required HardwareWindow Window { get; init; }
    public HardwareSample? Latest { get; init; }
    public GameRef? Game { get; init; }
    public GraphicsConfig? Config { get; init; }
    public FpsEstimate? Estimate { get; init; }
    public FrameStats? Frames { get; init; }
    public List<ProcessUsage> Processes { get; init; } = [];
}

public static class PerformanceDoctor
{
    private static readonly Guid Balanced = new("381b4222-f694-41f0-9685-ff5bb260df2e");
    private static readonly Guid Saver = new("a1841308-3541-4fab-bc81-f71556f20b4a");

    public static bool IsMeasured(DiagnosticContext c) => c.Game is { Running: true, Foreground: true } && c.Frames is { WindowSeconds: >= 8 } && c.Window.Samples >= 8;

    public static bool IsBelow(DiagnosticContext c) => IsMeasured(c) && c.Estimate is { } estimate && c.Frames!.AverageFps < estimate.Low;

    public static bool IsExternallyLimited(DiagnosticContext c) =>
        IsBelow(c) && c.Window.GpuLoad < 90 && c.Frames!.Low1Percent >= c.Frames.AverageFps * 0.88
        && !(c.Frames.VSyncActive && Math.Abs(c.Frames.AverageFps - c.Facts.RefreshRate) < c.Facts.RefreshRate * 0.05);

    private static bool SlowMemoryExplains(DiagnosticContext c, bool below) =>
        below && c.Window.GpuLoad < 90 && c.Window.CpuMaxThread >= 80 && c.Frames!.AverageFps >= c.Estimate!.Expected * 0.6;

    public static Verdict Judge(DiagnosticContext c, List<Issue> issues, bool frameTracking)
    {
        if (c.Game is null || c.Estimate is null) return new("idle", "Waiting for a game", "Start a game or choose one from the list to check its settings and expected FPS.");
        var estimate = c.Estimate;
        if (!c.Game.Running) return new("preview", $"Should reach about {estimate.Expected:0} FPS", "The game is not running. This is an estimate based on your hardware and saved settings.");
        if (!frameTracking) return new("nofps", $"Should reach about {estimate.Expected:0} FPS", "Frames cannot be measured without administrator rights.");
        if (!c.Game.Foreground) return new("background", "The game is in the background", "Measuring only makes sense while the game window is active. Most games slow down in the background.");
        if (c.Frames is null || !IsMeasured(c)) return new("measuring", "Measuring performance", "This needs 10–20 seconds of gameplay.");
        var measured = c.Frames.AverageFps;
        if (measured < estimate.Low)
        {
            var missing = Math.Round((1 - measured / estimate.Expected) * 100);
            var cause = issues.FirstOrDefault(i => i.Cause);
            return new("below", $"{missing:0}% below expected", cause is null
                ? "There is no single clear cause. See the list below or ask the assistant to analyze it."
                : $"Most likely cause: {Lower(cause.Title)}.");
        }
        return measured > estimate.High
            ? new("above", "Better than estimated", "The game runs faster than the estimate for this hardware and these settings.")
            : new("ok", "Performance is as expected", $"The game runs as it should on this hardware. {LimiterText(estimate, c.Window)}");
    }

    public static List<Issue> Analyze(DiagnosticContext c)
    {
        var issues = new List<Issue>();
        var measured = IsMeasured(c);
        var limited = IsExternallyLimited(c);
        var below = IsBelow(c) && !limited;
        if (limited)
            issues.Add(new Issue
            {
                Id = "external_cap", Severity = Severity.Serious, Cause = true, Rank = 93, Title = $"Something is capping the game at {c.Frames!.AverageFps:0} FPS",
                Detail = "Frames arrive at an almost perfectly even pace and the graphics card has headroom. That points to an FPS cap, not weak hardware.",
                Evidence = $"average {c.Frames.AverageFps:0} FPS, 1% low {c.Frames.Low1Percent:0}, GPU {c.Window.GpuLoad:0}%", Gain = $"up to about {c.Estimate!.Uncapped:0} FPS",
                Steps = ["Check the FPS cap and VSync in the game settings.", "Check “Max Frame Rate” in the NVIDIA app or Control Panel, or Radeon Chill in AMD Software.", "Check RivaTuner, MSI Afterburner and programs such as Razer Cortex.", "Main menus and lobbies often have a separate cap. Measure again during gameplay."]
            });
        Thermals(c, issues, measured, below);
        Memory(c, issues, measured, below);
        Limits(c, issues, measured, below);
        Background(c, issues, below);
        WindowsSettings(c, issues, below);
        Platform(c, issues, measured, below);
        Bottleneck(c, issues, measured, below);
        return issues.OrderByDescending(i => i.Cause).ThenByDescending(i => i.Severity).ThenByDescending(i => i.Rank).ToList();
    }

    private static void Thermals(DiagnosticContext c, List<Issue> issues, bool measured, bool below)
    {
        var w = c.Window;
        if (w.ThermalThrottleShare > 0.2 || w.SlowdownShare > 0.2 || w.GpuTemp >= 87)
            issues.Add(new Issue
            {
                Id = "gpu_thermal", Severity = Severity.Critical, Cause = below, Rank = 95,
                Title = "The graphics card is overheating and slowing down",
                Detail = "The driver lowers clock speeds to protect the chip. FPS stays lower until the temperature returns to normal.",
                Evidence = $"{w.GpuTemp:0}°C, throttling {w.ThermalThrottleShare * 100:0}% of the time", Gain = "10–30% FPS",
                Steps = ["Clean dust from the card's fans and heatsink.", "Set a more aggressive fan curve in MSI Afterburner, e.g. 70% at 70°C.", "Check the case airflow: take the side panel off as a test and compare temperatures.", "If the card is older than 3–4 years, consider replacing the thermal paste and pads."]
            });
        else if (w.GpuTemp >= 80 || w.GpuHotspot >= 100)
            issues.Add(new Issue
            {
                Id = "gpu_warm", Severity = Severity.Warning, Rank = 40, Title = "The graphics card is close to its temperature limit",
                Detail = "It is not throttling yet, but its boost clock is already lower.", Evidence = $"{w.GpuTemp:0}°C, hotspot {w.GpuHotspot?.ToString("0") ?? "?"}°C", Gain = "2–5% FPS",
                Steps = ["Raise the fan curve.", "Clean the filters and heatsink."]
            });
        var limit = c.Specs.Cpu.Contains("X3D", StringComparison.OrdinalIgnoreCase) ? 88 : 95;
        if (w.CpuTemp is { } cpu && cpu >= limit)
            issues.Add(new Issue
            {
                Id = "cpu_thermal", Severity = Severity.Critical, Cause = below && w.GpuLoad < 92, Rank = 90, Title = "The CPU is reaching its temperature limit",
                Detail = "At this temperature the CPU lowers its own clock speed. It shows most in 1% low drops.",
                Evidence = $"average {cpu:0}°C, peak {w.CpuTempPeak:0}°C", Gain = "5–20% FPS",
                Steps = ["Check the cooler's mounting pressure and the thermal paste.", "Make sure the AIO pump or CPU fan is running.", "Set the PL1/PL2 power limits in the BIOS to the CPU maker's values."]
            });
        else if (w.CpuTemp is { } warm && warm >= limit - 10)
            issues.Add(new Issue
            {
                Id = "cpu_warm", Severity = Severity.Warning, Rank = 35, Title = "The CPU is running hot", Detail = "There is little margin left before throttling.",
                Evidence = $"average {warm:0}°C", Steps = ["Clean the cooler and check the CPU fan curve."]
            });
    }

    private static void Memory(DiagnosticContext c, List<Issue> issues, bool measured, bool below)
    {
        var w = c.Window;
        var texture = c.Config?.Items.FirstOrDefault(i => i.Kind == "texture" && i.LowerRaw is not null && i.Editable);
        if (measured && w.VramPercent >= 94)
            issues.Add(new Issue
            {
                Id = "vram", Severity = Severity.Serious, Cause = below, Rank = 85, Title = "Video memory is running out",
                Detail = "When VRAM fills up, data spills into slower system RAM. The symptoms are sudden drops and stutter.",
                Evidence = $"using {w.VramPercent:0}% of {c.Specs.VramGb:0} GB", Gain = "mainly stability and 1% low",
                Actions = texture is null ? [] : [Setting(texture)],
                Steps = ["Lower texture quality by one level.", "Close the browser and other programs that use the GPU."]
            });
        if (w.RamPercent >= 90)
            issues.Add(new Issue
            {
                Id = "ram_full", Severity = Severity.Serious, Cause = below, Rank = 80, Title = "RAM is almost full",
                Detail = "Windows starts using the page file on the drive, which causes stutter.", Evidence = $"using {w.RamPercent:0}% of {c.Specs.RamGb:0} GB", Gain = "less stutter",
                Actions = c.Processes.Where(p => p.CanClose && p.RamMb > 500).OrderByDescending(p => p.RamMb).Take(2).Select(p => Close(p.Name)).ToList(),
                Steps = ["Close the programs using the most memory.", c.Specs.RamGb < 16 ? "Upgrade to at least 16 GB of RAM." : "Check whether a program is leaking memory."]
            });
        var slow = c.Specs.RamModules.Where(m => m.RatedMts is { } rated && m.ConfiguredMts > 0 && m.ConfiguredMts < rated * 0.95).ToList();
        if (slow.Count > 0)
        {
            var configured = slow.Min(m => m.ConfiguredMts);
            var rated = slow.Max(m => m.RatedMts!.Value);
            var profile = c.Specs.Cpu.Contains("AMD", StringComparison.OrdinalIgnoreCase) && c.Specs.RamType == "DDR5" ? "EXPO" : "XMP";
            issues.Add(new Issue
            {
                Id = "xmp", Severity = Severity.Serious, Cause = SlowMemoryExplains(c, below), Rank = 75, Title = $"RAM runs at {configured} instead of {rated} MT/s",
                Detail = $"The {profile} profile is off in the BIOS. The memory runs at its default speed instead of its rated speed, so the CPU waits longer for data in games.",
                Evidence = $"{slow[0].PartNumber}: set to {configured}, rated {rated} MT/s", Gain = "about 5–15% FPS when CPU-limited",
                Steps = [$"Restart the PC and enter the BIOS ({BiosKey(c.Specs.Motherboard)}).", $"Find the {profile} option (A-XMP on MSI boards, Ai Overclock Tuner on ASUS) and choose profile 1.", "Press F10 to save, then boot into Windows.", $"Come back here and check that the memory runs at {rated} MT/s. If the PC is unstable, go back to the automatic settings."]
            });
        }
        if (c.Specs.RamModules.Count == 1 && !c.Specs.IsLaptop)
            issues.Add(new Issue
            {
                Id = "single_channel", Severity = Severity.Serious, Cause = SlowMemoryExplains(c, below), Rank = 72, Title = "Memory is running in single channel",
                Detail = "A single RAM stick means half the bandwidth.", Evidence = "1 module detected", Gain = "10–25% FPS when CPU-limited", Steps = ["Add a second, identical stick in the slot shown in the motherboard manual (usually A2 and B2)."]
            });
        if (c.Specs.RamGb is > 0 and < 16)
            issues.Add(new Issue
            {
                Id = "ram_small", Severity = Severity.Warning, Rank = 50, Title = "Not much RAM for new games", Detail = "New games usually require 16 GB.", Evidence = $"{c.Specs.RamGb:0} GB", Steps = ["Upgrade to 16 or 32 GB of RAM."]
            });
    }

    private static void Limits(DiagnosticContext c, List<Issue> issues, bool measured, bool below)
    {
        var refresh = c.Facts.RefreshRate;
        var fps = c.Frames?.AverageFps ?? 0;
        var vsync = c.Config?.Items.FirstOrDefault(i => i.Kind == "vsync" && i.LowerRaw is not null && i.Editable);
        var capItem = c.Config?.Items.FirstOrDefault(i => i.Kind == "cap" && i.LowerRaw is not null && i.Editable);
        var vsyncOn = c.Config?.VSync == true || (measured && c.Frames!.VSyncActive);
        if (vsyncOn && c.Estimate is { } estimate && refresh > 0 && estimate.Uncapped > refresh * 1.1)
            issues.Add(new Issue
            {
                Id = "vsync", Severity = Severity.Warning, Cause = below && Math.Abs(fps - refresh) < refresh * 0.05, Rank = 70, Title = $"VSync caps FPS at {refresh}",
                Detail = "The PC can render more frames, but the game waits for the monitor. Without VSync latency drops, but you may see screen tearing.",
                Evidence = c.Frames?.VSyncActive == true ? "measured in the frame stream" : "on in the game settings", Gain = $"up to about {estimate.Uncapped:0} FPS",
                Actions = vsync is null ? [] : [Setting(vsync)], Steps = ["Turn off VSync in the game. If the monitor has G-Sync or FreeSync, turn it on and cap FPS 3 below the refresh rate."]
            });
        if (c.Config?.FpsCap is { } cap && c.Estimate is { } e && e.Uncapped > cap * 1.1)
            issues.Add(new Issue
            {
                Id = "fps_cap", Severity = Severity.Warning, Rank = 68, Title = $"The game is capped at {cap:0} FPS", Detail = "This is a deliberate limit in the game settings. Keep it if you prefer less noise and lower temperatures.",
                Evidence = $"estimated performance without the cap: {e.Uncapped:0} FPS", Gain = $"up to about {e.Uncapped:0} FPS", Actions = capItem is null ? [] : [Setting(capItem)], Steps = ["Change the FPS cap in the game's graphics settings."]
            });
        if (c.Facts.MaxRefreshRate >= refresh + 10 && refresh > 0)
            issues.Add(new Issue
            {
                Id = "refresh", Severity = Severity.Warning, Rank = 60, Title = $"Monitor runs at {refresh} Hz but supports {c.Facts.MaxRefreshRate} Hz", Detail = "You will not see the extra frames while the refresh rate is too low.",
                Evidence = $"{c.Facts.DesktopWidth}×{c.Facts.DesktopHeight}", Gain = "smoother image", Actions = [new("max_refresh_rate")]
            });
    }

    private static void Background(DiagnosticContext c, List<Issue> issues, bool below)
    {
        var heavy = c.Processes.Where(p => p.CpuPercent >= 4 && !p.Name.Equals("FrameWise", StringComparison.OrdinalIgnoreCase)).OrderByDescending(p => p.CpuPercent).ToList();
        var total = heavy.Sum(p => p.CpuPercent);
        if (total >= 8)
        {
            var actions = heavy.Where(p => p.CanClose).Take(3).Select(p => Close(p.Name)).ToList();
            actions.AddRange(heavy.Where(p => !p.CanClose && !ProcessSampler.IsProtected(p.Name)).Take(2).Select(p => new ActionCall("lower_priority", new() { ["process"] = p.Name })));
            issues.Add(new Issue
            {
                Id = "background_cpu", Severity = total >= 20 ? Severity.Serious : Severity.Warning, Cause = below && total >= 15 && c.Window.GpuLoad < 92, Rank = 65 + Math.Min(20, total / 2),
                Title = "Background programs are using CPU power", Detail = "These processes compete with the game for cores, which lowers FPS and causes stutter.",
                Evidence = string.Join(", ", heavy.Take(3).Select(p => $"{p.Description} {p.CpuPercent:0}%")), Gain = "3–15% FPS", Actions = actions, Steps = ["Close programs you do not need before starting the game."]
            });
        }
        var gpu = c.Processes.Where(p => p.GpuPercent >= 6 && !p.Name.Equals("dwm", StringComparison.OrdinalIgnoreCase) && !p.Name.StartsWith("FrameWise", StringComparison.OrdinalIgnoreCase) && p.Name != "msedgewebview2").OrderByDescending(p => p.GpuPercent).ToList();
        if (c.Game?.Running == true && gpu.Count > 0)
            issues.Add(new Issue
            {
                Id = "background_gpu", Severity = Severity.Warning, Cause = below && gpu.Sum(p => p.GpuPercent) > 12, Rank = 66, Title = "Another program is using the graphics card",
                Detail = "Browser video, an animated wallpaper or recording takes some of the GPU's power.", Evidence = string.Join(", ", gpu.Take(3).Select(p => $"{p.Description} {p.GpuPercent:0}%")), Gain = "3–10% FPS",
                Actions = gpu.Where(p => p.CanClose).Take(2).Select(p => Close(p.Name)).ToList()
            });
    }

    private static void WindowsSettings(DiagnosticContext c, List<Issue> issues, bool below)
    {
        var f = c.Facts;
        if (f.BackgroundRecording)
            issues.Add(new Issue
            {
                Id = "background_recording", Severity = Severity.Warning, Rank = 58, Title = "Windows is constantly recording gameplay in the background", Detail = "The “Record what happened” feature encodes video all the time.",
                Evidence = "background recording: on", Gain = "2–8% FPS", Actions = [new("disable_background_recording")]
            });
        if (f.PowerPlan == Saver)
            issues.Add(new Issue
            {
                Id = "power_saver", Severity = Severity.Critical, Cause = below, Rank = 88, Title = "Power saver plan is on", Detail = "The CPU does not reach its full clock speed.", Evidence = f.PowerPlanName, Gain = "10–40% FPS", Actions = [new("high_performance_plan")]
            });
        else if (f.PowerPlan == Balanced)
            issues.Add(new Issue
            {
                Id = "power_balanced", Severity = Severity.Info, Rank = 30, Title = "Power plan: Balanced", Detail = "Switching to High performance usually gains little, but it can reduce brief drops when the load spikes. It uses more electricity.",
                Evidence = f.PowerPlanName, Gain = "0–3% FPS", Actions = [new("high_performance_plan")]
            });
        if (f.OnBattery)
            issues.Add(new Issue { Id = "battery", Severity = Severity.Critical, Cause = below, Rank = 92, Title = "Laptop is running on battery", Detail = "On battery, the graphics card and CPU run with a much lower power limit.", Evidence = "charger disconnected", Gain = "30–60% FPS", Steps = ["Plug in the original charger."] });
        if (!f.GameMode)
            issues.Add(new Issue { Id = "game_mode", Severity = Severity.Warning, Rank = 45, Title = "Game Mode is off", Detail = "Game Mode pauses updates and limits background tasks.", Evidence = "Windows settings", Gain = "steadier frames", Actions = [new("enable_game_mode")] });
        if (f.HagsDisabled)
            issues.Add(new Issue { Id = "hags", Severity = Severity.Info, Rank = 28, Title = "Hardware-accelerated GPU scheduling is off", Detail = "DLSS Frame Generation does not work without it. The change requires a restart.", Evidence = "HAGS: off", Gain = "0–3% FPS", Actions = [new("enable_hags")] });
        if (f.MemoryIntegrity)
            issues.Add(new Issue { Id = "vbs", Severity = Severity.Info, Rank = 10, Title = "Memory integrity is on", Detail = "This is an important security feature that costs a few percent of FPS. Keep it on. Some anti-cheat systems require it.", Evidence = "core isolation: on", Gain = "change not recommended" });
    }

    private static void Platform(DiagnosticContext c, List<Issue> issues, bool measured, bool below)
    {
        if (c.Facts.SystemDriveFreeGb < Math.Max(15, c.Facts.SystemDriveTotalGb * 0.03))
            issues.Add(new Issue
            {
                Id = "disk_space", Severity = c.Facts.SystemDriveFreeGb < 10 ? Severity.Serious : Severity.Warning, Rank = 55, Title = $"Only {c.Facts.SystemDriveFreeGb:0.#} GB left on the system drive",
                Detail = "A full SSD slows down, and games run out of room for shader caches and updates.", Evidence = $"{c.Facts.SystemDriveFreeGb:0.#} of {c.Facts.SystemDriveTotalGb:0} GB free", Gain = "less stutter while loading data",
                Actions = [new("open_storage_settings")], Steps = ["Uninstall games you do not play.", "Keep at least 10% of the space free."]
            });
        if (c.Game is { } game)
        {
            var letter = game.Directory.Length > 1 ? game.Directory[..1] : "";
            var disk = c.Specs.Disks.FirstOrDefault(d => d.Letters.Contains(letter, StringComparer.OrdinalIgnoreCase));
            if (disk?.Media == "HDD")
                issues.Add(new Issue { Id = "hdd", Severity = Severity.Warning, Rank = 52, Title = "The game is on a hard disk", Detail = "An HDD cannot stream the game world fast enough, which causes stutter and long loading times.", Evidence = $"{disk.Name} ({letter}:)", Gain = "less stutter", Steps = ["Move the game to an SSD in the launcher's settings."] });
            if (game.Running && c.Specs.IsLaptop && game.ExePath is not null)
                issues.Add(new Issue { Id = "gpu_choice", Severity = Severity.Info, Rank = 32, Title = "Make sure the game uses the fast graphics card", Detail = "On laptops a game may end up on the integrated graphics.", Evidence = c.Specs.Gpu, Actions = [new("prefer_discrete_gpu")] });
        }
        if (measured && c.Window.GpuLoad > 60 && c.Latest is { PcieWidth: { } width, PcieMaxWidth: { } max } && width <= max / 2)
            issues.Add(new Issue
            {
                Id = "pcie", Severity = width <= 4 ? Severity.Serious : Severity.Info, Cause = below && width <= 4, Rank = 48, Title = $"Graphics card runs at PCIe x{width} instead of x{max}", Detail = "Common causes are the wrong slot, a card that is not fully seated or an M.2 drive sharing its lanes.",
                Evidence = $"PCIe {c.Latest.PcieGen}.0 x{width}", Gain = width <= 4 ? "5–20% FPS" : "0–3% FPS", Steps = ["Turn the PC off and check that the card is fully seated in the top slot.", "Check the motherboard manual for M.2 slots that take lanes from the card."]
            });
        if (c.Specs.GpuDriverDate is { } date && DateTime.Now - date > TimeSpan.FromDays(120))
        {
            var months = (int)((DateTime.Now - date).TotalDays / 30);
            var vendor = c.Specs.Gpu.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) ? "from the NVIDIA app or nvidia.com" : c.Specs.Gpu.Contains("Radeon", StringComparison.OrdinalIgnoreCase) ? "from AMD Software or amd.com" : "from intel.com";
            issues.Add(new Issue { Id = "driver", Severity = months >= 10 ? Severity.Warning : Severity.Info, Rank = 38, Title = $"The graphics driver is {months} months old", Detail = "New drivers include performance fixes for new games.", Evidence = $"version {c.Specs.GpuDriver} from {date:d MMM yyyy}", Gain = "0–10% in new games", Steps = [$"Download the current driver {vendor}."] });
        }
    }

    private static void Bottleneck(DiagnosticContext c, List<Issue> issues, bool measured, bool below)
    {
        if (!measured) return;
        var w = c.Window;
        var stutter = c.Frames!.StutterCount / Math.Max(1, c.Frames.WindowSeconds) * 60;
        if (stutter > 12 || c.Frames.Low1Percent < c.Frames.AverageFps * 0.4)
            issues.Add(new Issue
            {
                Id = "stutter", Severity = Severity.Warning, Rank = 57, Title = "Uneven frame pacing", Detail = "Average FPS looks fine, but some frames take much longer. The usual causes are shader compilation, low memory or background programs.",
                Evidence = $"1% low {c.Frames.Low1Percent:0} FPS with an average of {c.Frames.AverageFps:0}", Steps = ["After a game or driver update, play for a few minutes until the shaders finish compiling.", "Close overlays you do not use."]
            });
        if (!below) return;
        var hasCause = issues.Any(i => i.Cause);
        if (w.GpuLoad >= 93)
        {
            var heavy = c.Config?.Items.Where(i => i is { Editable: true, LowerRaw: not null, Kind: "quality" or "raytracing" }).OrderByDescending(i => i.Kind == "raytracing" ? 9 : i.Weight).Take(3).ToList() ?? [];
            issues.Add(new Issue
            {
                Id = "gpu_bound", Severity = Severity.Serious, Cause = !hasCause, Rank = 62, Title = "The settings are too heavy for the graphics card", Detail = "The GPU is maxed out. To gain FPS, lower the most demanding options or turn on DLSS, FSR or XeSS.",
                Evidence = $"GPU {w.GpuLoad:0}%, CPU {w.CpuLoad:0}%", Gain = "15–40% FPS", Actions = heavy.Select(Setting).ToList(), Steps = heavy.Count > 0 ? [] : ["Lower shadows, global illumination and reflections.", "Turn on DLSS or FSR in Quality mode."]
            });
        }
        else if (w.CpuMaxThread >= 88)
            issues.Add(new Issue
            {
                Id = "cpu_bound", Severity = Severity.Serious, Cause = !hasCause, Rank = 61, Title = "The CPU cannot keep up with the graphics card", Detail = "The busiest thread is maxed out while the GPU waits. Lowering the resolution will not help.",
                Evidence = $"busiest thread {w.CpuMaxThread:0}%, GPU {w.GpuLoad:0}%", Gain = "5–20% FPS", Actions = [new("raise_game_priority")], Steps = ["Lower view distance, physics and crowd density.", "Raise image quality: the GPU has headroom, so FPS will barely drop."]
            });
        else if (!hasCause)
            issues.Add(new Issue
            {
                Id = "waiting", Severity = Severity.Warning, Cause = true, Rank = 60, Title = "The game is waiting on something", Detail = "Neither the CPU nor the graphics card is fully loaded. The usual reasons are an external FPS cap, a game menu or server lag.",
                Evidence = $"GPU {w.GpuLoad:0}%, busiest CPU thread {w.CpuMaxThread:0}%", Steps = ["Check the FPS cap in the NVIDIA app, AMD Software and RivaTuner.", "Make sure you measure during gameplay, not in a menu."]
            });
    }

    private static string LimiterText(FpsEstimate estimate, HardwareWindow window) =>
        estimate.CapReason is not null ? $"FPS is limited by {estimate.CapReason}." : window.GpuLoad >= 90 ? "The graphics card is the limit, which is how it should be." : window.CpuMaxThread >= 85 ? "The CPU is the limit." : "There is performance headroom left.";

    private static ActionCall Setting(SettingItem item) => new("change_game_setting", new() { ["setting"] = item.Id, ["value"] = item.LowerRaw! });
    private static ActionCall Close(string name) => new("close_program", new() { ["process"] = name });
    private static string Lower(string text) => text.Length > 1 && char.IsLower(text[1]) ? char.ToLower(text[0]) + text[1..] : text;
    private static string BiosKey(string board) => board.Contains("ASUS", StringComparison.OrdinalIgnoreCase) || board.Contains("Micro-Star", StringComparison.OrdinalIgnoreCase) || board.Contains("Gigabyte", StringComparison.OrdinalIgnoreCase) ? "press Delete during startup" : "usually Delete or F2 during startup";
}
