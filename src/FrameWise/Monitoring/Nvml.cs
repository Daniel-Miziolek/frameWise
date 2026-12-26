using System.Runtime.InteropServices;

namespace FrameWise.Monitoring;

internal sealed class Nvml : IDisposable
{
    [StructLayout(LayoutKind.Sequential)] private struct Utilization { public uint Gpu, Memory; }
    [StructLayout(LayoutKind.Sequential)] private struct Memory { public ulong Total, Free, Used; }

    [DllImport("nvml.dll")] private static extern int nvmlInit_v2();
    [DllImport("nvml.dll")] private static extern int nvmlShutdown();
    [DllImport("nvml.dll")] private static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr device);
    [DllImport("nvml.dll")] private static extern int nvmlDeviceGetTemperature(IntPtr device, int sensor, out uint value);
    [DllImport("nvml.dll")] private static extern int nvmlDeviceGetUtilizationRates(IntPtr device, out Utilization value);
    [DllImport("nvml.dll")] private static extern int nvmlDeviceGetMemoryInfo(IntPtr device, out Memory value);
    [DllImport("nvml.dll")] private static extern int nvmlDeviceGetPowerUsage(IntPtr device, out uint value);
    [DllImport("nvml.dll")] private static extern int nvmlDeviceGetEnforcedPowerLimit(IntPtr device, out uint value);
    [DllImport("nvml.dll")] private static extern int nvmlDeviceGetClockInfo(IntPtr device, int type, out uint value);
    [DllImport("nvml.dll")] private static extern int nvmlDeviceGetFanSpeed(IntPtr device, out uint value);
    [DllImport("nvml.dll")] private static extern int nvmlDeviceGetCurrentClocksThrottleReasons(IntPtr device, out ulong value);
    [DllImport("nvml.dll")] private static extern int nvmlDeviceGetCurrPcieLinkWidth(IntPtr device, out uint value);
    [DllImport("nvml.dll")] private static extern int nvmlDeviceGetMaxPcieLinkWidth(IntPtr device, out uint value);
    [DllImport("nvml.dll")] private static extern int nvmlDeviceGetCurrPcieLinkGeneration(IntPtr device, out uint value);

    private readonly IntPtr _device;

    private Nvml(IntPtr device) => _device = device;

    public static Nvml? TryCreate()
    {
        try
        {
            if (nvmlInit_v2() != 0) return null;
            return nvmlDeviceGetHandleByIndex_v2(0, out var device) == 0 ? new Nvml(device) : null;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            return null;
        }
    }

    public sealed record Reading(double? Temp, double? Load, double? UsedMb, double? TotalMb, double? PowerW, double? LimitW,
        double? ClockMhz, double? Fan, bool Thermal, bool Power, bool Slowdown, int? Width, int? MaxWidth, int? Gen);

    public Reading Read()
    {
        double? U(int code, uint value) => code == 0 ? value : null;
        var temp = U(nvmlDeviceGetTemperature(_device, 0, out var t), t);
        double? load = nvmlDeviceGetUtilizationRates(_device, out var u) == 0 ? u.Gpu : null;
        var hasMemory = nvmlDeviceGetMemoryInfo(_device, out var m) == 0;
        var power = U(nvmlDeviceGetPowerUsage(_device, out var p), p) / 1000;
        var limit = U(nvmlDeviceGetEnforcedPowerLimit(_device, out var l), l) / 1000;
        var clock = U(nvmlDeviceGetClockInfo(_device, 0, out var c), c);
        var fan = U(nvmlDeviceGetFanSpeed(_device, out var f), f);
        if (nvmlDeviceGetCurrentClocksThrottleReasons(_device, out var reasons) != 0) reasons = 0;
        var width = U(nvmlDeviceGetCurrPcieLinkWidth(_device, out var w), w);
        var maxWidth = U(nvmlDeviceGetMaxPcieLinkWidth(_device, out var mw), mw);
        var gen = U(nvmlDeviceGetCurrPcieLinkGeneration(_device, out var g), g);
        return new Reading(temp, load, hasMemory ? m.Used / 1048576d : null, hasMemory ? m.Total / 1048576d : null, power, limit, clock, fan,
            (reasons & 0x60) != 0, (reasons & 0x4) != 0, (reasons & 0x88) != 0, (int?)width, (int?)maxWidth, (int?)gen);
    }

    public void Dispose() => nvmlShutdown();
}
