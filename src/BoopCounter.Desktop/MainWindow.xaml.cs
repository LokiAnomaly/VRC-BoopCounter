using System.Collections.ObjectModel;
using System.IO;
using System.Runtime.ExceptionServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using Avalonia.Threading;
using BoopCounter.Logic;
using BoopCounter.Models;

namespace BoopCounter.Desktop;

public partial class MainWindow : Window
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly ObservableCollection<SpecialNumberRow> _rules = new();
    private readonly ObservableCollection<ComboRow> _combos = new();
    private readonly AppController _app;
    private Action? _confirmed;
    private TrayIcon? _tray;
    private WindowState _restoreState = WindowState.Normal;
    private string _chartKey = "";
    private readonly string _dataFolder;
    private readonly bool _startMinimized;

    public MainWindow() : this(Program.Controller, Program.Log, Program.ConfigPath, Program.BoopsPath,
        Program.StartMinimized) { }

    public MainWindow(AppController app, ObservableCollection<string> log, string configPath, string boopsPath,
        bool startMinimized)
    {
        InitializeComponent();
        _app = app;
        _startMinimized = startMinimized;
        _dataFolder = Path.GetDirectoryName(boopsPath)!;
        DataPath.Text = boopsPath + "\n" + configPath;
        LogList.ItemsSource = log;
        Rules.ItemsSource = _rules;
        Combos.ItemsSource = _combos;
        VersionText.Text = $"Boop Counter {typeof(MainWindow).Assembly.GetName().Version?.ToString(3)}";
        Nav.SelectedIndex = 0;
        Loaded += OnLoaded;
        PropertyChanged += (_, e) =>
        {
            if (e.Property == Window.WindowStateProperty) OnStateChanged(this, EventArgs.Empty);
        };
        Activated += (_, _) => Classes.Set("inactive", false);
        Deactivated += (_, _) => Classes.Set("inactive", true);
        Closed += async (_, _) => { _tray?.Dispose(); _timer.Stop(); await _app.DisposeAsync(); };
    }

    private async void OnLoaded(object? sender, RoutedEventArgs e)
    {
        _app.Failed += ShowFailure;
        _tray = new TrayIcon("Boop Counter", RestoreWindow, TrayMenu,
            e => Dispatcher.UIThread.Post(() => ExceptionDispatchInfo.Capture(e).Throw()));
        FillSettings(_app.Config);
        FillRules(_app.Config.SpecialNumbers);
        ShowSpecialState();
        FillCombos(_app.Config.ComboSeconds, _app.Config.HoldSeconds, _app.Config.ComboMessages);
        ShowComboState();
        // Already counting if it was running in the tray before the window was opened.
        if (!_app.Started) await _app.StartAsync();
        else if (_app.Error != null) ShowFailure();
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
        Refresh();

        if (_startMinimized && _app.Error == null) WindowState = WindowState.Minimized;

        if (Program.SmokeTest)
        {
            ShowInfo("Smoke test", "success");
            Ask("Smoke test", "Smoke test", "OK", () => { });
            CloseDialog();
            Licenses.IsExpanded = true; // lays out the About page and its license text
            Nav.SelectedIndex = 6;
            UpdateLayout();
            _tray.Show(); // exercises the shell calls; a build server may have no tray
            _tray.Hide();
            if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
                desktop.Shutdown(_app.Error == null ? 0 : 1);
        }
    }

    private void ShowFailure()
    {
        if (!IsVisible) RestoreWindow();
        ShowInfo(_app.Error!, "error", retry: true);
    }

    /// <summary>Redraws while the window is visible; otherwise only the day still has to roll over.</summary>
    private void Tick()
    {
        if (IsVisible) { Refresh(); return; }
        RollOver();
    }

    private void RollOver()
    {
        try { _app.RollOverIfNeeded(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ShowInfo("Could not save: " + e.Message, "error");
        }
    }

    // ---- tray ----

    private void OnStateChanged(object? sender, EventArgs e)
    {
        if (WindowState != WindowState.Minimized) { _restoreState = WindowState; return; }
        // Only hide once the icon is really there, otherwise the window could not be brought back.
        if ((_app.Config.MinimizeToTray || _startMinimized) && _tray?.Show() == true)
        {
            Hide();
            Memory.TrimSoon(() => !IsVisible);
        }
    }

    private void RestoreWindow()
    {
        Show();
        WindowState = _restoreState;
        Refresh();
        Activate();
        _tray?.Hide();
    }

    private IReadOnlyList<TrayIcon.Item> TrayMenu() =>
    [
        new("Open Boop Counter", RestoreWindow),
        new("Send to chatbox", () => _app?.SendCurrent()),
        new(_app?.Paused == true ? "Resume chat" : "Pause chat", () => { _app?.SetPaused(!_app.Paused); Refresh(); }),
        new("Exit", Close),
    ];

    // ---- history page ----

    private void RefreshChart()
    {
        if (_app == null || !HistoryPage.IsVisible) return;
        var days = _app.Tracker.RecentDays(30);
        var key = string.Join(",", days.Select(d => $"{d.Date.DayNumber}:{d.Boops}"));
        if (key == _chartKey) return; // rebuilding would close an open tooltip
        _chartKey = key;

        var max = Math.Max(1, days.Max(d => d.Boops));
        Chart.ItemsSource = days.Select((d, i) => new DayBar(
            (days.Count - 1 - i) % 5 == 0 ? d.Date.Day.ToString() : "",
            $"{d.Date:ddd d MMM}: {d.Boops:N0}",
            d.Boops == 0 ? 0 : Math.Max(3, 180.0 * d.Boops / max))).ToList();

        var active = days.Where(d => d.Boops > 0).ToList();
        HistorySummary.Text = active.Count == 0 ? "No boops recorded yet."
            : $"{active.Sum(d => d.Boops):N0} boops on {active.Count} days, {active.Average(d => d.Boops):N0} per day on average, most {max:N0}.";
    }

    // ---- chatbox text ----

    private void OnTemplateChanged(object sender, TextChangedEventArgs e) => ShowPreview();

    private void ShowPreview()
    {
        if (_app == null) return;
        Preview.Text = ChatboxFormatter.Format(_app.Tracker.Stats, _app.Config.ShowSpecialNumberMessages,
            _app.Config.SpecialNumbers, ChatText.Text ?? "");
    }

    private void OnDefaultTemplate(object sender, RoutedEventArgs e) => ChatText.Text = BoopConfig.DefaultChatboxTemplate;

    // ---- counter page ----

    private void Refresh()
    {
        if (_app == null) return;
        RollOver();

        var s = _app.Tracker.Stats;
        Daily.Text = s.DailyBoops.ToString("N0");
        Lifetime.Text = s.LifetimeBoops.ToString("N0");
        Yesterday.Text = s.YesterdaysDailyBoops.ToString("N0");
        Best.Text = s.DailyBoopWatermark.ToString("N0");
        PauseButton.Content = _app.Paused ? "Resume chat" : "Pause chat";

        var age = _app.LastOscReceived is { } last ? DateTimeOffset.UtcNow - last : (TimeSpan?)null;
        var (title, note, brush) =
            _app.Error != null ? ("Not running", "See the message below.", "error")
            : age == null ? ("Waiting for VRChat", "Turn on OSC in the VRChat action menu.", "neutral")
            : age.Value.TotalSeconds < 30 ? ("Receiving from VRChat", "Boops are being counted.", "success")
            : ("VRChat is quiet", $"No data for {age.Value.TotalSeconds:N0} s.", "warning");
        if (_app.Paused) note = "Chat messages are paused. Boops are still counted.";

        if (StatusTitle.Text != title) StatusTitle.Text = title;
        StatusNote.Text = note;
        SetState(StatusDot, brush);

        SendButton.IsEnabled = _app.Error == null;
        ResetButton.IsEnabled = s.DailyBoops > 0;
        UndoButton.IsEnabled = _app.Tracker.CanUndoReset;

        RefreshChart();

        var avatar = _app.GetAvatarStatus();
        if (AvatarName.Text != avatar.Name) AvatarName.Text = avatar.Name;
        if (ReceiverText.Text != avatar.Detail) ReceiverText.Text = avatar.Detail;
        SetState(ReceiverDot, avatar.Receiver switch
        {
            ReceiverState.Available => "success",
            ReceiverState.Missing => "error",
            _ => "neutral",
        });
    }

    private void OnPause(object sender, RoutedEventArgs e)
    {
        _app?.SetPaused(!_app.Paused);
        Refresh();
    }

    private void OnSendNow(object sender, RoutedEventArgs e)
    {
        if (_app == null) return;
        if (!_app.SendCurrent())
            ShowInfo("The message could not be sent.", "error");
    }

    // ---- reset and undo, both behind a confirmation ----

    private void OnAskReset(object sender, RoutedEventArgs e)
    {
        if (_app == null) return;
        Ask("Reset today's count?",
            $"Today's {_app.Tracker.Stats.DailyBoops:N0} boops go back to 0. The total and best day stay. You can undo this until the day rolls over.",
            "Reset", () => _app.ResetToday());
    }

    private void OnAskUndo(object sender, RoutedEventArgs e)
    {
        if (_app == null) return;
        Ask("Undo the reset?",
            $"{_app.Tracker.Stats.DailyResetUndo:N0} boops are added back to today's count.",
            "Undo reset", () => _app.UndoReset());
    }

    private void Ask(string title, string text, string confirm, Action action)
    {
        DialogTitle.Text = title;
        DialogText.Text = text;
        DialogConfirm.Content = confirm;
        _confirmed = action;
        Shell.IsEnabled = false; // keeps the keyboard inside the dialog
        Dialog.IsVisible = true;
        DialogCancel.Focus();
    }

    private void CloseDialog()
    {
        _confirmed = null;
        Dialog.IsVisible = false;
        Shell.IsEnabled = true;
    }

    private void OnDialogCancel(object sender, RoutedEventArgs e) => CloseDialog();

    private void OnDialogConfirm(object sender, RoutedEventArgs e)
    {
        var action = _confirmed;
        CloseDialog();
        try { action?.Invoke(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowInfo("Could not save: " + ex.Message, "error");
        }
        Refresh();
    }

    // ---- settings page ----

    private void FillSettings(BoopConfig c)
    {
        ReceiveAddress.Text = c.ReceiveAddress;
        ReceivePort.Text = c.ReceivePort.ToString();
        SendAddress.Text = c.SendAddress;
        SendPort.Text = c.SendPort.ToString();
        ResetHour.Text = c.ResetDailyBoopsAt.ToString();
        HideAfter.Text = c.SecondsToHideTheMessageBoxIn.ToString();
        BoopParameter.Text = c.BoopParameter;
        ChatText.Text = c.ChatboxTemplate;
        Tray.IsChecked = c.MinimizeToTray;
        StartTray.IsChecked = c.StartMinimized;
        XsOn.IsChecked = c.XsOverlayEnabled;
        XsSound.IsChecked = c.XsOverlaySound;
        OvrOn.IsChecked = c.OvrToolkitEnabled;
        OvrWrist.IsChecked = c.OvrToolkitWrist;
        NotifySpecial.IsChecked = c.OverlaySpecial;
        NotifyCombo.IsChecked = c.OverlayCombo;
        NotifyEvery.IsChecked = c.OverlayEveryBoop;
    }

    private async void OnSave(object sender, RoutedEventArgs e)
    {
        if (_app == null) return;
        // Anything that is not a number becomes -1, which validation rejects with a readable message.
        static int Number(TextBox box) => int.TryParse(box.Text?.Trim(), out var n) ? n : -1;
        var incoming = _app.Config.Clone();
        incoming.ReceiveAddress = ReceiveAddress.Text?.Trim() ?? "";
        incoming.ReceivePort = Number(ReceivePort);
        incoming.SendAddress = SendAddress.Text?.Trim() ?? "";
        incoming.SendPort = Number(SendPort);
        incoming.ResetDailyBoopsAt = Number(ResetHour);
        incoming.SecondsToHideTheMessageBoxIn = Number(HideAfter);
        incoming.BoopParameter = BoopParameter.Text?.Trim() ?? "";
        incoming.ChatboxTemplate = (ChatText.Text ?? "").Replace("\r\n", "\n");
        incoming.MinimizeToTray = Tray.IsChecked == true;
        incoming.StartMinimized = StartTray.IsChecked == true;
        incoming.XsOverlayEnabled = XsOn.IsChecked == true;
        incoming.XsOverlaySound = XsSound.IsChecked == true;
        incoming.OvrToolkitEnabled = OvrOn.IsChecked == true;
        incoming.OvrToolkitWrist = OvrWrist.IsChecked == true;
        incoming.OverlaySpecial = NotifySpecial.IsChecked == true;
        incoming.OverlayCombo = NotifyCombo.IsChecked == true;
        incoming.OverlayEveryBoop = NotifyEvery.IsChecked == true;
        await ApplyAsync(incoming, "Settings saved.");
    }

    private async void OnTestXsOverlay(object sender, RoutedEventArgs e) =>
        await ShowTestAsync("XSOverlay", _app.TestXsOverlayAsync(XsSound.IsChecked == true));

    private async void OnTestOvrToolkit(object sender, RoutedEventArgs e) =>
        await ShowTestAsync("OVR Toolkit", _app.TestOvrToolkitAsync(OvrWrist.IsChecked == true));

    private async Task ShowTestAsync(string name, Task<bool> test)
    {
        InfoBar.IsVisible = false;
        if (await test) ShowInfo($"Sent to {name}.", "success");
        else ShowInfo($"{name} could not be reached. Is it running?", "error");
    }

    // ---- special numbers ----

    private void FillRules(IEnumerable<SpecialNumber>? rules)
    {
        _rules.Clear();
        foreach (var r in rules ?? [])
            if (r != null) _rules.Add(new SpecialNumberRow { Ending = r.Ending, Message = r.Message });
    }

    /// <summary>The switch on the counter page also decides whether the sidebar entry is shown.</summary>
    private void ShowSpecialState()
    {
        var on = _app?.Config.ShowSpecialNumberMessages == true;
        Special.IsChecked = on;
        SpecialLink.IsVisible = on;
    }

    private async void OnSpecialToggled(object sender, RoutedEventArgs e)
    {
        if (_app == null) return;
        var incoming = _app.Config.Clone();
        incoming.ShowSpecialNumberMessages = Special.IsChecked == true;
        await ApplyAsync(incoming, null);
        ShowSpecialState();
    }

    private void OnAddRule(object sender, RoutedEventArgs e) => _rules.Add(new SpecialNumberRow());

    private void OnRemoveRule(object sender, RoutedEventArgs e)
    {
        if (((Control)sender!).DataContext is SpecialNumberRow row) _rules.Remove(row);
    }

    private void OnDefaultRules(object sender, RoutedEventArgs e)
    {
        FillRules(SpecialNumber.Defaults());
        ShowInfo("Defaults restored. Press Save to keep them.", "warning");
    }

    private async void OnSaveRules(object sender, RoutedEventArgs e)
    {
        if (_app == null) return;
        var incoming = _app.Config.Clone();
        incoming.SpecialNumbers = _rules
            .Select(r => new SpecialNumber { Ending = r.Ending.Trim(), Message = r.Message.Trim() })
            .ToList();
        await ApplyAsync(incoming, "Special numbers saved.");
    }

    // ---- combos ----

    private void FillCombos(int seconds, int holdSeconds, IEnumerable<ComboMessage>? combos)
    {
        ComboSeconds.Text = seconds.ToString();
        HoldSeconds.Text = holdSeconds.ToString();
        _combos.Clear();
        foreach (var c in combos ?? [])
            if (c != null) _combos.Add(new ComboRow { Boops = c.Boops.ToString(), Message = c.Message });
    }

    private void ShowComboState()
    {
        var on = _app.Config.ShowComboMessages;
        Combo.IsChecked = on;
        ComboLink.IsVisible = on;
    }

    private async void OnComboToggled(object sender, RoutedEventArgs e)
    {
        var incoming = _app.Config.Clone();
        incoming.ShowComboMessages = Combo.IsChecked == true;
        await ApplyAsync(incoming, null);
        ShowComboState();
    }

    private void OnAddCombo(object sender, RoutedEventArgs e) => _combos.Add(new ComboRow());

    private void OnRemoveCombo(object sender, RoutedEventArgs e)
    {
        if (((Control)sender!).DataContext is ComboRow row) _combos.Remove(row);
    }

    private void OnDefaultCombos(object sender, RoutedEventArgs e)
    {
        var defaults = new BoopConfig();
        FillCombos(defaults.ComboSeconds, defaults.HoldSeconds, ComboMessage.Defaults());
        ShowInfo("Defaults restored. Press Save to keep them.", "warning");
    }

    private async void OnSaveCombos(object sender, RoutedEventArgs e)
    {
        // Anything that is not a number becomes -1, which validation rejects with a readable message.
        static int Number(string? text) => int.TryParse(text?.Trim(), out var n) ? n : -1;
        var incoming = _app.Config.Clone();
        incoming.ComboSeconds = Number(ComboSeconds.Text);
        incoming.HoldSeconds = Number(HoldSeconds.Text);
        incoming.ComboMessages = _combos
            .Select(r => new ComboMessage { Boops = Number(r.Boops), Message = r.Message.Trim() })
            .ToList();
        await ApplyAsync(incoming, "Combos saved.");
    }

    private async Task ApplyAsync(BoopConfig incoming, string? success)
    {
        if (_app == null) return;
        InfoBar.IsVisible = false;
        try
        {
            var errors = await _app.ApplyAsync(incoming);
            if (errors.Count > 0)
                ShowInfo(string.Join("\n", errors), "error");
            else if (_app.Error == null && success != null)
                ShowInfo(success, "success");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowInfo("Could not save: " + ex.Message, "error");
        }
    }

    // ---- shared ----

    private void ShowInfo(string message, string background, bool retry = false)
    {
        InfoText.Text = message;
        SetState(InfoBar, background);
        RetryButton.IsVisible = retry;
        InfoBar.IsVisible = true;
    }

    private static void SetState(Control control, string state)
    {
        foreach (var name in new[] { "success", "warning", "error", "neutral" })
            control.Classes.Remove(name);
        control.Classes.Add(state);
    }

    private void OnDismiss(object sender, RoutedEventArgs e) => InfoBar.IsVisible = false;

    private async void OnRetry(object sender, RoutedEventArgs e)
    {
        if (_app == null) return;
        InfoBar.IsVisible = false;
        await _app.StartAsync();
        Refresh();
    }

    private void OnNavigate(object sender, SelectionChangedEventArgs e)
    {
        Control[] pages = [CounterPage, HistoryPage, SpecialPage, ComboPage, SettingsPage, ActivityPage, AboutPage];
        for (var i = 0; i < pages.Length; i++)
            pages[i].IsVisible = i == Nav.SelectedIndex;
        RefreshChart();
        ShowPreview();
        if (AboutPage.IsVisible && LicenseText.ItemsSource == null)
            LicenseText.ItemsSource = $"Notices\n\n{ReadText("NOTICE.txt")}\n\n{ReadText("LICENSE")}\n\n{ReadText("THIRD-PARTY-LICENSES.txt")}"
                .ReplaceLineEndings("\n").Split("\n\n", StringSplitOptions.RemoveEmptyEntries);
    }

    private static string ReadText(string name)
    {
        using var reader = new StreamReader(typeof(MainWindow).Assembly.GetManifestResourceStream(name)!);
        return reader.ReadToEnd();
    }

    private void OnOpenProject(object sender, RoutedEventArgs e) =>
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
            "https://github.com/LokiAnomaly/VRC-BoopCounter") { UseShellExecute = true });

    private void OnOpenData(object sender, RoutedEventArgs e) =>
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(_dataFolder) { UseShellExecute = true });
}
