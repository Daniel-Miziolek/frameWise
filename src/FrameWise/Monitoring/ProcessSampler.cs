using System.Diagnostics;
using FrameWise.Core;

namespace FrameWise.Monitoring;

public sealed class ProcessSampler
{
    private static readonly HashSet<string> Protected = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "Idle", "Registry", "Memory Compression", "Secure System", "smss", "csrss", "wininit", "winlogon", "services", "lsass", "lsaiso",
        "svchost", "dwm", "fontdrvhost", "explorer", "sihost", "taskhostw", "RuntimeBroker", "SearchHost", "StartMenuExperienceHost", "ShellExperienceHost",
        "TextInputHost", "ctfmon", "audiodg", "conhost", "spoolsv", "MsMpEng", "NisSrv", "SecurityHealthService", "MpDefenderCoreService", "WmiPrvSE",
        "dllhost", "vmmem", "vmcompute", "FrameWise", "msedgewebview2", "NVDisplay.Container", "nvcontainer", "NVIDIA Overlay", "ApplicationFrameHost",
        "SystemSettings", "LogonUI", "WUDFHost", "dasHost", "BEService", "EasyAntiCheat", "EasyAntiCheat_EOS", "vgc", "vgtray", "EAAntiCheat.GameService",
        "steam", "steamwebhelper", "EpicGamesLauncher", "EADesktop", "RiotClientServices", "Battle.net", "UbisoftConnect", "GalaxyClient"
    };

    private readonly Dictionary<int, (long Cpu, long Created, long Stamp)> _previous = [];
    private readonly Dictionary<int, (long Created, string? Path, string Description)> _identity = [];

    public sealed record Entry(int Pid, string Name, string? Path, string Description, double Cpu, double RamMb, bool HasWindow, string Title);

    public List<Entry> Sample()
    {
        var entries = new List<Entry>();
        var alive = new HashSet<int>();
        var now = Stopwatch.GetTimestamp();
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    var pid = process.Id;
                    if (pid <= 4) continue;
                    alive.Add(pid);
                    double cpu = 0;
                    var ticks = Native.ProcessCpuTicks(pid);
                    if (ticks is { } current)
                    {
                        if (_previous.TryGetValue(pid, out var old) && old.Created == current.Created)
                        {
                            var elapsed = Stopwatch.GetElapsedTime(old.Stamp, now).TotalMilliseconds * 10_000 * Environment.ProcessorCount;
                            if (elapsed > 0) cpu = Math.Clamp((current.Cpu - old.Cpu) / elapsed * 100, 0, 100);
                        }
                        _previous[pid] = (current.Cpu, current.Created, now);
                    }
                    var created = ticks?.Created ?? 0;
                    if (!_identity.TryGetValue(pid, out var identity) || identity.Created != created)
                    {
                        var path = Native.ProcessPath(pid);
                        _identity[pid] = identity = (created, path, Describe(path, process.ProcessName));
                    }
                    var window = process.MainWindowHandle != IntPtr.Zero;
                    entries.Add(new Entry(pid, process.ProcessName, identity.Path, identity.Description, cpu, process.WorkingSet64 / 1048576d, window, window ? process.MainWindowTitle : ""));
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            }
        }
        foreach (var pid in _previous.Keys.Where(p => !alive.Contains(p)).ToArray()) _previous.Remove(pid);
        foreach (var pid in _identity.Keys.Where(p => !alive.Contains(p)).ToArray()) _identity.Remove(pid);
        return entries;
    }

    public static bool IsProtected(string name) => Protected.Contains(name);

    public static List<ProcessUsage> Group(IEnumerable<Entry> entries, IReadOnlyDictionary<int, double> gpu, int gamePid) =>
        entries.Where(e => e.Pid != gamePid)
            .GroupBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g => new ProcessUsage(g.Key, g.Select(e => e.Description).FirstOrDefault(d => d.Length > 0) ?? g.Key,
                Math.Round(g.Sum(e => e.Cpu), 1), Math.Round(g.Sum(e => e.RamMb)), Math.Round(g.Sum(e => gpu.GetValueOrDefault(e.Pid)), 1),
                g.Count(), g.Any(e => e.HasWindow), g.Any(e => e.HasWindow) && !IsProtected(g.Key) && g.All(e => !IsWindowsPath(e.Path))))
            .ToList();

    public static bool IsWindowsPath(string? path) =>
        path is not null && path.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows), StringComparison.OrdinalIgnoreCase);

    private static string Describe(string? path, string fallback)
    {
        if (path is null) return fallback;
        try
        {
            var description = FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim();
            return string.IsNullOrEmpty(description) ? fallback : description;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return fallback; }
    }
}
