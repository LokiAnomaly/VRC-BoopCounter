using System.IO;
using System.Net.Sockets;
using System.Text.Json;
using BoopCounter.Logic;
using BoopCounter.Models;
using BoopCounter.Net;
using BoopCounter.Storage;

namespace BoopCounter.Desktop;

/// <summary>
/// Owns the config, counters and OSC service. Has no UI types.
/// Call it from one thread (the UI thread): the service's receive loop then resumes there too,
/// so counting and the window never touch the counters at the same time.
/// </summary>
public sealed class AppController : IAsyncDisposable
{
    private readonly JsonFileStore<BoopConfig> _configStore;
    private readonly JsonFileStore<BoopStats> _statsStore;
    private BoopService? _service;
    private CancellationTokenSource? _cts;
    private Task _running = Task.CompletedTask;
    private bool _paused;

    public BoopConfig Config { get; }
    public BoopTracker Tracker { get; }

    /// <summary>Why OSC is not running, or null while it is.</summary>
    public string? Error { get; private set; }

    public bool Paused => _paused;
    public DateTimeOffset? LastOscReceived => _service?.LastOscReceived;

    public event Action<string>? Logged;
    public event Action? Failed;

    /// <summary>
    /// Throws if either file exists but cannot be read, so that a damaged file is never
    /// overwritten with defaults.
    /// </summary>
    public AppController(string configPath, string statsPath)
    {
        _configStore = new(configPath);
        _statsStore = new(statsPath);
        Config = Read(_configStore, configPath);
        Tracker = new BoopTracker(Read(_statsStore, statsPath), Config);
        _statsStore.Save(Tracker.Stats);
    }

    private static T Read<T>(JsonFileStore<T> store, string path) where T : class, new()
    {
        try { return store.Load(); }
        catch (JsonException e) { throw new InvalidDataException($"{path} is damaged: {e.Message}", e); }
    }

    public async Task StartAsync()
    {
        await StopAsync();
        Error = null;
        var problems = Config.Validate();
        if (problems.Count > 0) { Fail(string.Join(" ", problems)); return; }
        try
        {
            _service = new BoopService(Config, Tracker, _statsStore, Log);
        }
        catch (SocketException e)
        {
            Fail(e.SocketErrorCode == SocketError.AddressAlreadyInUse
                ? $"Port {Config.ReceivePort} is already in use. Close other Boop Counter or OSC tools, then try again."
                : $"Could not listen on {Config.ReceiveAddress}:{Config.ReceivePort}. {e.Message}");
            return;
        }
        if (_paused) _service.SetPaused(true);
        _cts = new CancellationTokenSource();
        _running = WatchAsync(_service, _cts.Token);
    }

    private async Task WatchAsync(BoopService service, CancellationToken ct)
    {
        try { await service.RunAsync(ct); }
        catch (Exception e) when (!ct.IsCancellationRequested) { Fail("Counting stopped: " + e.Message); }
    }

    private async Task StopAsync()
    {
        _cts?.Cancel();
        await _running;
        if (_service != null) await _service.DisposeAsync();
        _service = null;
        _cts?.Dispose();
        _cts = null;
        _running = Task.CompletedTask;
    }

    public void SetPaused(bool paused)
    {
        _paused = paused;
        try { _service?.SetPaused(paused); }
        catch (SocketException e) { Log("Could not reach VRChat: " + e.Message); }
    }

    /// <summary>Validates, applies and saves settings. Network changes take effect immediately.</summary>
    public async Task<IReadOnlyList<string>> ApplyAsync(BoopConfig incoming)
    {
        var errors = incoming.Validate();
        if (errors.Count > 0) return errors;

        bool restart = Config.NeedsRestartFor(incoming) || _service == null || Error != null;
        Config.CopyFrom(incoming);
        _configStore.Save(Config);
        RollOverIfNeeded(); // the reset hour may have changed
        Log("Settings saved");
        if (restart) await StartAsync();
        return errors;
    }

    public void RollOverIfNeeded()
    {
        if (Tracker.RollOverIfNeeded()) _statsStore.Save(Tracker.Stats);
    }

    private void Log(string message) => Logged?.Invoke(message);

    private void Fail(string message)
    {
        Error = message;
        Log(message);
        Failed?.Invoke();
    }

    public async ValueTask DisposeAsync() => await StopAsync();
}
