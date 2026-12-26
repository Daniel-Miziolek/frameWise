namespace FrameWise.Core;

public sealed record HardwareSample
{
    public DateTime Time { get; init; } = DateTime.UtcNow;
    public double CpuLoad { get; init; }
    public double CpuMaxThread { get; init; }
    public double[] CpuThreads { get; init; } = [];
    public double? CpuTemp { get; init; }
    public double? CpuClockMhz { get; init; }
    public double? CpuPowerW { get; init; }
    public double? GpuLoad { get; init; }
    public double? GpuTemp { get; init; }
    public double? GpuHotspot { get; init; }
    public double? GpuClockMhz { get; init; }
    public double? GpuPowerW { get; init; }
    public double? GpuPowerLimitW { get; init; }
    public double? GpuFanPercent { get; init; }
    public double? VramUsedMb { get; init; }
    public double? VramTotalMb { get; init; }
    public double RamUsedGb { get; init; }
    public double RamTotalGb { get; init; }
    public bool GpuThermalThrottle { get; init; }
    public bool GpuPowerThrottle { get; init; }
    public bool GpuHardwareSlowdown { get; init; }
    public int? PcieWidth { get; init; }
    public int? PcieMaxWidth { get; init; }
    public int? PcieGen { get; init; }
    public double? DiskTemp { get; init; }
}

public sealed record FrameStats
{
    public double Fps { get; init; }
    public double AverageFps { get; init; }
    public double Low1Percent { get; init; }
    public double FrameTimeMs { get; init; }
    public int StutterCount { get; init; }
    public double WindowSeconds { get; init; }
    public bool VSyncActive { get; init; }
    public string Api { get; init; } = "";
}

public sealed record RamModule(double SizeGb, int ConfiguredMts, int? RatedMts, string PartNumber, string Slot);

public sealed record SystemSpecs
{
    public string Cpu { get; init; } = "";
    public int Cores { get; init; }
    public int Threads { get; init; }
    public double CpuBaseMhz { get; init; }
    public double CpuScore { get; init; }
    public bool CpuScoreKnown { get; init; }
    public string Gpu { get; init; } = "";
    public double GpuScore { get; init; }
    public bool GpuScoreKnown { get; init; }
    public string GpuDriver { get; init; } = "";
    public DateTime? GpuDriverDate { get; init; }
    public double VramGb { get; init; }
    public string Motherboard { get; init; } = "";
    public string Bios { get; init; } = "";
    public double RamGb { get; init; }
    public string RamType { get; init; } = "";
    public List<RamModule> RamModules { get; init; } = [];
    public string Os { get; init; } = "";
    public bool IsLaptop { get; init; }
    public List<DiskInfo> Disks { get; init; } = [];
}

public sealed record DiskInfo(string Name, string Media, string Bus, double SizeGb, string[] Letters);

public sealed record SystemFacts
{
    public Guid PowerPlan { get; init; }
    public string PowerPlanName { get; init; } = "";
    public bool OnBattery { get; init; }
    public bool GameMode { get; init; } = true;
    public bool BackgroundRecording { get; init; }
    public bool GameBarCapture { get; init; }
    public bool HagsDisabled { get; init; }
    public bool MemoryIntegrity { get; init; }
    public int RefreshRate { get; init; }
    public int MaxRefreshRate { get; init; }
    public int DesktopWidth { get; init; }
    public int DesktopHeight { get; init; }
    public string DisplayDevice { get; init; } = "";
    public double SystemDriveFreeGb { get; init; }
    public double SystemDriveTotalGb { get; init; }
    public bool Elevated { get; init; }
    public bool CpuSensorDriver { get; init; }
}

public sealed record ProcessUsage(string Name, string Description, double CpuPercent, double RamMb, double GpuPercent, int Count, bool HasWindow, bool CanClose);

public sealed record InstalledGame
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Directory { get; init; } = "";
    public string Platform { get; init; } = "";
    public bool Known { get; init; }
}

public sealed record GameProfile
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string[] Match { get; init; } = [];
    public bool Exact { get; init; }
    public string[] Exes { get; init; } = [];
    public double Gpu { get; init; } = 95;
    public double Cpu { get; init; } = 180;
    public double Low { get; init; } = 1.9;
    public double Rt { get; init; } = 0.6;
    public double Res { get; init; } = 0.72;
    public double? Cap { get; init; }
    public string? Config { get; init; }
    public string? Project { get; init; }
}

public sealed record GameRef
{
    public string Name { get; init; } = "";
    public string Directory { get; init; } = "";
    public string? ExePath { get; init; }
    public string Platform { get; init; } = "";
    public int ProcessId { get; init; }
    public bool Running { get; init; }
    public bool Foreground { get; init; }
    public string Engine { get; init; } = "";
    public string? WindowTitle { get; init; }
    public GameProfile? Profile { get; init; }
}

public sealed record SettingItem
{
    public string Id { get; init; } = "";
    public string Label { get; init; } = "";
    public string Raw { get; init; } = "";
    public string Display { get; init; } = "";
    public string Kind { get; init; } = "quality";
    public double? Level { get; init; }
    public double Weight { get; init; }
    public string Impact { get; init; } = "";
    public bool Editable { get; init; }
    public List<SettingOption> Options { get; init; } = [];
    public string? LowerRaw { get; init; }
    public string? LowerDisplay { get; init; }
}

public sealed record SettingOption(string Raw, string Label);

public sealed record GraphicsConfig
{
    public string? File { get; init; }
    public string Source { get; init; } = "";
    public int Width { get; init; }
    public int Height { get; init; }
    public bool ResolutionFromDesktop { get; init; }
    public string DisplayMode { get; init; } = "";
    public bool? VSync { get; init; }
    public double? FpsCap { get; init; }
    public double Quality { get; init; } = 0.85;
    public bool QualityKnown { get; init; }
    public bool RayTracing { get; init; }
    public string? Upscaler { get; init; }
    public double RenderScale { get; init; } = 1;
    public bool FrameGeneration { get; init; }
    public List<SettingItem> Items { get; init; } = [];
}

public sealed record FpsEstimate
{
    public double Expected { get; init; }
    public double Low { get; init; }
    public double High { get; init; }
    public double Uncapped { get; init; }
    public double GpuLimit { get; init; }
    public double CpuLimit { get; init; }
    public string Limiter { get; init; } = "";
    public double? Cap { get; init; }
    public string? CapReason { get; init; }
    public string Confidence { get; init; } = "";
    public string ConfidenceReason { get; init; } = "";
}

public enum Severity { Info, Warning, Serious, Critical }

public sealed record ActionCall(string Id, Dictionary<string, string>? Args = null);

public sealed record Issue
{
    public string Id { get; init; } = "";
    public Severity Severity { get; init; }
    public string Title { get; init; } = "";
    public string Detail { get; init; } = "";
    public string Evidence { get; init; } = "";
    public string? Gain { get; init; }
    public bool Cause { get; init; }
    public double Rank { get; init; }
    public List<ActionCall> Actions { get; init; } = [];
    public List<string> Steps { get; init; } = [];
}

public sealed record Verdict(string State, string Headline, string Explanation);
