using System.Text.Json;
using FrameWise.Core;
using FrameWise.Optimization;

namespace FrameWise.Ai;

public static class AgentState
{
    public static string Serialize(Engine engine)
    {
        var s = engine.Latest;
        var specs = engine.Specs;
        return Paths.Redact(JsonSerializer.Serialize(new
        {
            specs = new { specs.Cpu, specs.Cores, specs.Threads, specs.Gpu, specs.GpuDriver, specs.GpuDriverDate, specs.VramGb, specs.RamGb, specs.RamType, ram = specs.RamModules.Select(m => new { m.ConfiguredMts, m.RatedMts }), specs.Motherboard, specs.Os, specs.IsLaptop },
            game = s.Game is null ? null : new { s.Game.Name, s.Game.Platform, s.Game.Engine, s.Game.Running, s.Game.Foreground, knownProfile = s.Game.Profile is not null },
            measured = s.Frames,
            expected = s.Estimate,
            verdict = s.Verdict,
            hardware = s.Hardware with { CpuThreads = [] },
            graphics = s.Config is null ? null : new
            {
                s.Config.Width, s.Config.Height, s.Config.DisplayMode, s.Config.VSync, s.Config.FpsCap, s.Config.RayTracing, s.Config.Upscaler, s.Config.RenderScale, s.Config.FrameGeneration, s.Config.Quality, s.Config.QualityKnown,
                items = s.Config.Items.Select(i => new { i.Id, i.Label, i.Raw, i.Display, i.Impact, i.Editable, options = i.Options })
            },
            windows = s.Facts,
            issues = s.Issues.Select(i => new { i.Id, i.Severity, i.Title, i.Detail, i.Evidence, i.Gain, i.Cause, i.Steps, actions = i.Actions.Select(a => new { a.Id, a.Args, a.Label, a.Blocked }) }),
            processes = s.Processes.Select(p => new { p.Name, p.Description, p.CpuPercent, p.RamMb, p.GpuPercent, p.CanClose }),
            actions = ActionCatalog.All.Select(a => new { a.Id, a.Title, a.Description, a.Risk, a.Reversible, a.NeedsAdmin, a.NeedsRestart, a.Parameters, blocked = a.Parameters.Length == 0 ? engine.Preview(new ActionCall(a.Id)).Blocked : null }),
            history = engine.History.Records.Take(15).Select(r => new { r.Id, r.Title, r.By, r.Time, r.FpsBefore, r.Reversible, r.Reverted })
        }, Json.Options));
    }
}
