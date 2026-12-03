using BrimDeck.Core;
using BrimDeck.Native;

namespace BrimDeck;

// The global hotkeys (HotkeyKind) and the hidden state the hide hotkey toggles. All are unset by default and are taken from the
// settings (DeckSettings.Hotkey). The registrations live on a message-only window of the app (GlobalHotkeys), so panels closed
// and opened again for display changes do not lose them.
public partial class App
{
    private GlobalHotkeys? _hotkeys;
    private readonly Dictionary<HotkeyKind, HotkeyStatus> _hotkeyStatus = Enum.GetValues<HotkeyKind>().ToDictionary(kind => kind, _ => HotkeyStatus.Unset);
    private Dictionary<HotkeyKind, string> _hotkeyTexts = [];
    private int _hotkeySuspensions;
    private readonly Dictionary<string, HotkeyStatus> _pluginHotkeyStatus = [];
    internal Action<string>? PageOpenTiming { get; set; }
    internal HotkeyStatus PluginHotkeyStatus(string id) => _pluginHotkeyStatus.GetValueOrDefault(id, HotkeyStatus.Unset);

    // Raised on the UI thread after the hotkeys are registered again, with any status change.
    public event EventHandler? HotkeysChanged;
    // Raised when the panels are hidden or shown again by the hide hotkey or the tray menu.
    public event EventHandler? UserHiddenChanged;

    // Every panel is hidden: nothing is drawn, hovering does nothing and no click is caught. Not saved; a restart shows them.
    public bool UserHidden { get; private set; }

    // The status from the last registration. While SuspendHotkeys is in effect nothing is registered and this keeps the
    // status the combinations will have again.
    public HotkeyStatus StatusOf(HotkeyKind kind) => _hotkeyStatus[kind];

    internal string? PluginGesture(PluginHost.RegisteredContribution entry)
    {
        if (entry.Contribution.GestureSetting is not { } field) return entry.Contribution.Gesture;
        return PluginSettings.ReadField(Settings, entry.PluginId, null, field) is System.Text.Json.Nodes.JsonValue value
            && value.TryGetValue<string>(out var gesture) ? gesture : null;
    }

    // Creates the registrar and registers the saved hotkeys. Call once the main panel exists.
    internal void InitializeHotkeys()
    {
        if (_hotkeys is not null) return;
        _hotkeys = new GlobalHotkeys();
        _hotkeys.PluginPressed += id => { if (!Exiting && Plugins is { } runtime) _ = runtime.ExecuteAsync(id); };
        _hotkeys.Pressed += HotkeyPressed; _hotkeys.WatchedKeyDown += HoldKeyDown;
        _hotkeyTexts.Clear();
        ApplyHotkeys();
    }

    // Registers the hotkeys saved in the settings. Unchanged texts that are already active are left alone; any other one is
    // tried again, so a combination another program has since released becomes active on the next save.
    // The notices hotkey is registered only while dynamic notices are on.
    public void ApplyHotkeys()
    {
        var texts = Enum.GetValues<HotkeyKind>().ToDictionary(kind => kind, kind =>
            kind is HotkeyKind.Refresh or HotkeyKind.Notices ? "" : Settings.Hotkey(kind));
        bool unchanged = texts.All(pair => _hotkeyTexts.TryGetValue(pair.Key, out var text) && text == pair.Value)
            && _hotkeyStatus.Values.All(status => status is HotkeyStatus.Active or HotkeyStatus.Unset);
        _hotkeyTexts = texts;
        if (_hotkeySuspensions > 0) return;
        if (unchanged && _hotkeys is not null) { RegisterPluginHotkeys(); return; }
        RegisterHotkeys();
    }

    // Releases the hotkeys, for example while the settings window records a new combination. Calls nest; each must be
    // matched by ResumeHotkeys, and the hotkeys come back with the last one.
    public void SuspendHotkeys()
    {
        if (_hotkeySuspensions++ > 0 || _hotkeys is null) return;
        foreach (var kind in Enum.GetValues<HotkeyKind>()) _hotkeys.Unregister(kind);
        _hotkeys.UnregisterPlugins();
        StopHoldClickThrough();
    }

    public void ResumeHotkeys()
    {
        if (_hotkeySuspensions == 0) return;
        if (--_hotkeySuspensions == 0) RegisterHotkeys();
    }

    internal void DisposeHotkeys()
    {
        StopHoldClickThrough();
        if (_hotkeys is null) return;
        _hotkeys.Pressed -= HotkeyPressed; _hotkeys.WatchedKeyDown -= HoldKeyDown; _hotkeys.Dispose(); _hotkeys = null;
    }

    // Hides every panel, or shows them again. An open panel closes first.
    public void ToggleHidden() => SetUserHidden(!UserHidden);
    public void SetUserHidden(bool hidden)
    {
        if (UserHidden == hidden) return;
        EndSettingsPanelPreview();
        UserHidden = hidden;
        foreach (var panel in _registeredPanels.Values) panel.SetSuppressed(hidden || RuleHidesAll);
        UserHiddenChanged?.Invoke(this, EventArgs.Empty);
    }

    // Turns mouse pass-through on or off (DeckSettings.ClickThrough), from its hotkey or the tray menu.
    public void ToggleClickThrough()
    {
        var settings = Settings.Copy();
        settings.ClickThrough = !settings.ClickThrough;
        // The user's choice stays when a rule that turned it on stops holding.
        settings.ClickThroughByRule = false;
        UpdateSettings(settings);
    }

    // Turns the collapsed style to the next one, in the order of CompactStyle: notch, capsule, line, then the notch again.
    public void CycleCompactStyle()
    {
        var settings = Settings.Copy();
        var styles = Enum.GetValues<CompactStyle>();
        settings.Style = styles[(Array.IndexOf(styles, settings.Style) + 1) % styles.Length];
        UpdateSettings(settings);
    }

    // Turns the notch or the capsule into the line, or the line back into the notch or capsule last chosen (DeckSettings.ShapeStyle).
    public void ToggleLineStyle()
    {
        var settings = Settings.Copy();
        settings.Style = settings.Style == CompactStyle.Line ? settings.ShapeStyle : CompactStyle.Line;
        UpdateSettings(settings);
    }

    private void ToggleSettingsFromHotkey()
    {
        if (_settingsWindow is { WindowState: not System.Windows.WindowState.Minimized } open && _manager?.IsActive != true) open.Close();
        else OpenSettings();
    }

    private RegisteredPanelWindow? HotkeyPanel()
    {
        var monitor = GlobalHotkeys.CursorMonitor();
        return _registeredPanels.Values.FirstOrDefault(panel => panel.IsVisible && panel.Expanded)
            ?? _registeredPanels.Values.FirstOrDefault(panel => panel.Monitor == monitor)
            ?? MainWindow as RegisteredPanelWindow;
    }

    public void ToggleExpandFromHotkey()
    {
        if (HotkeyPanel() is { } panel)
        {
            if (panel.Expanded) panel.SetExpanded(false); else panel.OpenFromHotkey();
            panel.TakeHotkeyKeyboard();
        }
    }

    public void OpenPageFromHotkey(int place)
    {
        PageOpenTiming?.Invoke("dispatch");
        if (HotkeyPanel() is { } panel) panel.OpenPageAt(place);
    }

    public void ResizeFromHotkey(int arrow) => HotkeyPanel()?.ResizeFromKeyboard(KeyboardResize.Of(arrow));

    private void RegisterHotkeys()
    {
        // Everything is released first, so a combination one hotkey gives up is free for another this time round.
        foreach (var kind in Enum.GetValues<HotkeyKind>()) _hotkeys?.Unregister(kind);
        _hotkeys?.UnregisterPlugins();
        StopHoldClickThrough(); _holdVk = 0;
        var plans = HotkeyText.Plan(kind => _hotkeyTexts.GetValueOrDefault(kind), HotkeyGesture.IsKeyName);
        foreach (var kind in HotkeyText.Priority)
        {
            var (status, text) = plans[kind];
            _hotkeyStatus[kind] = status ?? (HotkeyText.IsArrows(kind) ? RegisterArrows(kind, text) : Register(kind, text, 0, repeat: false));
        }
        RegisterPluginHotkeys();
        HotkeysChanged?.Invoke(this, EventArgs.Empty);
    }

    private void RegisterPluginHotkeys()
    {
        if (_hotkeys is null || _hotkeySuspensions > 0 || Plugins is null) return;
        _hotkeys.UnregisterPlugins();
        _pluginHotkeyStatus.Clear();
        foreach (var entry in Plugins.Contributions)
        {
            var item = entry.Contribution;
            if (item.Kind != PluginContracts.ContributionKind.Hotkey || PluginGesture(entry) is not { Length: > 0 } gesture ||
                Plugins.GetProvider<DesktopContracts.IDesktopCommandState>(item.Id, entry.Activation)?.CanExecute(item.Id) == false) continue;
            _pluginHotkeyStatus[item.Id] = HotkeyGesture.TryParse(gesture, out var modifiers, out var key)
                && HotkeyGesture.ToNative(modifiers, key, out uint flags, out uint vk)
                ? _hotkeys.RegisterPlugin(item.Id, flags, vk) : HotkeyStatus.Invalid;
        }
    }

    private HotkeyStatus Register(HotkeyKind kind, string text, int slot, bool repeat)
    {
        bool bare = HotkeyText.AllowsBareKey(kind);
        if (!HotkeyGesture.TryParse(text, out var modifiers, out var key, bare)
            || !HotkeyGesture.ToNative(modifiers, key, out uint fs, out uint vk, repeat, bare))
            return HotkeyStatus.Invalid;
        if (kind == HotkeyKind.HoldClickThrough)
        {
            _holdVk = (int)vk;
            // A single key such as Esc or CapsLock is watched, so the program in use still receives it.
            if (WatchesKey(modifiers, key)) return WatchHoldKey((int)vk);
        }
        return _hotkeys is null || _hotkeySuspensions > 0 ? HotkeyStatus.Active : _hotkeys.Register(kind, fs, vk, slot);
    }

    // An arrow shortcut's four combinations, each repeating while its key is held. It is active only when all four are; one
    // another program holds leaves none registered, so the arrows never work in some directions only.
    private HotkeyStatus RegisterArrows(HotkeyKind kind, string text)
    {
        if (!HotkeyText.TryParseArrows(text, out var modifiers)) return HotkeyStatus.Invalid;
        var status = HotkeyStatus.Active;
        for (int arrow = 0; arrow < HotkeyText.ArrowKeys.Count && status == HotkeyStatus.Active; arrow++)
            status = Register(kind, HotkeyText.Format(modifiers, HotkeyText.ArrowKeys[arrow]), arrow, repeat: true);
        if (status != HotkeyStatus.Active) _hotkeys?.Unregister(kind);
        return status;
    }

    private void HotkeyPressed(HotkeyKind kind, int slot)
    {
        if (Exiting) return;
        switch (kind)
        {
            case HotkeyKind.Hide: ToggleHidden(); break;
            case HotkeyKind.Expand: ToggleExpandFromHotkey(); break;
            case HotkeyKind.Resize: ResizeFromHotkey(slot); break;
            case HotkeyKind.Move: HotkeyPanel()?.MoveFromKeyboard(slot); break;
            case HotkeyKind.ClickThrough: ToggleClickThrough(); break;
            case HotkeyKind.HoldClickThrough: BeginHoldPassThrough(); break;
            case HotkeyKind.OpenSettings: ToggleSettingsFromHotkey(); break;
            case >= HotkeyKind.Page1 and <= HotkeyKind.Page10: OpenPageFromHotkey(kind - HotkeyKind.Page1); break;
            case HotkeyKind.CycleStyle: CycleCompactStyle(); break;
            case HotkeyKind.LineStyle: ToggleLineStyle(); break;
            case HotkeyKind.NextProfile: NextProfile(); break;
        }
    }
}
