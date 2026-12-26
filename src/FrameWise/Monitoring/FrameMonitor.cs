using FrameWise.Core;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Session;

namespace FrameWise.Monitoring;

public sealed class FrameMonitor : IDisposable
{
    private static readonly Guid Dxgi = new("CA11C036-0102-4A2D-A6AD-F03CFED5D3C9");
    private static readonly Guid D3D9 = new("783ACA0A-790E-4D7F-8451-AA850511C6B9");
    private static readonly Guid DxgKrnl = new("802EC45A-1E99-4B83-9920-87C98277BA9D");
    private const string SessionName = "FrameWise-Frames";
    private const double HistoryMs = 60_000;

    private readonly object _gate = new();
    private readonly Dictionary<int, ProcessFrames> _processes = [];
    private TraceEventSession? _session;
    private Thread? _thread;
    private double _lastEventMs;

    public bool Available { get; private set; }
    public string? Error { get; private set; }

    public void Start()
    {
        try
        {
            _session = new TraceEventSession(SessionName) { StopOnDispose = true, BufferSizeMB = 32 };
            _session.EnableProvider(Dxgi, TraceEventLevel.Informational, ulong.MaxValue, new TraceEventProviderOptions { EventIDsToEnable = [42, 55] });
            _session.EnableProvider(D3D9, TraceEventLevel.Informational, ulong.MaxValue, new TraceEventProviderOptions { EventIDsToEnable = [1] });
            _session.EnableProvider(DxgKrnl, TraceEventLevel.Informational, 0x8000001, new TraceEventProviderOptions { EventIDsToEnable = [184] });
            _session.Source.AllEvents += OnEvent;
            _thread = new Thread(() =>
            {
                try { _session.Source.Process(); }
                catch (Exception ex)
                {
                    Available = false;
                    Error = ex.Message;
                    Log.Error("ETW", ex);
                }
            }) { IsBackground = true, Name = "ETW" };
            _thread.Start();
            Available = true;
        }
        catch (Exception ex)
        {
            Available = false;
            Error = ex is UnauthorizedAccessException ? "No permission to track frames." : ex.Message;
            Log.Error("ETW start", ex);
            _session?.Dispose();
            _session = null;
        }
    }

    private void OnEvent(TraceEvent e)
    {
        var provider = e.ProviderGuid;
        var kernel = provider == DxgKrnl;
        var id = (int)e.ID;
        if (!(kernel && id == 184) && !(provider == Dxgi && id is 42 or 55) && !(provider == D3D9 && id == 1)) return;
        ulong chain = 0;
        uint flags = 0;
        var sync = -1;
        if (!kernel)
        {
            var data = e.EventData();
            var pointer = e.PointerSize;
            if (data.Length >= pointer) chain = pointer == 8 ? BitConverter.ToUInt64(data, 0) : BitConverter.ToUInt32(data, 0);
            if (provider == Dxgi && data.Length >= pointer + 8)
            {
                flags = BitConverter.ToUInt32(data, pointer);
                sync = BitConverter.ToInt32(data, pointer + 4);
            }
            if ((flags & 1) != 0) return;
        }
        Add(e.ProcessID, kernel, chain, sync, e.TimeStampRelativeMSec, provider == D3D9 ? "Direct3D 9" : "DirectX");
    }

    internal void Add(int pid, bool kernel, ulong chain, int sync, double timeMs, string api)
    {
        lock (_gate)
        {
            _lastEventMs = Math.Max(_lastEventMs, timeMs);
            if (!_processes.TryGetValue(pid, out var process)) _processes[pid] = process = new ProcessFrames();
            var chains = kernel ? process.Kernel : process.Runtime;
            if (!chains.TryGetValue(chain, out var frames)) chains[chain] = frames = new Frames { Api = kernel ? "Vulkan/OpenGL" : api };
            frames.Times.Enqueue(timeMs);
            frames.LastMs = timeMs;
            if (sync >= 0) frames.Sync = sync;
            while (frames.Times.Count > 0 && timeMs - frames.Times.Peek() > HistoryMs) frames.Times.Dequeue();
        }
    }

    public FrameStats? Stats(int pid, double windowSeconds = 30)
    {
        double[] times;
        Frames frames;
        lock (_gate)
        {
            Evict();
            if (!_processes.TryGetValue(pid, out var process)) return null;
            var best = Best(process.Runtime) ?? Best(process.Kernel);
            if (best is null) return null;
            frames = best;
            var from = frames.LastMs - windowSeconds * 1000;
            times = frames.Times.Where(t => t >= from).ToArray();
        }
        return Compute(times, frames.Sync > 0, frames.Api);
    }

    public double[] RecentFrameTimes(int pid, int count)
    {
        lock (_gate)
        {
            if (!_processes.TryGetValue(pid, out var process)) return [];
            var frames = Best(process.Runtime) ?? Best(process.Kernel);
            if (frames is null) return [];
            var times = frames.Times.TakeLast(count + 1).ToArray();
            return times.Skip(1).Select((t, i) => Math.Round(t - times[i], 2)).ToArray();
        }
    }

    public bool IsPresenting(int pid)
    {
        lock (_gate) return _processes.TryGetValue(pid, out var process) && (Best(process.Runtime) ?? Best(process.Kernel)) is not null;
    }

    internal static FrameStats? Compute(double[] times, bool vsync, string api)
    {
        if (times.Length < 10) return null;
        var deltas = new double[times.Length - 1];
        for (var i = 1; i < times.Length; i++) deltas[i - 1] = Math.Max(0.01, times[i] - times[i - 1]);
        var last = times[^1];
        var recent = deltas.Where((_, i) => last - times[i + 1] < 1000).ToArray();
        var span = last - times[0];
        var sorted = deltas.OrderDescending().ToArray();
        var worst = sorted.Take(Math.Max(1, sorted.Length / 100)).Average();
        var median = sorted[sorted.Length / 2];
        return new FrameStats
        {
            Fps = Math.Round(1000 / recent.Average(), 1),
            AverageFps = Math.Round(deltas.Length * 1000 / span, 1),
            Low1Percent = Math.Round(1000 / worst, 1),
            FrameTimeMs = Math.Round(recent.Average(), 2),
            StutterCount = deltas.Count(d => d > median * 2.5 && d - median > 8),
            WindowSeconds = Math.Round(span / 1000, 1),
            VSyncActive = vsync,
            Api = api
        };
    }

    private Frames? Best(Dictionary<ulong, Frames> chains) =>
        chains.Values.Where(f => _lastEventMs - f.LastMs < 3000 && f.Times.Count > 10)
            .MaxBy(f => f.Times.Count(t => t > f.LastMs - 2000));

    private void Evict()
    {
        foreach (var (pid, process) in _processes.ToArray())
        {
            foreach (var chains in new[] { process.Runtime, process.Kernel })
                foreach (var (key, frames) in chains.ToArray())
                    if (_lastEventMs - frames.LastMs > HistoryMs) chains.Remove(key);
            if (process.Runtime.Count == 0 && process.Kernel.Count == 0) _processes.Remove(pid);
        }
    }

    public void Dispose()
    {
        _session?.Dispose();
        _thread?.Join(2000);
    }

    private sealed class ProcessFrames
    {
        public Dictionary<ulong, Frames> Runtime { get; } = [];
        public Dictionary<ulong, Frames> Kernel { get; } = [];
    }

    private sealed class Frames
    {
        public Queue<double> Times { get; } = new();
        public double LastMs { get; set; }
        public int Sync { get; set; }
        public string Api { get; init; } = "";
    }
}
