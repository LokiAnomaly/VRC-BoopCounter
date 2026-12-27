using System.IO;
using System.Net.Sockets;
using System.Text.Json;
using BoopCounter.Logic;
using BoopCounter.Models;
using BoopCounter.Net;
using BoopCounter.Storage;

namespace BoopCounter.Desktop;

public enum ReceiverState { Unknown, Available, Missing }

public sealed record AvatarStatus(string Name, ReceiverState Receiver, string Detail);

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
    private readonly AvatarState _avatar = new();
    private readonly ComboTracker _combo = new(); // kept when the service restarts
    private readonly OverlayAlerts _alerts = new();
    private OverlayClient? _xsOverlay;
    private OverlayClient? _ovrToolkit;
    private readonly string _oscRoot;
    private (string? Id, long ReadAt, AvatarOscConfig? Config) _avatarFile;

    public BoopConfig Config { get; }
    public BoopTracker Tracker { get; }

    /// <summary>Why OSC is not running, or null while it is.</summary>
    public string? Error { get; private set; }

    public bool Paused => _paused;
    /// <summary>True once <see cref="StartAsync"/> has been called.</summary>
    public bool Started { get; private set; }
    public DateTimeOffset? LastOscReceived => _service?.LastOscReceived;

    public event Action<string>? Logged;
    public event Action? Failed;

    /// <summary>
    /// Throws if either file exists but cannot be read, so that a damaged file is never
    /// overwritten with defaults.
    /// </summary>
    public AppController(string configPath, string statsPath, string? oscRoot = null)
    {
        _oscRoot = oscRoot ?? AvatarOscConfig.DefaultRoot;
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
        Started = true;
        await StopAsync();
        Error = null;
        var problems = Config.Validate();
        if (problems.Count > 0) { Fail(string.Join(" ", problems)); return; }
        try
        {
            _service = new BoopService(Config, Tracker, _statsStore, Log, _avatar, _combo, _alerts,
                Notify);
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

    /// <summary>Puts the current counts in the chatbox. False if that was not possible.</summary>
    public bool SendCurrent()
    {
        if (_service == null || Error != null) return false;
        try { _service.SendCurrent(); }
        catch (SocketException e) { Log("Could not reach VRChat: " + e.Message); return false; }
        Log("Sent the current count to the chatbox");
        return true;
    }

    private OverlayClient XsOverlay => _xsOverlay ??= new OverlayClient("XSOverlay", Overlays.XsOverlayAddress,
        note => Overlays.XsOverlay(note, Config.XsOverlaySound), Log);

    private OverlayClient OvrToolkit => _ovrToolkit ??= new OverlayClient("OVR Toolkit", Overlays.OvrToolkitAddress,
        note => Overlays.OvrToolkit(note, Config.OvrToolkitWrist), Log);

    private void Notify(OverlayNotification note)
    {
        if (Config.XsOverlayEnabled) _ = XsOverlay.Send(note);
        if (Config.OvrToolkitEnabled) _ = OvrToolkit.Send(note);
    }

    private const string TestText = "This is a test from Boop Counter.";

    /// <summary>False if XSOverlay could not be reached.</summary>
    public Task<bool> TestXsOverlayAsync(bool sound) =>
        TestAsync("XSOverlay", Overlays.XsOverlayAddress, note => Overlays.XsOverlay(note, sound));

    /// <summary>False if OVR Toolkit could not be reached.</summary>
    public Task<bool> TestOvrToolkitAsync(bool wrist) =>
        TestAsync("OVR Toolkit", Overlays.OvrToolkitAddress, note => Overlays.OvrToolkit(note, wrist));

    // A client of its own, so that the test uses the choices on screen, saved or not.
    private async Task<bool> TestAsync(string name, string address, Func<OverlayNotification, IEnumerable<byte[]>> encode)
    {
        await using var client = new OverlayClient(name, address, encode, Log);
        return await client.Send(new OverlayNotification("Boop!", TestText));
    }

    public void ResetToday() => Change(Tracker.ResetToday(), "Today's count was reset");

    public void UndoReset() => Change(Tracker.UndoReset(), "The reset was undone");

    private void Change(bool changed, string message)
    {
        if (!changed) return;
        _statsStore.Save(Tracker.Stats);
        Log(message);
    }

    public AvatarStatus GetAvatarStatus()
    {
        var id = _avatar.Id;
        var parameter = Config.BoopParameter;
        var received = _avatar.ReceivedParameter == parameter;

        // VRChat may write the file shortly after announcing the avatar, so look again now and then.
        if (id != _avatarFile.Id || Environment.TickCount64 - _avatarFile.ReadAt > 2000)
            _avatarFile = (id, Environment.TickCount64, id == null ? null : AvatarOscConfig.Find(_oscRoot, id));
        var file = _avatarFile.Config;

        var name = id == null ? "Not reported yet"
            : file is { Name.Length: > 0 } ? file.Name : id;

        if (received) return new(name, ReceiverState.Available, $"{parameter} is being received.");
        if (id == null)
            return new(name, ReceiverState.Unknown, "Switch or reload your avatar in VRChat to check it.");
        if (file == null)
            return new(name, ReceiverState.Unknown,
                $"VRChat has no OSC file for this avatar on this PC, so {parameter} can't be checked yet.");
        if (file.Sends(parameter)) return new(name, ReceiverState.Available, $"{parameter} is available.");

        var others = file.BoopLikeParameters();
        var hint = others.Count > 0 ? $" Similar on this avatar: {string.Join(", ", others)} (change it in Settings)." : "";
        return new(name, ReceiverState.Missing, $"This avatar does not send {parameter}.{hint}");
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

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
        if (_xsOverlay != null) await _xsOverlay.DisposeAsync();
        if (_ovrToolkit != null) await _ovrToolkit.DisposeAsync();
    }
}
