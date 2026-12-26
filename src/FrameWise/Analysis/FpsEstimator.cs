using FrameWise.Core;

namespace FrameWise.Analysis;

public static class FpsEstimator
{
    private const double ReferencePixels = 2560d * 1440;

    public static FpsEstimate Estimate(SystemSpecs specs, SystemFacts facts, GameProfile? profile, GraphicsConfig config)
    {
        var game = profile ?? new GameProfile();
        var quality = Math.Clamp(config.Quality, 0, 1);
        var pixels = Math.Max(1, config.Width * (double)config.Height) * config.RenderScale * config.RenderScale;
        var gpu = game.Gpu * specs.GpuScore / 100 * Math.Pow(ReferencePixels / pixels, game.Res) * Math.Pow(game.Low, 1 - quality);
        if (config.RenderScale < 0.99) gpu *= 0.93;
        if (config.RayTracing) gpu *= game.Rt;
        var cpu = game.Cpu * specs.CpuScore / 100 * (1 + 0.25 * (1 - quality));
        if (config.RayTracing) cpu *= 0.88;

        const double sharpness = 6;
        var uncapped = Math.Pow(Math.Pow(gpu, -sharpness) + Math.Pow(cpu, -sharpness), -1 / sharpness);
        if (config.FrameGeneration) uncapped *= 1.6;

        double? cap = null;
        string? reason = null;
        void Limit(double? value, string text)
        {
            if (value is not > 0 || (cap is { } current && current <= value)) return;
            cap = value;
            reason = text;
        }
        Limit(config.FpsCap, "the FPS cap in the game settings");
        Limit(game.Cap, "a cap built into the game");
        if (config.VSync == true && facts.RefreshRate > 0) Limit(facts.RefreshRate, $"VSync at {facts.RefreshRate} Hz");

        var expected = cap is { } c ? Math.Min(c, uncapped) : uncapped;
        var (confidence, spread, why) = Confidence(specs, profile, config);
        return new FpsEstimate
        {
            Expected = Math.Round(expected),
            Low = Math.Round(Math.Min(expected, uncapped * (1 - spread))),
            High = Math.Round(cap is { } top ? Math.Min(top, uncapped * (1 + spread)) : uncapped * (1 + spread)),
            Uncapped = Math.Round(uncapped),
            GpuLimit = Math.Round(gpu),
            CpuLimit = Math.Round(cpu),
            Limiter = cap is { } applied && applied < uncapped ? "cap" : gpu < cpu ? "gpu" : "cpu",
            Cap = cap,
            CapReason = cap is { } effective && effective < uncapped ? reason : null,
            Confidence = confidence,
            ConfidenceReason = why
        };
    }

    private static (string, double, string) Confidence(SystemSpecs specs, GameProfile? profile, GraphicsConfig config)
    {
        var gaps = new List<string>();
        if (profile is null) gaps.Add("no profile for this game");
        if (!config.QualityKnown) gaps.Add("unknown detail level");
        if (config.ResolutionFromDesktop) gaps.Add("resolution taken from the desktop");
        if (!specs.GpuScoreKnown) gaps.Add("unrecognized graphics card");
        if (!specs.CpuScoreKnown) gaps.Add("unrecognized CPU");
        if (config.FrameGeneration) gaps.Add("frame generation");
        if (profile is null || gaps.Count >= 3) return ("very low", 0.4, string.Join(", ", gaps));
        return gaps.Count > 0 ? ("low", 0.28, string.Join(", ", gaps)) : ("medium", 0.2, "game, hardware and settings recognized");
    }
}
