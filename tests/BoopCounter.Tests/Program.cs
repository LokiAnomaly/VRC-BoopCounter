using System.Net;
using System.Net.Sockets;
using BoopCounter.Logic;
using BoopCounter.Models;
using BoopCounter.Net;
using BoopCounter.Osc;
using BoopCounter.Storage;
using BoopCounter.Desktop;

// Dependency-free test runner (NuGet is unavailable in some environments). Exit code 1 on any failure.
int passed = 0, failed = 0;
void Test(string name, Action body) => TestAsync(name, () => { body(); return Task.CompletedTask; }).GetAwaiter().GetResult();
async Task TestAsync(string name, Func<Task> body)
{
    try { await body(); passed++; Console.WriteLine($"PASS  {name}"); }
    catch (Exception e) { failed++; Console.WriteLine($"FAIL  {name}: {e.Message}"); }
}
void Eq<T>(T expected, T actual, string what = "") { if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new Exception($"{what} expected <{expected}> but was <{actual}>"); }
void True(bool cond, string what) { if (!cond) throw new Exception(what); }

string Fx(string name)
{
    var path = Path.Combine(AppContext.BaseDirectory, "fixtures", name);
    if (!File.Exists(path)) throw new FileNotFoundException(path);
    return path;
}
var utc = TimeZoneInfo.Utc;
BoopTracker Tracker(BoopStats s, DateTimeOffset now, int resetHour = 0) =>
    new(s, new BoopConfig { ResetDailyBoopsAt = resetHour }, new FakeTime(now), utc);

// ---- OSC ----
Test("OSC encodes bool exactly per spec", () =>
{
    var bytes = OscCodec.Encode(OscMessage.Create("/a", true));
    Eq("/a\0\0,T\0\0", System.Text.Encoding.ASCII.GetString(bytes), "bytes");
});
Test("OSC round-trips all supported types", () =>
{
    var m = OscCodec.Decode(OscCodec.Encode(OscMessage.Create("/chatbox/input", "héllo", 7, 1.5f, true, false)))[0];
    Eq("/chatbox/input", m.Address);
    Eq("héllo", (string)m.Arguments[0]); Eq(7, (int)m.Arguments[1]); Eq(1.5f, (float)m.Arguments[2]);
    Eq(true, (bool)m.Arguments[3]); Eq(false, (bool)m.Arguments[4]);
});
Test("OSC decodes bundles", () =>
{
    var inner = OscCodec.Encode(OscMessage.Create("/x", 1));
    var b = new List<byte>(System.Text.Encoding.ASCII.GetBytes("#bundle\0")); b.AddRange(new byte[8]);
    b.AddRange(new byte[] { 0, 0, 0, (byte)inner.Length }); b.AddRange(inner);
    Eq(1, OscCodec.Decode(b.ToArray()).Count, "count");
});
Test("OSC ignores garbage", () => Eq(0, OscCodec.Decode(new byte[] { 1, 2, 3 }).Count, "count"));

// ---- Real user files ----
Test("Loads existing boop_config.json (v2)", () =>
{
    var c = new JsonFileStore<BoopConfig>(Fx("boop_config.json")).Load();
    Eq(9002, c.ReceivePort); Eq(9000, c.SendPort); Eq("127.0.0.1", c.SendAddress);
    Eq(true, c.ShowSpecialNumberMessages); Eq(4, c.SecondsToHideTheMessageBoxIn); Eq("OSCBoop", c.BoopParameter);
});
Test("Loads existing boops.json and saves it back with identical keys", () =>
{
    var store = new JsonFileStore<BoopStats>(Fx("boops.json"));
    var s = store.Load();
    Eq(57422L, s.LifetimeBoops); Eq(75L, s.DailyBoops); Eq(1128L, s.DailyBoopWatermark); Eq(1797103359L, s.LastResetTime);
    var tmp = Path.Combine(Path.GetTempPath(), $"boops-{Guid.NewGuid():N}.json");
    new JsonFileStore<BoopStats>(tmp).Save(s);
    var text = File.ReadAllText(tmp); File.Delete(tmp);
    foreach (var key in new[] { "version", "lifetime_boops", "daily_boops", "daily_boop_watermark", "yesterdays_daily_boops", "last_reset_time" })
        True(text.Contains($"\"{key}\""), $"missing key {key}");
});
Test("Missing file yields defaults", () => Eq(2, new JsonFileStore<BoopConfig>("does-not-exist.json").Load().Version));

// ---- Tracker ----
Test("Register increments and tracks watermark", () =>
{
    var now = new DateTimeOffset(2026, 12, 13, 10, 0, 0, TimeSpan.Zero);
    var s = new BoopStats { DailyBoops = 5, DailyBoopWatermark = 6, LastResetTime = new DateTimeOffset(2026, 12, 13, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds() };
    var t = Tracker(s, now);
    t.Register(); t.Register();
    Eq(7L, s.DailyBoops); Eq(7L, s.DailyBoopWatermark); Eq(2L, s.LifetimeBoops);
});
Test("Rollover moves today into yesterday", () =>
{
    var s = new BoopStats { DailyBoops = 40, LastResetTime = new DateTimeOffset(2026, 12, 12, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds() };
    Tracker(s, new DateTimeOffset(2026, 12, 13, 0, 0, 1, TimeSpan.Zero));
    Eq(0L, s.DailyBoops); Eq(40L, s.YesterdaysDailyBoops);
});
Test("Gap of several days zeroes yesterday", () =>
{
    var s = new BoopStats { DailyBoops = 40, LastResetTime = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds() };
    Tracker(s, new DateTimeOffset(2026, 12, 13, 9, 0, 0, TimeSpan.Zero));
    Eq(0L, s.DailyBoops); Eq(0L, s.YesterdaysDailyBoops);
});
Test("No rollover before custom reset hour", () =>
{
    var s = new BoopStats { DailyBoops = 9, LastResetTime = new DateTimeOffset(2026, 12, 12, 4, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds() };
    Tracker(s, new DateTimeOffset(2026, 12, 13, 3, 59, 0, TimeSpan.Zero), resetHour: 4);
    Eq(9L, s.DailyBoops);
    Tracker(s, new DateTimeOffset(2026, 12, 13, 4, 0, 0, TimeSpan.Zero), resetHour: 4);
    Eq(0L, s.DailyBoops); Eq(9L, s.YesterdaysDailyBoops);
});
Test("User's real stats roll over cleanly", () =>
{
    var s = new JsonFileStore<BoopStats>(Fx("boops.json")).Load();
    Tracker(s, new DateTimeOffset(2026, 12, 13, 8, 0, 0, TimeSpan.Zero));
    Eq(0L, s.DailyBoops); Eq(75L, s.YesterdaysDailyBoops); Eq(57422L, s.LifetimeBoops);
});

// ---- Formatter ----
Test("Chatbox text and special numbers", () =>
{
    Eq("Today: 3\nTotal Boops: 100", ChatboxFormatter.Format(new BoopStats { DailyBoops = 3, LifetimeBoops = 100 }, true));
    True(ChatboxFormatter.Format(new BoopStats { DailyBoops = 69, LifetimeBoops = 1 }, true).Contains("Nice"), "69");
    True(!ChatboxFormatter.Format(new BoopStats { DailyBoops = 69, LifetimeBoops = 1 }, false).Contains("Nice"), "disabled");
    Eq("Blaze it!", ChatboxFormatter.SpecialNote(420)!); Eq("Boop!", ChatboxFormatter.SpecialNote(1621)!);
});

Test("Custom special numbers: suffix match, first wins, today before total", () =>
{
    var rules = new List<SpecialNumber> { new() { Ending = "7", Message = "Seven" }, new() { Ending = "000", Message = "Grand" } };
    Eq("Seven", ChatboxFormatter.SpecialNote(17, rules)!);
    Eq("Grand", ChatboxFormatter.SpecialNote(5000, rules)!);
    Eq<string?>(null, ChatboxFormatter.SpecialNote(0, rules), "zero");
    Eq<string?>(null, ChatboxFormatter.SpecialNote(420, rules), "defaults replaced");
    True(ChatboxFormatter.Format(new BoopStats { DailyBoops = 7, LifetimeBoops = 1000 }, true, rules).EndsWith("Seven"), "today first");
});
Test("Special numbers: validation, persistence, older files get the defaults", () =>
{
    var bad = new BoopConfig { SpecialNumbers = new() { new() { Ending = "4a", Message = "x" }, new() { Ending = "5", Message = " " }, new() { Ending = "5", Message = "y" } } };
    Eq(3, bad.Validate().Count, "errors");
    var store = new JsonFileStore<BoopConfig>(Path.Combine(Path.GetTempPath(), $"cfg-{Guid.NewGuid():N}.json"));
    store.Save(new BoopConfig { SpecialNumbers = new() { new() { Ending = "123", Message = "Go" } } });
    var loaded = store.Load().Clone();
    Eq(1, loaded.SpecialNumbers.Count, "replaced, not appended"); Eq("Go", loaded.SpecialNumbers[0].Message);
    store.Save(new BoopConfig { SpecialNumbers = new() });
    Eq(0, store.Load().SpecialNumbers.Count, "empty list stays empty");
    Eq(3, new JsonFileStore<BoopConfig>(Fx("boop_config.json")).Load().SpecialNumbers.Count, "older file");
});

Test("Reset today and undo, keeping boops counted in between", () =>
{
    var now = new DateTimeOffset(2026, 12, 13, 10, 0, 0, TimeSpan.Zero);
    var s = new BoopStats { DailyBoops = 10, DailyBoopWatermark = 10, LifetimeBoops = 50, LastResetTime = new DateTimeOffset(2026, 12, 13, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds() };
    var t = Tracker(s, now);
    True(t.ResetToday(), "reset"); Eq(0L, s.DailyBoops); Eq(50L, s.LifetimeBoops); Eq(10L, s.DailyBoopWatermark);
    t.Register(); True(t.ResetToday(), "second reset"); t.Register();
    True(t.UndoReset(), "undo"); Eq(12L, s.DailyBoops); Eq(12L, s.DailyBoopWatermark); True(!t.CanUndoReset, "used up");
    t.ResetToday();
    Tracker(s, now.AddDays(1));
    Eq<long?>(null, s.DailyResetUndo, "a new day clears undo");
});
await TestAsync("App: send now, reset survives restart, avatar name and receiver", async () =>
{
    var dir = Directory.CreateTempSubdirectory().FullName;
    var cfgPath = Path.Combine(dir, "boop_config.json");
    var statsPath = Path.Combine(dir, "boops.json");
    var osc = Path.Combine(dir, "OSC");
    var avatars = Directory.CreateDirectory(Path.Combine(osc, "usr_1", "Avatars")).FullName;
    string Param(string name) => $"{{\"name\":\"{name}\",\"output\":{{\"address\":\"/avatar/parameters/{name}\",\"type\":\"Bool\"}}}}";
    void Avatar(string id, string name, string parameter) => File.WriteAllText(Path.Combine(avatars, id + ".json"),
        $"{{\"id\":\"{id}\",\"name\":\"{name}\",\"parameters\":[{Param(parameter)}]}}", new System.Text.UTF8Encoding(true));
    Avatar("avtr_a", "Fox", "OSCBoop"); Avatar("avtr_b", "Cat", "NoseBoop");

    new JsonFileStore<BoopConfig>(cfgPath).Save(new BoopConfig { ReceivePort = 19142, SendPort = 19140 });
    using var vrchat = new UdpClient(new IPEndPoint(IPAddress.Loopback, 19140));
    await using var app = new AppController(cfgPath, statsPath, osc);
    await app.StartAsync();
    using var udp = new UdpClient();
    async Task Send(string address, object value)
    {
        var b = OscCodec.Encode(OscMessage.Create(address, value));
        udp.Send(b, b.Length, new IPEndPoint(IPAddress.Loopback, 19142));
        await Task.Delay(300);
    }

    Eq(ReceiverState.Unknown, app.GetAvatarStatus().Receiver, "nothing yet");
    await Send("/avatar/change", "avtr_a");
    Eq("Fox", app.GetAvatarStatus().Name); Eq(ReceiverState.Available, app.GetAvatarStatus().Receiver);
    await Send("/avatar/change", "avtr_b");
    Eq(ReceiverState.Missing, app.GetAvatarStatus().Receiver);
    True(app.GetAvatarStatus().Detail.Contains("NoseBoop"), "suggestion");
    await Send("/avatar/change", "../../x");
    Eq(ReceiverState.Unknown, app.GetAvatarStatus().Receiver, "odd id");
    await Send("/avatar/parameters/OSCBoop", true);
    Eq(ReceiverState.Available, app.GetAvatarStatus().Receiver, "received");
    await vrchat.ReceiveAsync(); // the boop's own chat message

    app.SetPaused(true); await vrchat.ReceiveAsync(); // pause clears the chatbox
    True(app.SendCurrent(), "sent");
    var chat = OscCodec.Decode((await vrchat.ReceiveAsync()).Buffer)[0];
    Eq("Today: 1\nTotal Boops: 1", (string)chat.Arguments[0]);

    app.ResetToday();
    Eq<long?>(1, new JsonFileStore<BoopStats>(statsPath).Load().DailyResetUndo, "saved");
    app.UndoReset(); Eq(1L, app.Tracker.Stats.DailyBoops);
    True(!File.ReadAllText(statsPath).Contains("daily_reset_undo"), "key removed");
});

Test("History records finished days, including reset boops", () =>
{
    var day = new DateTimeOffset(2026, 12, 13, 10, 0, 0, TimeSpan.Zero);
    var s = new BoopStats { DailyBoops = 5, LastResetTime = new DateTimeOffset(2026, 12, 13, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds() };
    var t = Tracker(s, day);
    t.ResetToday(); t.Register();
    Eq(6L, t.RecentDays(30)[^1].Boops, "today so far");
    var later = Tracker(s, day.AddDays(3));
    Eq(6L, s.History!["2026-12-13"]);
    var days = later.RecentDays(4);
    Eq(new DateOnly(2026, 12, 13), days[0].Date); Eq(6L, days[0].Boops); Eq(0L, days[3].Boops);
    var path = Path.Combine(Path.GetTempPath(), $"boops-{Guid.NewGuid():N}.json");
    new JsonFileStore<BoopStats>(path).Save(s);
    Eq(6L, new JsonFileStore<BoopStats>(path).Load().History!["2026-12-13"], "persisted");
});
Test("Custom chatbox text, length limit and older files", () =>
{
    var s = new BoopStats { DailyBoops = 3, LifetimeBoops = 100, YesterdaysDailyBoops = 4, DailyBoopWatermark = 9 };
    Eq("3/100/4/9", ChatboxFormatter.Format(s, false, null, "{today}/{total}/{yesterday}/{best}"));
    Eq(144, ChatboxFormatter.Format(new BoopStats { DailyBoops = 69 }, true, null, new string('x', 144)).Length);
    Eq(1, new BoopConfig { ChatboxTemplate = " " }.Validate().Count, "empty");
    var old = new JsonFileStore<BoopConfig>(Fx("boop_config.json")).Load();
    Eq(BoopConfig.DefaultChatboxTemplate, old.ChatboxTemplate); True(old.Clone().MinimizeToTray, "default on");
});

// ---- End-to-end over real UDP ----
await TestAsync("Loopback: boop edge -> counted once -> chatbox sent -> hidden after delay", async () =>
{
    var cfg = new BoopConfig { ReceivePort = 19102, SendPort = 19100, SecondsToHideTheMessageBoxIn = 1 };
    var statsPath = Path.Combine(Path.GetTempPath(), $"boops-{Guid.NewGuid():N}.json");
    var store = new JsonFileStore<BoopStats>(statsPath);
    var tracker = new BoopTracker(new BoopStats { LastResetTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds() }, cfg, zone: utc);
    using var vrchat = new UdpClient(new IPEndPoint(IPAddress.Loopback, cfg.SendPort));
    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
    await using var service = new BoopService(cfg, tracker, store);
    var run = service.RunAsync(cts.Token);

    using var avatar = new UdpClient();
    void Param(bool v) { var b = OscCodec.Encode(OscMessage.Create("/avatar/parameters/OSCBoop", v)); avatar.Send(b, b.Length, new IPEndPoint(IPAddress.Loopback, cfg.ReceivePort)); }
    async Task<OscMessage> Next() => OscCodec.Decode((await vrchat.ReceiveAsync(cts.Token)).Buffer)[0];

    Param(true); Param(true); // held contact: second must not count
    var chat = await Next();
    Eq("/chatbox/input", chat.Address); Eq("Today: 1\nTotal Boops: 1", (string)chat.Arguments[0]);
    Param(false); Param(true);
    Eq("Today: 2\nTotal Boops: 2", (string)(await Next()).Arguments[0]);
    Eq("", (string)(await Next()).Arguments[0], "hide message");
    Eq(2L, store.Load().LifetimeBoops, "persisted");
    cts.Cancel(); await run; File.Delete(statsPath);
});

// ---- Config validation ----
Test("Config validation catches bad values", () =>
{
    Eq(0, new BoopConfig().Validate().Count, "defaults valid");
    var bad = new BoopConfig { ReceiveAddress = "nope", SendPort = 70000, ResetDailyBoopsAt = 24, SecondsToHideTheMessageBoxIn = 0, BoopParameter = "a/b" };
    Eq(5, bad.Validate().Count, "errors");
});

// ---- Pause over real sockets ----
await TestAsync("Pause: counts continue, chatbox silent, resume restores", async () =>
{
    var cfg = new BoopConfig { ReceivePort = 19112, SendPort = 19110, SecondsToHideTheMessageBoxIn = 30 };
    var store = new JsonFileStore<BoopStats>(Path.Combine(Path.GetTempPath(), $"boops-{Guid.NewGuid():N}.json"));
    var tracker = new BoopTracker(new BoopStats { LastResetTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds() }, cfg, zone: utc);
    using var vrchat = new UdpClient(new IPEndPoint(IPAddress.Loopback, cfg.SendPort));
    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
    await using var service = new BoopService(cfg, tracker, store);
    var run = service.RunAsync(cts.Token);
    using var avatar = new UdpClient();
    void Param(bool v) { var b = OscCodec.Encode(OscMessage.Create("/avatar/parameters/OSCBoop", v)); avatar.Send(b, b.Length, new IPEndPoint(IPAddress.Loopback, cfg.ReceivePort)); }
    async Task<string?> Next(int ms) { using var c = CancellationTokenSource.CreateLinkedTokenSource(cts.Token); c.CancelAfter(ms);
        try { return (string)OscCodec.Decode((await vrchat.ReceiveAsync(c.Token)).Buffer)[0].Arguments[0]; } catch (OperationCanceledException) { return null; } }

    service.SetPaused(true);
    Eq("", await Next(2000), "pause clears chatbox");
    Param(true); await Task.Delay(300);
    Eq(null, await Next(500), "no chat while paused"); Eq(1L, tracker.Stats.LifetimeBoops, "still counted");
    service.SetPaused(false); Param(false); Param(true);
    Eq("Today: 2\nTotal Boops: 2", await Next(2000), "chat after resume");
    cts.Cancel(); await run;
});

// ---- Desktop app controller ----
await TestAsync("App: settings apply live, busy port is reported, retry recovers", async () =>
{
    var dir = Directory.CreateTempSubdirectory().FullName;
    var cfgPath = Path.Combine(dir, "boop_config.json");
    new JsonFileStore<BoopConfig>(cfgPath).Save(new BoopConfig { ReceivePort = 19122, SendPort = 19120 });
    await using var app = new AppController(cfgPath, Path.Combine(dir, "boops.json"));
    await app.StartAsync();
    Eq<string?>(null, app.Error, "started");

    using var avatar = new UdpClient();
    async Task Boop(int port)
    {
        foreach (var v in new[] { true, false })
        {
            var b = OscCodec.Encode(OscMessage.Create("/avatar/parameters/OSCBoop", v));
            avatar.Send(b, b.Length, new IPEndPoint(IPAddress.Loopback, port));
        }
        await Task.Delay(300);
    }
    BoopConfig On(int port) => new() { ReceivePort = port, SendPort = 19120 };

    await Boop(19122); Eq(1L, app.Tracker.Stats.LifetimeBoops, "counted");
    True((await app.ApplyAsync(On(0))).Count > 0, "invalid port rejected");
    await app.ApplyAsync(On(19123)); await Boop(19123); Eq(2L, app.Tracker.Stats.LifetimeBoops, "new port");

    using (new UdpClient(new IPEndPoint(IPAddress.Loopback, 19124)))
    {
        await app.ApplyAsync(On(19124));
        True(app.Error != null, "busy port reported");
    }
    await app.StartAsync(); await Boop(19124);
    Eq(3L, app.Tracker.Stats.LifetimeBoops, "recovered");
});

Test("App: damaged counter file is left untouched", () =>
{
    var dir = Directory.CreateTempSubdirectory().FullName;
    var bad = Path.Combine(dir, "boops.json");
    File.WriteAllText(bad, "{oops");
    try { _ = new AppController(Path.Combine(dir, "boop_config.json"), bad); throw new Exception("no error"); }
    catch (InvalidDataException) { }
    Eq("{oops", File.ReadAllText(bad));
});

Test("Combo: counts only boops inside the time window", () =>
{
    var time = new ManualTime();
    var combo = new ComboTracker(time);
    var cfg = new BoopConfig
    {
        ComboSeconds = 10,
        HoldSeconds = 0,
        ComboMessages = [new ComboMessage { Boops = 5, Message = "Combo!" }]
    };
    for (var i = 0; i < 5; i++) { combo.Register(cfg); time.Seconds += 2; } // at 0, 2, 4, 6, 8; now 10
    Eq(5, combo.GetActiveCombo(cfg)?.Count ?? 0, "running combo before hold expiry");

    cfg = new BoopConfig
    {
        ComboSeconds = 10,
        HoldSeconds = 15,
        ComboMessages = [new ComboMessage { Boops = 5, Message = "Combo!" }]
    };
    Eq(5, combo.GetActiveCombo(cfg)?.Count ?? 0, "still held at 15 s");
    time.Seconds += 200;
    Eq(0, combo.GetActiveCombo(cfg)?.Count ?? 0, "expired after hold time");
});

Test("Combo: each boop restarts the hold timer", () =>
{
    var time = new ManualTime();
    var combo = new ComboTracker(time);
    var cfg = new BoopConfig
    {
        ComboSeconds = 10,
        HoldSeconds = 5,
        ComboMessages = [new ComboMessage { Boops = 2, Message = "Combo!" }]
    };

    combo.Register(cfg);
    time.Seconds += 1;
    Eq(2, combo.Register(cfg)?.Count ?? 0, "combo starts");
    time.Seconds += 4.5;
    Eq(2, combo.GetActiveCombo(cfg)?.Count ?? 0, "active until hold duration after last boop");

    time.Seconds += 0.4;
    Eq(3, combo.Register(cfg)?.Count ?? 0, "boop just before the deadline keeps the combo alive");
    time.Seconds += 4.9;
    Eq(3, combo.GetActiveCombo(cfg)?.Count ?? 0, "new boop restarts hold timer");
    time.Seconds += 0.1;
    Eq(0, combo.GetActiveCombo(cfg)?.Count ?? 0, "expires at the new deadline");
});

Test("Combo: the highest reached message goes on top", () =>
{
    var rules = ComboMessage.Defaults();
    Eq(null, ChatboxFormatter.ComboLine(4, rules), "below");
    Eq("Boop combo x7!", ChatboxFormatter.ComboLine(7, rules));
    Eq("BOOP OVERLOAD x10!", ChatboxFormatter.ComboLine(10, rules));
    var text = ChatboxFormatter.Format(new BoopStats { DailyBoops = 1 }, false, topLine: "TOP",
        template: new string('a', 144));
    True(text.StartsWith("TOP\n") && text.Length == 144, "kept on top");
});

Test("Combo: settings are validated, copied and off by default", () =>
{
    var c = new BoopConfig();
    Eq(false, c.ShowComboMessages);
    Eq(0, c.Validate().Count, "defaults valid");
    c.ComboSeconds = 2; c.ComboMessages.Add(new ComboMessage { Boops = 5, Message = "again" });
    Eq(2, c.Validate().Count, "time and duplicate");
    c.HoldSeconds = 45;
    var copy = c.Clone();
    Eq(2, copy.ComboSeconds); Eq(45, copy.HoldSeconds); Eq(3, copy.ComboMessages.Count);
});

Test("Special numbers: the longest ending wins, in any order", () =>
{
    List<SpecialNumber> rules =
    [
        new() { Ending = "69", Message = "short" }, new() { Ending = "42069", Message = "long" },
        new() { Ending = "8008", Message = "four" }, new() { Ending = "5318008", Message = "seven" },
    ];
    foreach (var list in new[] { rules, Enumerable.Reverse(rules).ToList() })
    {
        Eq("long", ChatboxFormatter.SpecialNote(142069, list));
        Eq("short", ChatboxFormatter.SpecialNote(169, list));
        Eq("seven", ChatboxFormatter.SpecialNote(5318008, list));
        Eq("four", ChatboxFormatter.SpecialNote(18008, list));
    }
});

Test("Overlay: nothing unless turned on; special numbers and new combo levels only", () =>
{
    var c = new BoopConfig { ShowComboMessages = true };
    var alerts = new OverlayAlerts();
    var plain = new BoopStats { DailyBoops = 3, LifetimeBoops = 3 };
    Eq(null, alerts.ForBoop(c, new BoopStats { DailyBoops = 69 }, 1), "off");
    c.XsOverlayEnabled = true;
    Eq(null, alerts.ForBoop(c, plain, 1), "ordinary boop");
    Eq("Today: 69   Total: 70\nNice.", alerts.ForBoop(c, new BoopStats { DailyBoops = 69, LifetimeBoops = 70 }, 1)!.Content);
    Eq("Boop combo x5!", alerts.ForBoop(c, plain, 5)!.Title);
    Eq(null, alerts.ForBoop(c, plain, 6), "same level");
    Eq("BOOP OVERLOAD x10!", alerts.ForBoop(c, plain, 10)!.Title);
    Eq(null, alerts.ForBoop(c, plain, 9), "slipped down");
    Eq(null, alerts.ForBoop(c, plain, 10), "back up");
    Eq(null, alerts.ForBoop(c, plain, 1), "combo over");
    Eq("Boop combo x5!", alerts.ForBoop(c, plain, 5)!.Title, "new combo");
    c.OverlayEveryBoop = true;
    Eq("Boop!", alerts.ForBoop(c, plain, 1)!.Title);
});

await TestAsync("Overlay: speaks the WebSocket API, and survives XSOverlay being closed", async () =>
{
    const string url = "http://127.0.0.1:19130/";
    var log = new List<string>();
    await using var client = new OverlayClient("XSOverlay", "ws://127.0.0.1:19130/?client=Test", n => Overlays.XsOverlay(n, false), log.Add);
    True(!await client.Send(new OverlayNotification("a", "b")), "nothing listening");
    True(!await client.Send(new OverlayNotification("a", "b")), "still nothing");
    Eq(1, log.Count, "reported once");

    using var server = new HttpListener();
    server.Prefixes.Add(url);
    server.Start();
    var accept = Task.Run(async () =>
    {
        var context = await server.GetContextAsync();
        var socket = (await context.AcceptWebSocketAsync(null)).WebSocket;
        var buffer = new byte[4096];
        var got = await socket.ReceiveAsync(buffer, CancellationToken.None);
        return System.Text.Encoding.UTF8.GetString(buffer, 0, got.Count);
    });
    True(await client.Send(new OverlayNotification("Nice.", "Today: 69")).WaitAsync(TimeSpan.FromSeconds(10)), "sent");
    using var message = System.Text.Json.JsonDocument.Parse(await accept.WaitAsync(TimeSpan.FromSeconds(10)));
    Eq("xsoverlay", message.RootElement.GetProperty("target").GetString());
    Eq("SendNotification", message.RootElement.GetProperty("command").GetString());
    using var data = System.Text.Json.JsonDocument.Parse(message.RootElement.GetProperty("jsonData").GetString()!);
    Eq("Nice.", data.RootElement.GetProperty("title").GetString());
    Eq("Today: 69", data.RootElement.GetProperty("content").GetString());
    Eq("", data.RootElement.GetProperty("audioPath").GetString(), "silent");
    server.Stop();
});

Test("Overlay: OVR Toolkit messages; only notable boops reach the wrist", () =>
{
    static System.Text.Json.JsonElement Parse(string text) => System.Text.Json.JsonDocument.Parse(text).RootElement.Clone();
    static System.Text.Json.JsonElement[] Messages(OverlayNotification n, bool wrist) =>
        Overlays.OvrToolkit(n, wrist).Select(b => Parse(System.Text.Encoding.UTF8.GetString(b))).ToArray();

    var note = new OverlayNotification("Nice.", "Today: 69");
    var both = Messages(note, true);
    Eq(2, both.Length);
    Eq("SendNotification", both[0].GetProperty("messageType").GetString());
    var hud = Parse(both[0].GetProperty("json").GetString()!);
    Eq("Nice.", hud.GetProperty("title").GetString());
    Eq("Today: 69", hud.GetProperty("body").GetString());
    True(hud.GetProperty("icon").GetBytesFromBase64() is [0x89, (byte)'P', (byte)'N', (byte)'G', ..], "PNG icon");
    Eq("SendWristNotification", both[1].GetProperty("messageType").GetString());
    Eq("Nice. - Today: 69", Parse(both[1].GetProperty("json").GetString()!).GetProperty("body").GetString());
    Eq(1, Messages(note, false).Length, "wrist off");
    Eq(1, Messages(note with { Notable = false }, true).Length, "ordinary boop");

    var c = new BoopConfig { OvrToolkitEnabled = true, OverlayEveryBoop = true };
    Eq(false, new OverlayAlerts().ForBoop(c, new BoopStats { DailyBoops = 3, LifetimeBoops = 3 }, 1)!.Notable);
});

Test("Combo and special message show together: combo on top, special at the bottom", () =>
{
    var stats = new BoopStats { DailyBoops = 69, LifetimeBoops = 70 };
    Eq("TOP\nToday: 69\nTotal Boops: 70\nNice.", ChatboxFormatter.Format(stats, true, topLine: "TOP"));

    // Too long: the counts text gives way, not the messages.
    var text = ChatboxFormatter.Format(stats, true, topLine: "TOP", template: new string('a', 144));
    True(text.Length == 144 && text.StartsWith("TOP\n") && text.EndsWith("\nNice."), "both kept");

    var c = new BoopConfig { ShowComboMessages = true, XsOverlayEnabled = true };
    var alerts = new OverlayAlerts();
    var both = alerts.ForBoop(c, stats, 5)!;
    Eq("Boop combo x5!", both.Title);
    Eq("Today: 69   Total: 70\nNice.", both.Content);
    Eq("Boop combo x6!", alerts.ForBoop(c, stats, 6)!.Title, "running combo stays on a later special number");
});

Console.WriteLine($"\n{passed} passed, {failed} failed");
return failed == 0 ? 0 : 1;

sealed class FakeTime(DateTimeOffset now) : TimeProvider { public override DateTimeOffset GetUtcNow() => now; }

sealed class ManualTime : TimeProvider
{
    public double Seconds;
    public override long TimestampFrequency => 1000;
    public override long GetTimestamp() => (long)(Seconds * 1000);
}
