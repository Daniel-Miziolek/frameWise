using System.Diagnostics;
using System.Text.Json;
using System.Windows.Threading;
using FrameWise.Ai;
using FrameWise.Core;
using FrameWise.Monitoring;
using FrameWise.Optimization;
using Microsoft.Web.WebView2.Core;

namespace FrameWise;

public sealed class Bridge : IDisposable
{
    private readonly Engine _engine;
    private readonly CoreWebView2 _view;
    private readonly Dispatcher _dispatcher;
    private readonly AiSettings _settings = AiSettings.Load();
    private readonly OptimizationAgent _agent;
    private readonly string _origin;
    private bool _ready;
    private bool _disposed;

    public Bridge(Engine engine, CoreWebView2 view, Dispatcher dispatcher, string origin)
    {
        _engine = engine;
        _view = view;
        _dispatcher = dispatcher;
        _origin = origin;
        _agent = new OptimizationAgent(engine, _settings, Emit);
        _view.WebMessageReceived += OnMessage;
        _engine.Updated += snapshot => Emit("tick", snapshot);
        _engine.Ready += () =>
        {
            _ready = true;
            Emit("ready", Initial());
        };
    }

    private object Initial() => new { ready = _ready, specs = _engine.Specs, library = _engine.Library, history = _engine.History.Records, settings = Settings(), elevated = SystemInspector.IsElevated() };

    private object Settings() => new { _settings.Model, models = AiSettings.Models, _settings.AutoApproveSafe, hasKey = _settings.ProtectedKey is not null, hasEnvironment = HasEnvironmentCredentials() };

    private static bool HasEnvironmentCredentials() =>
        new[] { "ANTHROPIC_API_KEY", "ANTHROPIC_AUTH_TOKEN", "ANTHROPIC_PROFILE" }.Any(n => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(n)))
        || Directory.Exists(Path.Combine(Paths.UserProfile, ".config", "anthropic", "credentials"))
        || Directory.Exists(Path.Combine(Paths.Roaming, "Anthropic", "credentials"));

    private async void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (!e.Source.StartsWith(_origin, StringComparison.Ordinal)) return;
        var id = 0;
        try
        {
            using var json = JsonDocument.Parse(e.WebMessageAsJson);
            var root = json.RootElement;
            id = root.GetProperty("id").GetInt32();
            var args = root.TryGetProperty("args", out var value) ? value.Clone() : default;
            var data = await Handle(root.GetProperty("cmd").GetString() ?? "", args);
            Post(new { type = "reply", id, ok = true, data });
        }
        catch (Exception ex)
        {
            Log.Error("Interface command", ex);
            Post(new { type = "reply", id, ok = false, error = Paths.Redact(ex.Message) });
        }
    }

    private async Task<object?> Handle(string command, JsonElement args)
    {
        string? Text(string name) => args.ValueKind == JsonValueKind.Object && args.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        bool Flag(string name) => args.ValueKind == JsonValueKind.Object && args.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
        switch (command)
        {
            case "init": return Initial();
            case "selectGame":
                await Task.Run(() => _engine.SelectGame(Text("id")));
                return null;
            case "rescan":
                await Task.Run(_engine.RescanLibrary);
                return _engine.Library;
            case "apply":
                var parameters = args.TryGetProperty("args", out var raw) ? raw.Deserialize<Dictionary<string, string>>(Json.Options) : null;
                var applied = await _engine.ApplyAsync(new ActionCall(Text("id") ?? "", parameters), "user");
                return new { applied.Ok, applied.Message, history = _engine.History.Records };
            case "revert":
                var reverted = await _engine.RevertAsync(Text("id") ?? "");
                return new { reverted.Ok, reverted.Message, history = _engine.History.Records };
            case "history": return _engine.History.Records;
            case "agent.run":
                if (Text("prompt") is { Length: > 0 } prompt) _ = Task.Run(() => _agent.RunAsync(prompt.Length > 4000 ? prompt[..4000] : prompt));
                return null;
            case "agent.approve":
                _agent.Resolve(Text("id") ?? "", Flag("approved"));
                return null;
            case "agent.stop":
                _agent.Stop();
                return null;
            case "agent.reset":
                _agent.Reset();
                return null;
            case "settings":
                if (Text("model") is { } model && AiSettings.Models.Contains(model)) _settings.Model = model;
                if (args.TryGetProperty("autoApproveSafe", out _)) _settings.AutoApproveSafe = Flag("autoApproveSafe");
                if (Text("key") is { } key) _settings.SetKey(key);
                _settings.Save();
                return Settings();
            case "elevate": return Elevate();
            case "installSensorDriver":
                Process.Start(new ProcessStartInfo("cmd.exe", "/k winget install --id namazso.PawnIO --exact --source winget") { UseShellExecute = true })?.Dispose();
                return null;
            case "openConsole":
                Process.Start(new ProcessStartInfo("https://platform.claude.com/settings/keys") { UseShellExecute = true })?.Dispose();
                return null;
            default: throw new InvalidOperationException("Unknown command.");
        }
    }

    private static bool Elevate()
    {
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--restarted") { UseShellExecute = true, Verb = "runas" })?.Dispose();
            System.Windows.Application.Current.Dispatcher.BeginInvoke(() => System.Windows.Application.Current.Shutdown());
            return true;
        }
        catch (System.ComponentModel.Win32Exception) { return false; }
    }

    private void Emit(string name, object data) => Post(new { type = "event", name, data });

    private void Post(object message)
    {
        if (_disposed) return;
        var json = JsonSerializer.Serialize(message, Json.Options);
        _dispatcher.BeginInvoke(() =>
        {
            if (!_disposed) _view.PostWebMessageAsJson(json);
        });
    }

    public void Dispose()
    {
        _disposed = true;
        _agent.Stop();
    }
}
