using System.Runtime.InteropServices;

namespace FrameWise.Monitoring;

internal sealed class Pdh : IDisposable
{
    private const uint FormatDouble = 0x200;
    private const uint NoCap = 0x8000;
    private const uint MoreData = 0x800007D2;

    [StructLayout(LayoutKind.Sequential)] private struct Value { public uint Status; public double Number; }
    [StructLayout(LayoutKind.Sequential)] private struct Item { public IntPtr Name; public Value Value; }

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern uint PdhOpenQuery(string? source, IntPtr user, out IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern uint PdhAddEnglishCounter(IntPtr query, string path, IntPtr user, out IntPtr counter);
    [DllImport("pdh.dll")] private static extern uint PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll")] private static extern uint PdhGetFormattedCounterValue(IntPtr counter, uint format, IntPtr type, out Value value);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern uint PdhGetFormattedCounterArray(IntPtr counter, uint format, ref uint size, ref uint count, IntPtr buffer);
    [DllImport("pdh.dll")] private static extern uint PdhCloseQuery(IntPtr query);

    private readonly IntPtr _query;

    public Pdh() => PdhOpenQuery(null, IntPtr.Zero, out _query);

    public IntPtr Add(string path) => PdhAddEnglishCounter(_query, path, IntPtr.Zero, out var counter) == 0 ? counter : IntPtr.Zero;

    public void Collect() => PdhCollectQueryData(_query);

    public double? Read(IntPtr counter) =>
        counter != IntPtr.Zero && PdhGetFormattedCounterValue(counter, FormatDouble | NoCap, IntPtr.Zero, out var value) == 0 && value.Status <= 1
            ? value.Number : null;

    public List<(string Name, double Value)> ReadAll(IntPtr counter)
    {
        var result = new List<(string, double)>();
        if (counter == IntPtr.Zero) return result;
        uint size = 0, count = 0;
        if (PdhGetFormattedCounterArray(counter, FormatDouble | NoCap, ref size, ref count, IntPtr.Zero) != MoreData || size == 0) return result;
        var buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            if (PdhGetFormattedCounterArray(counter, FormatDouble | NoCap, ref size, ref count, buffer) != 0) return result;
            var stride = Marshal.SizeOf<Item>();
            for (var i = 0; i < count; i++)
            {
                var item = Marshal.PtrToStructure<Item>(buffer + i * stride);
                if (item.Value.Status <= 1) result.Add((Marshal.PtrToStringUni(item.Name) ?? "", item.Value.Number));
            }
        }
        finally { Marshal.FreeHGlobal(buffer); }
        return result;
    }

    public void Dispose() => PdhCloseQuery(_query);
}
