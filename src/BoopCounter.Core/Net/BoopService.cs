using System.Net;
using System.Net.Sockets;
using BoopCounter.Logic;
using BoopCounter.Models;
using BoopCounter.Osc;
using BoopCounter.Storage;

namespace BoopCounter.Net;

/// <summary>Listens for the avatar's boop parameter over OSC, updates counters, and writes the chatbox.</summary>
public sealed class BoopService : IAsyncDisposable
{
    private readonly BoopConfig _config;
    private readonly BoopTracker _tracker;
    private readonly JsonFileStore<BoopStats> _statsStore;
    private readonly Action<string> _log;
    private readonly UdpClient _receiver;
    private readonly UdpClient _sender = new();
    private readonly IPEndPoint _sendTo;
    private readonly AvatarState _avatar;
    private readonly ComboTracker _combo;
    private readonly OverlayAlerts _alerts;
    private readonly Action<OverlayNotification>? _notify;
    private bool _wasBooped;
    private volatile bool _paused;
    private long _lastOscTicks;

    private string BoopAddress => "/avatar/parameters/" + _config.BoopParameter;

    /// <summary>When paused, boops are still counted but nothing is written to the chatbox.</summary>
    public bool Paused => _paused;

    /// <summary>Time the last OSC packet of any kind arrived, or null if none yet.</summary>
    public DateTimeOffset? LastOscReceived =>
        Interlocked.Read(ref _lastOscTicks) is var t and > 0 ? new DateTimeOffset(t, TimeSpan.Zero) : null;

    public void SetPaused(bool paused)
    {
        _paused = paused;
        if (paused) { _hideTimer?.Cancel(); SendChat(string.Empty); }
        _log(paused ? "Chatbox messages paused" : "Chatbox messages resumed");
    }
    private CancellationTokenSource? _hideTimer;

    public BoopService(BoopConfig config, BoopTracker tracker, JsonFileStore<BoopStats> statsStore, Action<string>? log = null,
                       AvatarState? avatar = null, ComboTracker? combo = null,
                       OverlayAlerts? alerts = null, Action<OverlayNotification>? notify = null)
    {
        _alerts = alerts ?? new OverlayAlerts();
        _notify = notify;
        _combo = combo ?? new ComboTracker();
        _avatar = avatar ?? new AvatarState();
        _config = config;
        _tracker = tracker;
        _statsStore = statsStore;
        _log = log ?? (_ => { });
        _sendTo = new IPEndPoint(IPAddress.Parse(config.SendAddress), config.SendPort);
        _receiver = new UdpClient(new IPEndPoint(IPAddress.Parse(config.ReceiveAddress), config.ReceivePort));
    }

    public async Task RunAsync(CancellationToken ct)
    {
        _log($"Listening on {_config.ReceiveAddress}:{_config.ReceivePort}, sending to {_config.SendAddress}:{_config.SendPort}");
        while (!ct.IsCancellationRequested)
        {
            UdpReceiveResult result;
            try { result = await _receiver.ReceiveAsync(ct); }
            catch (OperationCanceledException) { break; }

            Interlocked.Exchange(ref _lastOscTicks, DateTimeOffset.UtcNow.UtcTicks);
            foreach (var msg in OscCodec.Decode(result.Buffer)) Handle(msg);
        }
    }

    /// <summary>Counts only the false-to-true edge, so holding a contact does not count repeatedly.</summary>
    public void Handle(OscMessage msg)
    {
        if (msg.Address == "/avatar/change" && msg.Arguments.Count > 0 && msg.Arguments[0] is string id)
        {
            _avatar.Id = id;
            _avatar.ReceivedParameter = null;
            _wasBooped = false;
            _log("Avatar changed");
            return;
        }
        if (msg.Address != BoopAddress || msg.Arguments.Count == 0 || msg.Arguments[0] is not bool booped) return;
        _avatar.ReceivedParameter = _config.BoopParameter;

        bool rising = booped && !_wasBooped;
        _wasBooped = booped;
        if (!rising) return;

        var stats = _tracker.Register();
        var comboState = _combo.Register(_config);
        int comboCount = comboState?.Count ?? 0;
        _statsStore.Save(stats);
        _log($"Boop! today={stats.DailyBoops} total={stats.LifetimeBoops}");
        // Before the pause check: pausing the chat does not concern what only the wearer sees.
        if (_alerts.ForBoop(_config, stats, comboCount) is { } alert) _notify?.Invoke(alert);
        if (_paused) return;
        SendCurrent();
    }

    /// <summary>Writes the current counts to the chatbox. Also used on request, even while paused.</summary>
    public void SendCurrent()
    {
        _tracker.RollOverIfNeeded();
        int comboCount = _combo.GetActiveCombo(_config)?.Count ?? 0;
        SendChat(ChatboxFormatter.Format(_tracker.Stats, _config.ShowSpecialNumberMessages, _config.SpecialNumbers,
            _config.ChatboxTemplate,
            _config.ShowComboMessages
                ? ChatboxFormatter.ComboLine(comboCount, _config.ComboMessages)
                : null));
        ScheduleHide();
    }

    private void SendChat(string text) =>
        Send(OscMessage.Create("/chatbox/input", text, true, false));

    private void Send(OscMessage m)
    {
        var bytes = OscCodec.Encode(m);
        _sender.Send(bytes, bytes.Length, _sendTo);
    }

    private void ScheduleHide()
    {
        _hideTimer?.Cancel();
        _hideTimer = new CancellationTokenSource();
        var token = _hideTimer.Token;
        var delay = TimeSpan.FromSeconds(Math.Max(1, _config.SecondsToHideTheMessageBoxIn));
        _ = Task.Delay(delay, token).ContinueWith(t =>
        {
            if (!t.IsCanceled) SendChat(string.Empty);
        }, TaskScheduler.Default);
    }

    public ValueTask DisposeAsync()
    {
        _hideTimer?.Cancel();
        _receiver.Dispose();
        _sender.Dispose();
        return ValueTask.CompletedTask;
    }
}
