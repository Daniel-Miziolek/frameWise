using FrameWise.Core;
using FrameWise.Monitoring;

namespace FrameWise.Games;

public sealed class GameDetector
{
    private static readonly HashSet<string> NotGames = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome", "firefox", "msedge", "opera", "brave", "vivaldi", "vlc", "mpc-hc64", "obs64", "Discord", "Spotify", "Code", "devenv", "rider64", "claude",
        "blender", "Photoshop", "Resolve", "AfterFX", "Adobe Premiere Pro", "Unity", "UnrealEditor", "mstsc", "TeamViewer", "AnyDesk", "parsecd", "Teams",
        "ms-teams", "WindowsTerminal", "wallpaper64", "wallpaper32", "FrameWise", "msedgewebview2", "Video.UI", "PhotosApp", "Netflix", "slack", "cursor"
    };

    private List<InstalledGame> _library = [];

    public void SetLibrary(List<InstalledGame> library) => _library = library;

    public (GameRef Game, IntPtr Window)? Detect(List<ProcessSampler.Entry> processes, IReadOnlyDictionary<int, double> gpu, FrameMonitor frames)
    {
        var foregroundWindow = Native.GetForegroundWindow();
        Native.GetWindowThreadProcessId(foregroundWindow, out var foregroundPid);
        GameRef? best = null;
        double bestScore = 0;
        foreach (var process in processes)
        {
            var foreground = process.Pid == foregroundPid;
            var load = gpu.GetValueOrDefault(process.Pid);
            var candidate = Match(process, foreground, load, foreground && IsFullscreen(foregroundWindow));
            if (candidate is null) continue;
            var score = 1 + load / 10 + (foreground ? 5 : 0) + (process.HasWindow ? 3 : 0) + (frames.IsPresenting(process.Pid) ? 4 : 0)
                + (candidate.Profile is not null ? 4 : 0) + Math.Min(3, process.RamMb / 1024);
            if (score <= bestScore) continue;
            best = candidate;
            bestScore = score;
        }
        if (best is null || bestScore < 4) return null;
        return (best, best.Foreground ? foregroundWindow : IntPtr.Zero);
    }

    private GameRef? Match(ProcessSampler.Entry process, bool foreground, double gpuLoad, bool fullscreen)
    {
        if (NotGames.Contains(process.Name) || ProcessSampler.IsWindowsPath(process.Path)) return null;
        var exe = process.Path ?? process.Name + ".exe";
        var file = Path.GetFileName(exe);
        var known = GameLibrary.Profiles.FirstOrDefault(p => p.Exes.Contains(file, StringComparer.OrdinalIgnoreCase));
        var installed = process.Path is null ? null : _library.FirstOrDefault(g => GameLibrary.IsInside(process.Path, g.Directory));

        if (process.Name is "javaw" or "java" && process.Title.StartsWith("Minecraft", StringComparison.OrdinalIgnoreCase))
            known = GameLibrary.Profiles.First(p => p.Id == "minecraft");
        if (known is null && GameLibrary.IsIgnoredExe(exe)) return null;
        var heuristic = known is null && installed is null && foreground && fullscreen && gpuLoad > 25 && process.RamMb > 400 && process.Path is not null;
        if (known is null && installed is null && !heuristic) return null;

        var directory = installed?.Directory ?? (process.Path is null ? "" : Path.GetDirectoryName(process.Path)!);
        var name = known?.Name ?? installed?.Name ?? (process.Description.Length > 0 ? process.Description : process.Name);
        if (known is not null && installed is not null && known.Id == "fm") name = installed.Name;
        return new GameRef
        {
            Name = name,
            Directory = directory,
            ExePath = process.Path,
            Platform = installed?.Platform ?? "",
            ProcessId = process.Pid,
            Running = true,
            Foreground = foreground,
            WindowTitle = process.Title,
            Engine = GameLibrary.DetectEngine(directory, process.Path),
            Profile = known ?? GameLibrary.FindProfile(name, exe)
        };
    }

    private static bool IsFullscreen(IntPtr window)
    {
        if (window == IntPtr.Zero || !Native.GetWindowRect(window, out var rect)) return false;
        var info = new Native.MonitorInfoEx { Size = System.Runtime.InteropServices.Marshal.SizeOf<Native.MonitorInfoEx>() };
        return Native.GetMonitorInfo(Native.MonitorFromWindow(window, 2), ref info)
            && rect.Left <= info.Monitor.Left && rect.Top <= info.Monitor.Top && rect.Right >= info.Monitor.Right && rect.Bottom >= info.Monitor.Bottom;
    }
}
