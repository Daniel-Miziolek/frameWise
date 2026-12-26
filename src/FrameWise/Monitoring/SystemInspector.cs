using System.Management;
using System.Security.Principal;
using System.Text.RegularExpressions;
using FrameWise.Analysis;
using FrameWise.Core;
using Microsoft.Win32;

namespace FrameWise.Monitoring;

public static partial class SystemInspector
{
    public static SystemSpecs ReadSpecs()
    {
        var cpu = Query("root\\cimv2", "SELECT Name, NumberOfCores, NumberOfLogicalProcessors, MaxClockSpeed FROM Win32_Processor").FirstOrDefault();
        var cpuName = Clean(Text(cpu, "Name"));
        var (gpuName, vram, driver, driverDate) = ReadGpu();
        var modules = Query("root\\cimv2", "SELECT Capacity, ConfiguredClockSpeed, Speed, PartNumber, DeviceLocator, SMBIOSMemoryType FROM Win32_PhysicalMemory");
        var memoryType = modules.Select(m => (int)Number(m, "SMBIOSMemoryType")).FirstOrDefault();
        var board = Query("root\\cimv2", "SELECT Manufacturer, Product FROM Win32_BaseBoard").FirstOrDefault();
        var bios = Query("root\\cimv2", "SELECT SMBIOSBIOSVersion FROM Win32_BIOS").FirstOrDefault();
        var os = Query("root\\cimv2", "SELECT Caption, BuildNumber FROM Win32_OperatingSystem").FirstOrDefault();
        var enclosure = Query("root\\cimv2", "SELECT ChassisTypes FROM Win32_SystemEnclosure").FirstOrDefault();
        var chassis = enclosure?["ChassisTypes"] as ushort[] ?? [];
        var cores = (int)Number(cpu, "NumberOfCores");
        var threads = (int)Number(cpu, "NumberOfLogicalProcessors");
        var cpuScore = HardwareScores.Cpu(cpuName, cores);
        var gpuScore = HardwareScores.Gpu(gpuName);
        return new SystemSpecs
        {
            Cpu = cpuName,
            Cores = cores,
            Threads = threads,
            CpuBaseMhz = Number(cpu, "MaxClockSpeed"),
            CpuScore = cpuScore.Score,
            CpuScoreKnown = cpuScore.Known,
            Gpu = gpuName,
            GpuScore = gpuScore.Score,
            GpuScoreKnown = gpuScore.Known,
            GpuDriver = driver,
            GpuDriverDate = driverDate,
            VramGb = vram,
            Motherboard = $"{Text(board, "Manufacturer")} {Text(board, "Product")}".Trim(),
            Bios = Text(bios, "SMBIOSBIOSVersion"),
            RamGb = Math.Round(modules.Sum(m => Number(m, "Capacity")) / 1073741824d),
            RamType = memoryType switch { 20 => "DDR", 21 => "DDR2", 24 => "DDR3", 26 => "DDR4", 34 => "DDR5", 35 => "LPDDR5", 30 => "LPDDR4", _ => "" },
            RamModules = modules.Select(m =>
            {
                var part = Text(m, "PartNumber");
                var configured = (int)Number(m, "ConfiguredClockSpeed");
                return new RamModule(Math.Round(Number(m, "Capacity") / 1073741824d), configured, RatedSpeed(part), part, Text(m, "DeviceLocator"));
            }).ToList(),
            Os = $"{Text(os, "Caption").Replace("Microsoft ", "")} ({Text(os, "BuildNumber")})",
            IsLaptop = chassis.Any(c => c is 8 or 9 or 10 or 14 or 30 or 31 or 32),
            Disks = ReadDisks()
        };
    }

    public static int? RatedSpeed(string partNumber)
    {
        var part = partNumber.Trim().ToUpperInvariant();
        foreach (var regex in new[] { SpeedBeforeCas(), SpeedGSkill(), SpeedHyperX() })
        {
            var match = regex.Match(part);
            if (match.Success && int.TryParse(match.Groups[1].Value, out var speed) && speed is >= 2133 and <= 10000) return speed;
        }
        foreach (var regex in new[] { SpeedKingstonShort(), SpeedCrucialShort() })
        {
            var shortForm = regex.Match(part);
            if (shortForm.Success && int.TryParse(shortForm.Groups[1].Value, out var hundreds) && hundreds is >= 24 and <= 99)
                return hundreds switch { 26 => 2666, 29 => 2933, 37 => 3733, _ => hundreds * 100 };
        }
        return null;
    }

    private static string PlanName(Guid plan) => plan.ToString() switch
    {
        "381b4222-f694-41f0-9685-ff5bb260df2e" => "Balanced",
        "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c" => "High performance",
        "a1841308-3541-4fab-bc81-f71556f20b4a" => "Power saver",
        _ => Native.PowerSchemeName(plan) ?? "Unknown"
    };

    public static SystemFacts ReadFacts(IntPtr gameWindow)
    {
        var plan = Native.ActivePowerScheme();
        Native.GetSystemPowerStatus(out var power);
        var (device, current, max) = ReadDisplay(gameWindow);
        var system = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)!);
        return new SystemFacts
        {
            PowerPlan = plan,
            PowerPlanName = PlanName(plan),
            OnBattery = power.ACLine == 0,
            GameMode = Dword(Registry.CurrentUser, @"Software\Microsoft\GameBar", "AutoGameModeEnabled") != 0,
            BackgroundRecording = Dword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "HistoricalCaptureEnabled") == 1,
            GameBarCapture = Dword(Registry.CurrentUser, @"System\GameConfigStore", "GameDVR_Enabled") != 0
                && Dword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled") != 0,
            HagsDisabled = Dword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode") == 1,
            MemoryIntegrity = Dword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity", "Enabled") == 1,
            RefreshRate = (int)current.DisplayFrequency,
            MaxRefreshRate = max,
            DesktopWidth = (int)current.PelsWidth,
            DesktopHeight = (int)current.PelsHeight,
            DisplayDevice = device,
            SystemDriveFreeGb = Math.Round(system.AvailableFreeSpace / 1073741824d, 1),
            SystemDriveTotalGb = Math.Round(system.TotalSize / 1073741824d),
            Elevated = IsElevated(),
            CpuSensorDriver = HasSensorDriver()
        };
    }

    public static bool IsElevated()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    public static bool HasSensorDriver()
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO");
        return key is not null;
    }

    internal static (string Device, Native.DevMode Current, int MaxRefresh) ReadDisplay(IntPtr window)
    {
        var monitor = Native.MonitorFromWindow(window, 1);
        var info = new Native.MonitorInfoEx { Size = System.Runtime.InteropServices.Marshal.SizeOf<Native.MonitorInfoEx>() };
        var device = Native.GetMonitorInfo(monitor, ref info) ? info.Device : null;
        var current = Native.NewDevMode();
        Native.EnumDisplaySettings(device, -1, ref current);
        var max = (int)current.DisplayFrequency;
        var mode = Native.NewDevMode();
        for (var i = 0; Native.EnumDisplaySettings(device, i, ref mode); i++)
            if (mode.PelsWidth == current.PelsWidth && mode.PelsHeight == current.PelsHeight) max = Math.Max(max, (int)mode.DisplayFrequency);
        return (device ?? "", current, max);
    }

    public static int? Dword(RegistryKey root, string path, string name)
    {
        using var key = root.OpenSubKey(path);
        return key?.GetValue(name) as int?;
    }

    private static (string Name, double Vram, string Driver, DateTime? Date) ReadGpu()
    {
        var adapters = new List<(string Name, double Vram, string Driver, DateTime? Date, double Score)>();
        using var root = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
        foreach (var name in root?.GetSubKeyNames().Where(n => n.Length == 4 && n.All(char.IsDigit)) ?? [])
        {
            try
            {
                using var key = root!.OpenSubKey(name);
                if (key?.GetValue("DriverDesc") is not string description) continue;
                if (key.GetValue("MatchingDeviceId") is not string id || !id.StartsWith("pci", StringComparison.OrdinalIgnoreCase)) continue;
                var memory = key.GetValue("HardwareInformation.qwMemorySize") is long bytes ? bytes / 1073741824d : 0;
                DateTime? date = DateTime.TryParse(key.GetValue("DriverDate") as string, System.Globalization.CultureInfo.InvariantCulture, out var parsed) ? parsed : null;
                adapters.Add((Clean(description), Math.Round(memory, 1), key.GetValue("DriverVersion") as string ?? "", date, HardwareScores.Gpu(description).Score));
            }
            catch (System.Security.SecurityException) { }
        }
        if (adapters.Count == 0) return ("Unknown graphics card", 0, "", null);
        var active = Query("root\\cimv2", "SELECT Name FROM Win32_VideoController").Select(v => Clean(Text(v, "Name"))).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var best = adapters.Where(a => active.Count == 0 || active.Contains(a.Name)).DefaultIfEmpty(adapters[0])
            .OrderByDescending(a => a.Score).ThenByDescending(a => a.Date).First();
        return (best.Name, best.Vram, FormatDriver(best.Name, best.Driver), best.Date);
    }

    private static string FormatDriver(string gpu, string version)
    {
        var digits = version.Replace(".", "");
        return gpu.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) && digits.Length >= 5 ? $"{digits[^5..^2]}.{digits[^2..]}" : version;
    }

    private static List<DiskInfo> ReadDisks()
    {
        const string scope = @"root\Microsoft\Windows\Storage";
        var letters = Query(scope, "SELECT DiskNumber, DriveLetter FROM MSFT_Partition")
            .Select(p => (Disk: Text(p, "DiskNumber"), Letter: p["DriveLetter"] is char c && char.IsLetter(c) ? c.ToString() : ""))
            .Where(p => p.Letter.Length > 0).ToLookup(p => p.Disk, p => p.Letter);
        return Query(scope, "SELECT DeviceId, FriendlyName, MediaType, BusType, Size FROM MSFT_PhysicalDisk").Select(d => new DiskInfo(
            Text(d, "FriendlyName"),
            (int)Number(d, "MediaType") switch { 3 => "HDD", 4 => "SSD", _ => "Dysk" },
            (int)Number(d, "BusType") switch { 17 => "NVMe", 11 => "SATA", 7 => "USB", _ => "" },
            Math.Round(Number(d, "Size") / 1_000_000_000d),
            letters[Text(d, "DeviceId")].ToArray())).ToList();
    }

    private static List<ManagementBaseObject> Query(string scope, string query)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(scope, query);
            return searcher.Get().Cast<ManagementBaseObject>().ToList();
        }
        catch (Exception ex) when (ex is ManagementException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
        {
            Log.Error($"WMI {query}", ex);
            return [];
        }
    }

    private static string Text(ManagementBaseObject? item, string name) => item?[name]?.ToString()?.Trim() ?? "";
    private static double Number(ManagementBaseObject? item, string name) => item?[name] is { } value ? Convert.ToDouble(value) : 0;
    private static string Clean(string name) => Whitespace().Replace(name.Replace("(R)", "").Replace("(TM)", "").Replace("CPU ", ""), " ").Trim();

    [GeneratedRegex(@"\s+")] private static partial Regex Whitespace();
    [GeneratedRegex(@"(\d{4,5})(?=C\d{2})")] private static partial Regex SpeedBeforeCas();
    [GeneratedRegex(@"^F[45]-(\d{4,5})")] private static partial Regex SpeedGSkill();
    [GeneratedRegex(@"KHX(\d{4})")] private static partial Regex SpeedHyperX();
    [GeneratedRegex(@"^KF[45](\d{2})C")] private static partial Regex SpeedKingstonShort();
    [GeneratedRegex(@"G(\d{2})C\d{2}")] private static partial Regex SpeedCrucialShort();
}
