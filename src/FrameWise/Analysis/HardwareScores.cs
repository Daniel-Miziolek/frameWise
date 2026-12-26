using FrameWise.Core;

namespace FrameWise.Analysis;

public static class HardwareScores
{
    private static readonly (string Key, double Score)[] Gpus = Order(Json.Resource<Dictionary<string, double>>("gpus.json"));
    private static readonly Dictionary<string, (string Key, double Score)[]> Cpus =
        Json.Resource<Dictionary<string, Dictionary<string, double>>>("cpus.json").ToDictionary(p => p.Key, p => Order(p.Value));

    public static (double Score, bool Known) Gpu(string name)
    {
        foreach (var (key, score) in Gpus)
        {
            if (!name.Contains(key, StringComparison.OrdinalIgnoreCase)) continue;
            var laptop = name.Contains("Laptop", StringComparison.OrdinalIgnoreCase) || name.Contains("Max-Q", StringComparison.OrdinalIgnoreCase);
            return laptop && !key.Contains("Laptop", StringComparison.Ordinal) ? (Math.Round(score * 0.75), true) : (score, true);
        }
        return (40, false);
    }

    public static (double Score, bool Known) Cpu(string name, int cores)
    {
        var table = Cpus[name.Contains("AMD", StringComparison.OrdinalIgnoreCase) || name.Contains("Ryzen", StringComparison.OrdinalIgnoreCase) ? "amd" : "intel"];
        var tokens = name.Split(' ', '-');
        foreach (var (key, score) in table)
            if (tokens.Any(t => t.StartsWith(key, StringComparison.OrdinalIgnoreCase))) return (score, true);
        return (Math.Clamp(35 + cores * 3, 40, 70), false);
    }

    private static (string, double)[] Order(Dictionary<string, double> map) => map.OrderByDescending(p => p.Key.Length).Select(p => (p.Key, p.Value)).ToArray();
}
