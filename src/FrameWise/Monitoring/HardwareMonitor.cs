using FrameWise.Core;
using LibreHardwareMonitor.Hardware;

namespace FrameWise.Monitoring;

public sealed class HardwareMonitor : IDisposable
{
    private readonly Computer _computer;
    private readonly Nvml? _nvml;
    private readonly Pdh _pdh = new();
    private readonly IntPtr _performance;
    private readonly IntPtr _gpuEngine;
    private readonly double _baseMhz;
    private Dictionary<int, double> _gpuByProcess = [];
    private int _tick;

    public HardwareMonitor(double baseMhz)
    {
        _baseMhz = baseMhz;
        _computer = new Computer { IsCpuEnabled = true, IsGpuEnabled = true, IsMemoryEnabled = true, IsStorageEnabled = true };
        try { _computer.Open(); }
        catch (Exception ex) { Log.Error("LibreHardwareMonitor", ex); }
        _nvml = Nvml.TryCreate();
        _performance = _pdh.Add(@"\Processor Information(_Total)\% Processor Performance");
        _gpuEngine = _pdh.Add(@"\GPU Engine(*)\Utilization Percentage");
        _pdh.Collect();
    }

    public IReadOnlyDictionary<int, double> GpuByProcess => _gpuByProcess;

    public HardwareSample Sample()
    {
        _tick++;
        _pdh.Collect();
        _gpuByProcess = ReadGpuByProcess();
        IHardware? gpu = null;
        IHardware? cpu = null;
        IHardware? memory = null;
        double? diskTemp = null;
        foreach (var hardware in _computer.Hardware)
        {
            if (hardware.HardwareType == HardwareType.Storage)
            {
                if (_tick % 15 == 1) TryUpdate(hardware);
                diskTemp = Max(diskTemp, Value(hardware, SensorType.Temperature));
                continue;
            }
            TryUpdate(hardware);
            switch (hardware.HardwareType)
            {
                case HardwareType.Cpu: cpu ??= hardware; break;
                case HardwareType.Memory when !hardware.Name.Contains("Virtual", StringComparison.OrdinalIgnoreCase) && memory is null: memory = hardware; break;
                case HardwareType.GpuNvidia: gpu = hardware; break;
                case HardwareType.GpuAmd: if (gpu?.HardwareType != HardwareType.GpuNvidia) gpu = hardware; break;
                case HardwareType.GpuIntel: gpu ??= hardware; break;
            }
        }

        var threads = cpu?.Sensors
            .Where(s => s.SensorType == SensorType.Load && s.Name.StartsWith("CPU Core #", StringComparison.Ordinal) && s.Value.HasValue)
            .Select(s => Math.Round((double)s.Value!.Value, 1)).ToArray() ?? [];
        var performance = _pdh.Read(_performance);
        var nv = gpu?.HardwareType == HardwareType.GpuNvidia || gpu is null ? _nvml?.Read() : null;
        var ramUsed = memory is null ? 0 : Value(memory, SensorType.Data, "Memory Used") ?? 0;
        var ramFree = memory is null ? 0 : Value(memory, SensorType.Data, "Memory Available") ?? 0;

        return new HardwareSample
        {
            CpuLoad = cpu is null ? 0 : Value(cpu, SensorType.Load, "CPU Total") ?? 0,
            CpuMaxThread = threads.Length > 0 ? threads.Max() : 0,
            CpuThreads = threads,
            CpuTemp = cpu is null ? null : Positive(Value(cpu, SensorType.Temperature, "CPU Package", "Core (Tctl/Tdie)", "Core (Tdie)", "Core Max", "Core Average")),
            CpuPowerW = cpu is null ? null : Positive(Value(cpu, SensorType.Power, "CPU Package", "Package")),
            CpuClockMhz = performance is { } factor && _baseMhz > 0 ? Math.Round(_baseMhz * factor / 100) : null,
            GpuLoad = nv?.Load ?? (gpu is null ? null : Value(gpu, SensorType.Load, "GPU Core", "D3D 3D")),
            GpuTemp = nv?.Temp ?? (gpu is null ? null : Positive(Value(gpu, SensorType.Temperature, "GPU Core"))),
            GpuHotspot = gpu is null ? null : Positive(Value(gpu, SensorType.Temperature, "GPU Hot Spot")),
            GpuClockMhz = nv?.ClockMhz ?? (gpu is null ? null : Value(gpu, SensorType.Clock, "GPU Core")),
            GpuPowerW = nv?.PowerW ?? (gpu is null ? null : Positive(Value(gpu, SensorType.Power, "GPU Package", "GPU Core"))),
            GpuPowerLimitW = nv?.LimitW,
            GpuFanPercent = nv?.Fan ?? (gpu is null ? null : Value(gpu, SensorType.Control)),
            VramUsedMb = nv?.UsedMb ?? (gpu is null ? null : Value(gpu, SensorType.SmallData, "GPU Memory Used", "D3D Dedicated Memory Used")),
            VramTotalMb = nv?.TotalMb ?? (gpu is null ? null : Value(gpu, SensorType.SmallData, "GPU Memory Total")),
            GpuThermalThrottle = nv?.Thermal ?? false,
            GpuPowerThrottle = nv?.Power ?? false,
            GpuHardwareSlowdown = nv?.Slowdown ?? false,
            PcieWidth = nv?.Width,
            PcieMaxWidth = nv?.MaxWidth,
            PcieGen = nv?.Gen,
            RamUsedGb = Math.Round(ramUsed, 1),
            RamTotalGb = Math.Round(ramUsed + ramFree, 1),
            DiskTemp = Positive(diskTemp)
        };
    }

    private Dictionary<int, double> ReadGpuByProcess()
    {
        var result = new Dictionary<int, double>();
        foreach (var (name, value) in _pdh.ReadAll(_gpuEngine))
        {
            if (value <= 0 || !name.StartsWith("pid_", StringComparison.Ordinal)) continue;
            if (!name.EndsWith("engtype_3D", StringComparison.Ordinal) && !name.Contains("engtype_Graphics", StringComparison.Ordinal)) continue;
            var end = name.IndexOf('_', 4);
            if (end > 4 && int.TryParse(name.AsSpan(4, end - 4), out var pid))
                result[pid] = result.GetValueOrDefault(pid) + value;
        }
        return result;
    }

    private static void TryUpdate(IHardware hardware)
    {
        try
        {
            hardware.Update();
            foreach (var sub in hardware.SubHardware) sub.Update();
        }
        catch (Exception ex) { Log.Error($"Sensor {hardware.Name}", ex); }
    }

    private static double? Value(IHardware hardware, SensorType type, params string[] names)
    {
        if (names.Length == 0) return hardware.Sensors.FirstOrDefault(s => s.SensorType == type && s.Value.HasValue)?.Value;
        foreach (var name in names)
        {
            var sensor = hardware.Sensors.FirstOrDefault(s => s.SensorType == type && s.Value.HasValue && s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (sensor is not null) return sensor.Value;
        }
        return null;
    }

    private static double? Positive(double? value) => value is > 0 ? Math.Round(value.Value, 1) : null;
    private static double? Max(double? a, double? b) => a is null ? b : b is null ? a : Math.Max(a.Value, b.Value);

    public void Dispose()
    {
        _nvml?.Dispose();
        _pdh.Dispose();
        try { _computer.Close(); }
        catch (Exception ex) { Log.Error("Closing sensors", ex); }
    }
}
