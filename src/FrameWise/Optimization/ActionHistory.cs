using System.Text.Json;
using FrameWise.Core;

namespace FrameWise.Optimization;

public sealed record ActionRecord
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N")[..8];
    public string ActionId { get; init; } = "";
    public string Title { get; init; } = "";
    public string Message { get; init; } = "";
    public DateTime Time { get; init; } = DateTime.Now;
    public string By { get; init; } = "user";
    public string? Game { get; init; }
    public double? FpsBefore { get; init; }
    public bool Reversible { get; init; }
    public bool Reverted { get; init; }
    public Dictionary<string, string> Undo { get; init; } = [];
}

public sealed class ActionHistory
{
    private readonly string _file;
    private readonly object _gate = new();
    private List<ActionRecord> _records = [];

    public ActionHistory(string? file = null)
    {
        _file = file ?? Path.Combine(Paths.Data, "history.json");
        try { if (File.Exists(_file)) _records = JsonSerializer.Deserialize<List<ActionRecord>>(File.ReadAllText(_file), Json.Options) ?? []; }
        catch (Exception ex) when (ex is IOException or JsonException) { Log.Error("History", ex); }
    }

    public List<ActionRecord> Records { get { lock (_gate) return [.. _records.OrderByDescending(r => r.Time)]; } }

    public void Add(ActionRecord record)
    {
        lock (_gate)
        {
            _records.Add(record);
            if (_records.Count > 200) _records = _records.TakeLast(200).ToList();
            Save();
        }
    }

    public ActionResult Revert(string id)
    {
        ActionRecord? record;
        lock (_gate) record = _records.FirstOrDefault(r => r.Id == id);
        if (record is null || !record.Reversible) return new(false, "This action cannot be undone.");
        if (record.Reverted) return new(false, "This action has already been undone.");
        var result = ActionCatalog.Revert(record.ActionId, record.Undo);
        if (!result.Ok) return result;
        lock (_gate)
        {
            _records = _records.Select(r => r.Id == id ? r with { Reverted = true } : r).ToList();
            Save();
        }
        return result;
    }

    private void Save()
    {
        try { File.WriteAllText(_file, JsonSerializer.Serialize(_records, Json.Options)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Error("Saving history", ex); }
    }
}
