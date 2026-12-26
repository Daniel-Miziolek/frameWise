using FrameWise.Analysis;
using FrameWise.Games;
using FrameWise.Monitoring;
using FrameWise.Optimization;

namespace FrameWise.Core;

public sealed record ActionView(string Id, Dictionary<string, string> Args, string Label, string Risk, bool Reversible, bool NeedsRestart, bool AutoSafe, string? Blocked);

public sealed record IssueView(string Id, Severity Severity, string Title, string Detail, string Evidence, string? Gain, bool Cause, List<ActionView> Actions, List<string> Steps);

public sealed record Snapshot
{
    public DateTime Time { get; init; } = DateTime.UtcNow;
    public GameRef? Game { get; init; }
    public HardwareSample Hardware { get; init; } = new();
    public FrameStats? Frames { get; init; }
    public double[] FrameTimes { get; init; } = [];
    public GraphicsConfig? Config { get; init; }
    public FpsEstimate? Estimate { get; init; }
    public Verdict Verdict { get; init; } = new("idle", "", "");
    public List<IssueView> Issues { get; init; } = [];
    public SystemFacts Facts { get; init; } = new();
    public List<ProcessUsage> Processes { get; init; } = [];
    public bool FrameTracking { get; init; }
    public string? FrameTrackingError { get; init; }
}

public sealed class Engine : IDisposable
{
    private readonly object _gate = new();
    private readonly SemaphoreSlim _actions = new(1, 1);
    private readonly CancellationTokenSource _stop = new();
    private readonly Queue<HardwareSample> _samples = new();
    private readonly FrameMonitor _frames = new();
    private readonly ProcessSampler _processes = new();
    private readonly GameDetector _detector = new();
    private HardwareMonitor? _hardware;
    private Task? _loop;
    private List<ProcessSampler.Entry> _entries = [];
    private GameRef? _selected;
    private GameRef? _current;
    private GraphicsConfig? _config;
    private SystemFacts _facts = new();
    private DateTime _factsAt;
    private DateTime _configAt;
    private DateTime _foregroundSince = DateTime.MaxValue;
    private IntPtr _gameWindow;

    public SystemSpecs Specs { get; private set; } = new();
    public List<InstalledGame> Library { get; private set; } = [];
    public ActionHistory History { get; } = new();
    public Snapshot Latest { get; private set; } = new();
    public event Action<Snapshot>? Updated;
    public event Action? Ready;

    public void Start() => _loop = Task.Factory.StartNew(Run, _stop.Token, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    private void Run()
    {
        try
        {
            Specs = SystemInspector.ReadSpecs();
            Library = GameLibrary.Scan();
            _detector.SetLibrary(Library);
            _hardware = new HardwareMonitor(Specs.CpuBaseMhz);
            _frames.Start();
        }
        catch (Exception ex) { Log.Error("Engine start", ex); }
        Ready?.Invoke();
        while (!_stop.IsCancellationRequested)
        {
            var started = DateTime.UtcNow;
            try
            {
                Tick();
                Updated?.Invoke(Latest);
            }
            catch (Exception ex) { Log.Error("Measurement loop", ex); }
            var wait = TimeSpan.FromSeconds(1) - (DateTime.UtcNow - started);
            if (wait > TimeSpan.Zero) _stop.Token.WaitHandle.WaitOne(wait);
        }
    }

    private int _tick;

    private void Tick()
    {
        var sample = _hardware?.Sample() ?? new HardwareSample();
        var gpu = _hardware?.GpuByProcess ?? new Dictionary<int, double>();
        if (_tick++ % 2 == 0) _entries = _processes.Sample();
        lock (_gate)
        {
            _samples.Enqueue(sample);
            while (_samples.Count > 120) _samples.Dequeue();

            var detected = _detector.Detect(_entries, gpu, _frames);
            var game = detected?.Game ?? _selected;
            if (detected is { Window: var window } && window != IntPtr.Zero) _gameWindow = window;
            if (detected is null) _gameWindow = IntPtr.Zero;
            var changed = !SameGame(game, _current);
            var foregroundChanged = game?.Foreground != _current?.Foreground;
            _current = game;
            if (changed || foregroundChanged) _foregroundSince = game is { Running: true, Foreground: true } ? DateTime.UtcNow : DateTime.MaxValue;
            if (changed || DateTime.UtcNow - _factsAt > TimeSpan.FromSeconds(5)) RefreshFacts();
            if (game is null) _config = null;
            else if (changed || DateTime.UtcNow - _configAt > TimeSpan.FromSeconds(5)) RefreshConfig();

            var seconds = _foregroundSince == DateTime.MaxValue ? 0 : (DateTime.UtcNow - _foregroundSince).TotalSeconds;
            var span = (int)Math.Clamp(seconds, 1, 30);
            Latest = Build(sample, gpu, game, span);
        }
    }

    private Snapshot Build(HardwareSample sample, IReadOnlyDictionary<int, double> gpu, GameRef? game, int span)
    {
        var running = game is { Running: true };
        var stats = running ? _frames.Stats(game!.ProcessId, span) : null;
        var usage = ProcessSampler.Group(_entries, gpu, running ? game!.ProcessId : 0);
        var estimate = game is null || _config is null ? null : FpsEstimator.Estimate(Specs, _facts, game.Profile, _config);
        var context = new DiagnosticContext
        {
            Specs = Specs, Facts = _facts, Latest = sample, Game = game, Config = _config, Estimate = estimate, Frames = stats, Processes = usage,
            Window = HardwareWindow.From(_samples.TakeLast(running ? span : 15).ToArray())
        };
        var issues = PerformanceDoctor.Analyze(context);
        var actionContext = new ActionContext(game, _config, _facts, usage, _entries);
        return new Snapshot
        {
            Game = game,
            Hardware = sample,
            Frames = stats,
            FrameTimes = running ? _frames.RecentFrameTimes(game!.ProcessId, 240) : [],
            Config = _config,
            Estimate = estimate,
            Verdict = PerformanceDoctor.Judge(context, issues, _frames.Available),
            Issues = issues.Select(i => new IssueView(i.Id, i.Severity, i.Title, i.Detail, i.Evidence, i.Gain, i.Cause, i.Actions.Select(a => View(a, actionContext)).ToList(), i.Steps)).ToList(),
            Facts = _facts,
            Processes = usage.Where(p => p.CpuPercent >= 0.5 || p.RamMb > 300 || p.GpuPercent > 1).OrderByDescending(p => p.CpuPercent + p.GpuPercent).ThenByDescending(p => p.RamMb).Take(14).ToList(),
            FrameTracking = _frames.Available,
            FrameTrackingError = _frames.Error
        };
    }

    private static ActionView View(ActionCall call, ActionContext context)
    {
        var info = ActionCatalog.Find(call.Id)!;
        return new(call.Id, call.Args ?? [], ActionCatalog.Describe(call, context), info.Risk, info.Reversible, info.NeedsRestart, info.AutoSafe, ActionCatalog.Blocked(call, context));
    }

    public ActionView Preview(ActionCall call)
    {
        lock (_gate) return View(call, Context());
    }

    public async Task<ActionResult> ApplyAsync(ActionCall call, string by)
    {
        if (ActionCatalog.Find(call.Id) is not { } info) return new(false, "Unknown action.");
        await _actions.WaitAsync();
        try
        {
            ActionContext context;
            string title;
            double? fps;
            lock (_gate)
            {
                RefreshFacts();
                if (_current is not null) RefreshConfig();
                context = Context();
                title = ActionCatalog.Describe(call, context);
                fps = Latest.Frames?.AverageFps;
            }
            var result = await Task.Run(() => ActionCatalog.Apply(call, context));
            if (result.Ok)
            {
                History.Add(new ActionRecord
                {
                    ActionId = call.Id, Title = title, Message = result.Message, By = by, Game = context.Game?.Name, FpsBefore = fps,
                    Reversible = info.Reversible && result.Undo is not null, Undo = result.Undo ?? []
                });
                Invalidate();
            }
            return result;
        }
        finally { _actions.Release(); }
    }

    public async Task<ActionResult> RevertAsync(string id)
    {
        await _actions.WaitAsync();
        try
        {
            lock (_gate)
            {
                var record = History.Records.FirstOrDefault(r => r.Id == id);
                if (record?.ActionId == "change_game_setting" && _current?.Running == true) return new(false, "Close the game before undoing a change to its settings.");
            }
            var result = await Task.Run(() => History.Revert(id));
            if (result.Ok) Invalidate();
            return result;
        }
        finally { _actions.Release(); }
    }

    public void SelectGame(string? id)
    {
        GameRef? selected = null;
        if (id is not null && Library.FirstOrDefault(g => g.Id == id) is { } game)
        {
            string? exe = null;
            try { exe = GameLibrary.FindExecutable(game); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Error("Game selection", ex); }
            selected = new GameRef { Name = game.Name, Directory = game.Directory, ExePath = exe, Platform = game.Platform, Engine = GameLibrary.DetectEngine(game.Directory, exe), Profile = GameLibrary.FindProfile(game.Name, exe) };
        }
        lock (_gate)
        {
            _selected = selected;
            _factsAt = _configAt = default;
        }
    }

    public void RescanLibrary()
    {
        var library = GameLibrary.Scan();
        lock (_gate)
        {
            Library = library;
            _detector.SetLibrary(library);
        }
    }

    private ActionContext Context()
    {
        var gpu = _hardware?.GpuByProcess ?? new Dictionary<int, double>();
        return new(_current, _config, _facts, ProcessSampler.Group(_entries, gpu, _current?.ProcessId ?? 0), _entries);
    }

    private void RefreshFacts()
    {
        _facts = SystemInspector.ReadFacts(_gameWindow);
        _factsAt = DateTime.UtcNow;
    }

    private void RefreshConfig()
    {
        _config = GraphicsReader.Read(_current!, _facts);
        _configAt = DateTime.UtcNow;
    }

    private void Invalidate()
    {
        lock (_gate) _factsAt = _configAt = default;
    }

    private static bool SameGame(GameRef? a, GameRef? b) => a?.Name == b?.Name && a?.ProcessId == b?.ProcessId && a?.Directory == b?.Directory;

    public void Dispose()
    {
        _stop.Cancel();
        try { _loop?.Wait(3000); }
        catch (AggregateException) { }
        _frames.Dispose();
        _hardware?.Dispose();
    }
}
