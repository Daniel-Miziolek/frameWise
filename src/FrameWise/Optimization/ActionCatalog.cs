using System.Diagnostics;
using FrameWise.Core;
using FrameWise.Games;
using FrameWise.Monitoring;
using Microsoft.Win32;

namespace FrameWise.Optimization;

public sealed record ActionInfo
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required string Description { get; init; }
    public string Risk { get; init; } = "low";
    public bool Reversible { get; init; } = true;
    public bool NeedsAdmin { get; init; }
    public bool NeedsRestart { get; init; }
    public bool AutoSafe { get; init; }
    public string[] Parameters { get; init; } = [];
}

public sealed record ActionResult(bool Ok, string Message, Dictionary<string, string>? Undo = null);

public sealed record ActionContext(GameRef? Game, GraphicsConfig? Config, SystemFacts Facts, List<ProcessUsage> Processes, List<ProcessSampler.Entry> Entries);

public static class ActionCatalog
{
    private const string HighPerformance = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";
    private const string GameDvrKey = @"Software\Microsoft\Windows\CurrentVersion\GameDVR";
    private const string GameBarKey = @"Software\Microsoft\GameBar";
    private const string GpuPreferenceKey = @"Software\Microsoft\DirectX\UserGpuPreferences";
    private const string GraphicsDriversKey = @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers";

    public static ActionInfo[] All { get; } =
    [
        new() { Id = "high_performance_plan", Title = "Turn on the High performance power plan", Description = "Changes the Windows power plan. Uses more electricity.", AutoSafe = true },
        new() { Id = "disable_background_recording", Title = "Turn off background recording", Description = "Turns off “Record what happened” in Windows. Manual recording still works.", AutoSafe = true },
        new() { Id = "enable_game_mode", Title = "Turn on Game Mode", Description = "Windows limits background tasks while you play.", AutoSafe = true },
        new() { Id = "max_refresh_rate", Title = "Set the highest monitor refresh rate", Description = "Switches the current resolution to its highest supported refresh rate.", AutoSafe = true },
        new() { Id = "prefer_discrete_gpu", Title = "Assign the game to the fast graphics card", Description = "Sets the Windows GPU preference for the detected game's executable.", AutoSafe = true },
        new() { Id = "raise_game_priority", Title = "Raise the game's priority", Description = "Sets the priority to “above normal” until the game closes. Anti-cheat may block this.", AutoSafe = true },
        new() { Id = "lower_priority", Title = "Lower a background program's priority", Description = "The program keeps running but yields CPU time to the game.", AutoSafe = true, Parameters = ["process: process name from the background process list"] },
        new() { Id = "close_program", Title = "Close program", Description = "Asks the program's window to close. It may prompt you to save your work. Nothing is force-closed.", Risk = "medium", Parameters = ["process: name of a process with canClose=true"] },
        new() { Id = "change_game_setting", Title = "Change a game graphics setting", Description = "Writes one value to the game's config file and makes a backup. The game must be closed.", Risk = "medium", Parameters = ["setting: setting id from the game config", "value: raw value from the options list"] },
        new() { Id = "enable_hags", Title = "Turn on hardware-accelerated GPU scheduling", Description = "Turns on HAGS in the system registry.", Risk = "medium", NeedsAdmin = true, NeedsRestart = true },
        new() { Id = "open_storage_settings", Title = "Open storage settings", Description = "Opens the Windows page where you decide what to remove. The app itself deletes nothing.", Reversible = false }
    ];

    public static ActionInfo? Find(string id) => All.FirstOrDefault(a => a.Id == id);

    public static string Describe(ActionCall call, ActionContext context)
    {
        var title = Find(call.Id)?.Title ?? call.Id;
        var args = call.Args ?? [];
        switch (call.Id)
        {
            case "change_game_setting":
                var item = context.Config?.Items.FirstOrDefault(i => i.Id == args.GetValueOrDefault("setting"));
                var option = item?.Options.FirstOrDefault(o => o.Raw == args.GetValueOrDefault("value"));
                return item is null ? title : $"{item.Label}: {item.Display} → {option?.Label ?? args.GetValueOrDefault("value")}";
            case "close_program": return $"Close {ProgramName(context, args.GetValueOrDefault("process"))}";
            case "lower_priority": return $"Lower priority: {ProgramName(context, args.GetValueOrDefault("process"))}";
            case "max_refresh_rate": return $"Set the monitor to {context.Facts.MaxRefreshRate} Hz";
            default: return title;
        }
    }

    public static string? Blocked(ActionCall call, ActionContext c)
    {
        var info = Find(call.Id);
        if (info is null) return "Unknown action.";
        if (info.NeedsAdmin && !c.Facts.Elevated) return "Requires running the app as administrator.";
        var args = call.Args ?? [];
        switch (call.Id)
        {
            case "high_performance_plan":
                if (c.Facts.PowerPlan == Guid.Parse(HighPerformance)) return "The plan is already on.";
                return Native.PowerSchemeName(Guid.Parse(HighPerformance)) is null ? "This PC does not have the High performance plan." : null;
            case "disable_background_recording": return c.Facts.BackgroundRecording ? null : "Background recording is already off.";
            case "enable_game_mode": return c.Facts.GameMode ? "Game Mode is already on." : null;
            case "max_refresh_rate": return c.Facts.MaxRefreshRate > c.Facts.RefreshRate ? null : "The monitor already runs at its highest refresh rate.";
            case "enable_hags": return c.Facts.HagsDisabled ? null : "HAGS is not turned off.";
            case "prefer_discrete_gpu": return c.Game?.ExePath is null ? "The game's executable is unknown." : null;
            case "raise_game_priority": return c.Game is { Running: true } ? null : "The game is not running.";
            case "close_program":
                return c.Processes.Any(p => p.CanClose && p.Name.Equals(args.GetValueOrDefault("process"), StringComparison.OrdinalIgnoreCase)) ? null : "This program cannot be closed safely or is no longer running.";
            case "lower_priority":
                var target = args.GetValueOrDefault("process") ?? "";
                if (ProcessSampler.IsProtected(target)) return "This is a system process or a game launcher.";
                return c.Processes.Any(p => p.Name.Equals(target, StringComparison.OrdinalIgnoreCase)) ? null : "This program is not running.";
            case "change_game_setting":
                var item = c.Config?.Items.FirstOrDefault(i => i.Id == args.GetValueOrDefault("setting"));
                if (item is not { Editable: true } || c.Config?.File is null) return "This setting cannot be changed from the app.";
                if (item.Options.All(o => o.Raw != args.GetValueOrDefault("value"))) return "This value is not allowed for the setting.";
                if (item.Raw.Equals(args["value"], StringComparison.OrdinalIgnoreCase)) return "The setting already has this value.";
                return c.Game?.Running == true ? "Close the game. A running game overwrites the changes on exit." : null;
            default: return null;
        }
    }

    public static ActionResult Apply(ActionCall call, ActionContext c)
    {
        if (Blocked(call, c) is { } reason) return new(false, reason);
        var args = call.Args ?? [];
        try
        {
            return call.Id switch
            {
                "high_performance_plan" => SetPlan(Guid.Parse(HighPerformance), c.Facts.PowerPlan),
                "disable_background_recording" => SetDword(Registry.CurrentUser, GameDvrKey, "HistoricalCaptureEnabled", 0, "Background recording is off."),
                "enable_game_mode" => SetDword(Registry.CurrentUser, GameBarKey, "AutoGameModeEnabled", 1, "Game Mode is on."),
                "enable_hags" => SetDword(Registry.LocalMachine, GraphicsDriversKey, "HwSchMode", 2, "HAGS is on. Restart your PC."),
                "max_refresh_rate" => SetRefresh(c.Facts.DisplayDevice, c.Facts.MaxRefreshRate, c.Facts.RefreshRate),
                "prefer_discrete_gpu" => SetGpuPreference(c.Game!.ExePath!),
                "raise_game_priority" => SetPriority([c.Game!.ProcessId], ProcessPriorityClass.AboveNormal, "Game priority raised."),
                "lower_priority" => SetPriority(Pids(c, args["process"]), ProcessPriorityClass.BelowNormal, $"Priority of {args["process"]} lowered."),
                "close_program" => CloseProgram(c, args["process"]),
                "change_game_setting" => ChangeSetting(c, args["setting"], args["value"]),
                "open_storage_settings" => OpenStorage(),
                _ => new(false, "Unknown action.")
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException or System.Security.SecurityException)
        {
            Log.Error(call.Id, ex);
            return new(false, $"Failed: {Paths.Redact(ex.Message)}");
        }
    }

    public static ActionResult Revert(string actionId, Dictionary<string, string> undo)
    {
        try
        {
            switch (actionId)
            {
                case "high_performance_plan":
                    var plan = Guid.Parse(undo["plan"]);
                    return Native.PowerSetActiveScheme(IntPtr.Zero, ref plan) == 0 ? new(true, "Previous power plan restored.") : new(false, "Windows rejected the plan change.");
                case "disable_background_recording": return RestoreDword(Registry.CurrentUser, GameDvrKey, "HistoricalCaptureEnabled", undo);
                case "enable_game_mode": return RestoreDword(Registry.CurrentUser, GameBarKey, "AutoGameModeEnabled", undo);
                case "enable_hags": return RestoreDword(Registry.LocalMachine, GraphicsDriversKey, "HwSchMode", undo);
                case "max_refresh_rate":
                    var restored = SetRefresh(undo["device"], int.Parse(undo["hz"]), 0);
                    return restored with { Undo = null };
                case "prefer_discrete_gpu":
                    using (var key = Registry.CurrentUser.CreateSubKey(GpuPreferenceKey))
                    {
                        if (undo["value"].Length == 0) key.DeleteValue(undo["exe"], false);
                        else key.SetValue(undo["exe"], undo["value"], RegistryValueKind.String);
                    }
                    return new(true, "Previous GPU preference restored.");
                case "raise_game_priority" or "lower_priority": return RestorePriority(undo);
                case "close_program":
                    if (undo["path"].Length == 0 || !File.Exists(undo["path"])) return new(false, "The program's path is unknown. Start it manually.");
                    Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { undo["path"] } })?.Dispose();
                    return new(true, "Program started again.");
                case "change_game_setting": return RestoreSetting(undo);
                default: return new(false, "This action cannot be undone.");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException or KeyNotFoundException or System.Security.SecurityException)
        {
            Log.Error($"Undo {actionId}", ex);
            return new(false, $"Could not undo: {Paths.Redact(ex.Message)}");
        }
    }

    private static ActionResult SetPlan(Guid plan, Guid previous) =>
        Native.PowerSetActiveScheme(IntPtr.Zero, ref plan) == 0 && Native.ActivePowerScheme() == plan
            ? new(true, "The High performance plan is on.", new() { ["plan"] = previous.ToString() })
            : new(false, "Windows rejected the power plan change.");

    private static ActionResult SetDword(RegistryKey root, string path, string name, int value, string message)
    {
        using var key = root.CreateSubKey(path);
        var previous = key.GetValue(name) as int?;
        key.SetValue(name, value, RegistryValueKind.DWord);
        return new(true, message, new() { ["value"] = previous?.ToString() ?? "" });
    }

    private static ActionResult RestoreDword(RegistryKey root, string path, string name, Dictionary<string, string> undo)
    {
        using var key = root.CreateSubKey(path);
        if (undo["value"].Length == 0) key.DeleteValue(name, false);
        else key.SetValue(name, int.Parse(undo["value"]), RegistryValueKind.DWord);
        return new(true, "Previous setting restored.");
    }

    private static ActionResult SetRefresh(string device, int hz, int previous)
    {
        var mode = Native.NewDevMode();
        if (!Native.EnumDisplaySettings(device, -1, ref mode)) return new(false, "Could not read the monitor mode.");
        mode.DisplayFrequency = (uint)hz;
        mode.Fields = Native.DmPelsWidth | Native.DmPelsHeight | Native.DmDisplayFrequency;
        if (Native.ChangeDisplaySettingsEx(device, ref mode, IntPtr.Zero, 2, IntPtr.Zero) != 0) return new(false, $"The monitor does not accept {hz} Hz.");
        return Native.ChangeDisplaySettingsEx(device, ref mode, IntPtr.Zero, 1, IntPtr.Zero) == 0
            ? new(true, $"The monitor runs at {hz} Hz.", new() { ["device"] = device, ["hz"] = previous.ToString() })
            : new(false, "Windows rejected the refresh rate change.");
    }

    private static ActionResult SetGpuPreference(string exe)
    {
        using var key = Registry.CurrentUser.CreateSubKey(GpuPreferenceKey);
        var previous = key.GetValue(exe) as string ?? "";
        var parts = previous.Split(';', StringSplitOptions.RemoveEmptyEntries).Where(p => !p.StartsWith("GpuPreference=", StringComparison.OrdinalIgnoreCase));
        key.SetValue(exe, string.Concat(parts.Append("GpuPreference=2").Select(p => p + ";")), RegistryValueKind.String);
        return new(true, "Windows will use the fast graphics card the next time the game starts.", new() { ["exe"] = exe, ["value"] = previous });
    }

    private static ActionResult SetPriority(int[] pids, ProcessPriorityClass priority, string message)
    {
        var undo = new Dictionary<string, string>();
        foreach (var pid in pids)
        {
            try
            {
                using var process = Process.GetProcessById(pid);
                var previous = process.PriorityClass;
                process.PriorityClass = priority;
                undo[pid.ToString()] = $"{previous}|{process.StartTime.Ticks}";
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
        }
        return undo.Count > 0 ? new(true, message, undo) : new(false, "The system or anti-cheat does not allow changing the priority.");
    }

    private static ActionResult RestorePriority(Dictionary<string, string> undo)
    {
        foreach (var (pid, saved) in undo)
        {
            var parts = saved.Split('|');
            try
            {
                using var process = Process.GetProcessById(int.Parse(pid));
                if (process.StartTime.Ticks == long.Parse(parts[1])) process.PriorityClass = Enum.Parse<ProcessPriorityClass>(parts[0]);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
        }
        return new(true, "Priorities of running processes restored.");
    }

    private static ActionResult CloseProgram(ActionContext c, string name)
    {
        var path = c.Entries.FirstOrDefault(e => e.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && e.HasWindow)?.Path ?? "";
        var asked = 0;
        foreach (var pid in Pids(c, name))
        {
            try
            {
                using var process = Process.GetProcessById(pid);
                if (process.CloseMainWindow()) asked++;
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { }
        }
        if (asked == 0) return new(false, "The program has no window that can be closed.");
        for (var i = 0; i < 20; i++)
        {
            Thread.Sleep(250);
            var left = Process.GetProcessesByName(name);
            foreach (var process in left) process.Dispose();
            if (left.Length == 0) return new(true, "Program closed.", new() { ["path"] = path });
        }
        return new(true, "Close request sent. The program is still running: it may be waiting for your decision or staying in the system tray.", new() { ["path"] = path });
    }

    private static ActionResult ChangeSetting(ActionContext c, string id, string value)
    {
        var (definition, file) = GraphicsReader.Locate(c.Game!);
        var spec = definition?.Specs.FirstOrDefault(s => s.Id == id);
        if (definition is null || spec is null || file is null) return new(false, "The game's settings file was not found.");
        var previous = WriteSetting(definition, file, spec.Section, spec.Key, value, out var backup);
        return previous is null
            ? new(false, "Could not save the setting.")
            : new(true, $"{spec.Label}: saved. The change takes effect when you start the game.", new() { ["definition"] = definition.Id, ["file"] = file, ["setting"] = id, ["value"] = previous, ["written"] = value, ["backup"] = backup });
    }

    private static ActionResult RestoreSetting(Dictionary<string, string> undo)
    {
        var definition = ConfigDefinitions.All.First(d => d.Id == undo["definition"]);
        var spec = definition.Specs.First(s => s.Id == undo["setting"]);
        if (!File.Exists(undo["file"])) return new(false, "The game's settings file no longer exists.");
        return WriteSetting(definition, undo["file"], spec.Section, spec.Key, undo["value"], out _) is null
            ? new(false, "Could not restore the setting.")
            : new(true, $"{spec.Label}: previous value restored.");
    }

    internal static string? WriteSetting(ConfigDefinition definition, string file, string? section, string key, string value, out string backup)
    {
        backup = Path.Combine(Paths.Backups, $"{DateTime.Now:yyyyMMdd-HHmmss-fff}-{definition.Id}-{Path.GetFileName(file)}");
        var (text, encoding) = ConfigDocument.Read(file);
        var document = new ConfigDocument(definition.Format, text);
        var previous = document.Get(section, key);
        if (previous is null || !document.Set(section, key, value)) return null;
        File.Copy(file, backup, true);
        ConfigDocument.Write(file, document.Text, encoding);
        return new ConfigDocument(definition.Format, ConfigDocument.Read(file).Text).Get(section, key) == value ? previous : null;
    }

    private static ActionResult OpenStorage()
    {
        Process.Start(new ProcessStartInfo("ms-settings:storagesense") { UseShellExecute = true })?.Dispose();
        return new(true, "Opened the Windows storage settings.");
    }

    private static int[] Pids(ActionContext c, string name) => c.Entries.Where(e => e.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Select(e => e.Pid).ToArray();
    private static string ProgramName(ActionContext c, string? name) => c.Processes.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase))?.Description ?? name ?? "program";
}
