using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using BrimDeck.PluginHost;
using BrimDeck.PluginSdk;

namespace BrimDeck;

internal sealed partial class ExternalPluginPage : Border, IExternalPluginView
{
    void IExternalPluginView.UpdatePresentation(PanelLook? look, SettingsPalette? settingsPalette) => UpdatePresentation(look,settingsPalette);
    private readonly ExternalPluginSession _session;
    private readonly string _contribution, _instance = Guid.NewGuid().ToString("N");
    private readonly Dictionary<string, FrameworkElement> _controls = [];
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
    private long _generation, _sequence;
    private bool _applying, _subscribed, _refreshing;
    private readonly List<PluginMessage> _pendingState = [];
    private bool _resnapshot;
    internal bool Ready { get; private set; }

    internal ExternalPluginPage(ExternalPluginSession session, string contribution, PanelLook? look = null, SettingsPalette? settingsPalette = null)
    {
        _session = session; _contribution = contribution;
        var declaration = session.Manifest.Contributions.Single(c => c.Id == contribution);
        _presentation = session.Manifest.RequiredFeatures?.Contains("declarative-ui-v2") == true;
        _layout = declaration.Layout ?? "flow";
        UpdatePresentation(look ?? PanelTheme.Main, settingsPalette);
        if (_presentation) Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/BrimDeck;component/ExternalPluginResources.xaml", UriKind.Relative) });
        Child = CreateBody(declaration);
        Loaded += async (_, _) =>
        {
            Subscribe();
            await RefreshAsync();
            // Initial navigation can focus an input while the first snapshot is
            // still in flight. Notify the plugin once it can observe that focus.
            if (Ready && IsVisible && IsKeyboardFocusWithin && Keyboard.FocusedElement is DependencyObject focused)
                await EventAsync("focus", AutomationProperties.GetAutomationId(focused));
        };
        Unloaded += (_, _) => { Unsubscribe(); _ = EventAsync("hidden"); };
        IsVisibleChanged += (_, _) => { if (IsLoaded) _ = EventAsync(IsVisible ? "visible" : "hidden"); };
        GotKeyboardFocus += (_, args) =>
        {
            if (Window.GetWindow(this) is RegisteredPanelWindow panel && args.NewFocus is TextBox box) panel.BeginPageTyping(box);
        };
    }

    private void Subscribe()
    {
        if (_subscribed) return; _subscribed = true;
        _session.StateReceived += State;
        _session.Stopped += Stopped;
    }
    private void Unsubscribe()
    { if (!_subscribed) return; _subscribed = false; _session.StateReceived -= State; _session.Stopped -= Stopped; }
    private void Stopped() => Dispatcher.InvokeAsync(() => { IsEnabled = false; Ready = false; Unsubscribe(); });

    private FrameworkElement Create(PluginControl control)
    {
        if (_presentation) return CreatePresented(control);
        FrameworkElement element;
        switch (control.Kind)
        {
            case "columns":
                var columns = new Grid { MinWidth = 360 };
                int index = 0;
                foreach (var child in control.Children ?? [])
                {
                    columns.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star), MinWidth = 170 });
                    var view = Create(child); Grid.SetColumn(view, index++); columns.Children.Add(view);
                }
                element = columns; break;
            case "group":
                var group = new StackPanel();
                if (control.Label is { } title) group.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold });
                foreach (var child in control.Children ?? []) group.Children.Add(Create(child));
                element = group; break;
            case "input" when control.Secret:
                var secret = new PasswordBox();
                secret.PasswordChanged += async (_, _) => { if (!_applying) await EventAsync("edit", control.Id, secret.Password); };
                element = secret; break;
            case "input":
            case "output":
                var text = new TextBox
                {
                    Text = control.Value ?? "", IsReadOnly = control.Kind == "output", AcceptsReturn = control.Multiline,
                    TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, MinHeight = control.Multiline ? 130 : 24,
                    MaxHeight = control.Multiline ? 360 : 40, VerticalAlignment = VerticalAlignment.Stretch
                };
                if (!text.IsReadOnly) text.TextChanged += async (_, _) => { if (!_applying) await EventAsync("edit", control.Id, text.Text); };
                text.GotKeyboardFocus += async (_, _) => await EventAsync("focus", control.Id);
                element = text; break;
            case "select":
                var select = new ComboBox { ItemsSource = control.Items ?? [], SelectedItem = control.Value };
                select.SelectionChanged += async (_, _) => { if (!_applying) await EventAsync("select", control.Id, select.SelectedItem?.ToString()); };
                element = select; break;
            case "button":
                var button = new Button { Content = control.Label ?? control.Id, Padding = new Thickness(8, 4, 8, 4) };
                button.Click += async (_, _) => await EventAsync("click", control.Id);
                if (control.Gesture is { } gesture)
                {
                    try { InputBindings.Add(new KeyBinding(new PageCommand(() => _ = EventAsync("click", control.Id)), (KeyGesture)new KeyGestureConverter().ConvertFromString(gesture)!)); }
                    catch (NotSupportedException) { }
                }
                element = button; break;
            default: element = new TextBlock { Text = control.Value ?? control.Label ?? "", TextWrapping = TextWrapping.Wrap }; break;
        }
        element.Margin = new Thickness(4);
        AutomationProperties.SetAutomationId(element, control.Id);
        if (element is TextBlock status)
            status.SetBinding(AutomationProperties.NameProperty, new System.Windows.Data.Binding(nameof(TextBlock.Text)) { Source = status });
        else AutomationProperties.SetName(element, control.Label ?? control.Id);
        _controls.Add(control.Id, element);
        if (control.Label is not { } label || control.Kind is "group" or "columns" or "button" or "status") return element;
        var wrapper = new StackPanel(); wrapper.Children.Add(new TextBlock { Text = label, Margin = new Thickness(4, 0, 4, 0) }); wrapper.Children.Add(element); return wrapper;
    }

    private async Task RefreshAsync()
    {
        if (_refreshing || !IsEnabled) return;
        _refreshing = true;
        long generation = _generation;
        try
        {
            var reply = await _session.PageMessageAsync(new(_contribution, _instance, "snapshot", Generation: generation));
            if (generation != _generation || !IsEnabled) return;
            if (!Ready || reply.Sequence >= _sequence) { ApplySnapshot(reply.Payload as JsonObject ?? new()); _sequence = reply.Sequence; }
            Ready = true; SetStatus("");
        }
        catch (Exception error) { SetStatus(Category(error)); }
        finally
        {
            _refreshing = false;
            var queued = _pendingState.OrderBy(message => message.Sequence).ToArray(); _pendingState.Clear();
            foreach (var message in queued) await ReceiveStateAsync(message);
            if (_resnapshot && Ready && IsEnabled) { _resnapshot = false; await RefreshAsync(); }
        }
    }

    private async Task EventAsync(string type, string? control = null, string? value = null)
    {
        if (!IsEnabled || !Ready && type != "hidden") return;
        long generation = type is "edit" or "select" or "click" ? ++_generation : _generation;
        try
        {
            var reply = await _session.PageMessageAsync(new(_contribution, _instance, type, control, value, generation));
            if (generation == _generation && IsEnabled && reply.Sequence >= _sequence && type is "edit" or "select" or "click")
            { ApplySnapshot(reply.Payload as JsonObject ?? new()); _sequence = Math.Max(_sequence, reply.Sequence); }
        }
        catch (Exception error) { if (generation == _generation) SetStatus(Category(error)); }
    }

    private void State(PluginMessage message) => Dispatcher.InvokeAsync(async () => await ReceiveStateAsync(message));
    private async Task ReceiveStateAsync(PluginMessage message)
    {
        if (!IsEnabled || message.PageInstanceId != _instance || message.Sequence <= _sequence) return;
        if (_refreshing) { if (_pendingState.Count < 256) _pendingState.Add(message); else _resnapshot = true; return; }
        bool gap = message.Sequence != _sequence + 1;
        _sequence = message.Sequence;
        if (message.Generation != _generation) return;
        if (gap) { await RefreshAsync(); return; }
        if (message.Payload is not JsonArray changes) return;
        foreach (var change in changes.OfType<JsonObject>())
        {
            var id = change["id"]?.GetValue<string>();
            if (id is null || !_controls.TryGetValue(id, out var element)) continue;
            if (change["enabled"] is JsonValue enabled && enabled.TryGetValue<bool>(out var choice)) element.IsEnabled = choice;
            ApplyPresentation(id, change["tone"], change["visible"]);
            if (change["value"] is JsonValue value && value.TryGetValue<string>(out var text)) SetValue(element, text, change["append"]?.GetValue<bool>() == true);
        }
    }
    private void ApplySnapshot(JsonObject snapshot)
    {
        foreach (var id in _controls.Keys) ApplyPresentation(id, snapshot["$tones"]?[id], snapshot["$visible"]?[id]);
        if (snapshot["$enabled"] is JsonObject enabled)
            foreach (var (id, value) in enabled)
                if (_controls.TryGetValue(id, out var control) && value is JsonValue scalar && scalar.TryGetValue<bool>(out var choice)) control.IsEnabled = choice;
        foreach (var (id, value) in snapshot)
            if (_controls.TryGetValue(id, out var element) && value is JsonValue scalar && scalar.TryGetValue<string>(out var text)) SetValue(element, text, false);
    }
    private void SetValue(FrameworkElement element, string value, bool append)
    {
        _applying = true;
        try
        {
            switch (element)
            {
                case SecretEditor secret: secret.SetValue(value); break;
                case TextBox text:
                    if (append) { int start = text.SelectionStart, length = text.SelectionLength; double offset = text.VerticalOffset; text.AppendText(value); text.Select(start, length); text.ScrollToVerticalOffset(offset); }
                    else if (text.Text != value) { int start = text.SelectionStart, length = text.SelectionLength; double offset = text.VerticalOffset; text.Text = value; text.Select(Math.Min(start, value.Length), Math.Min(length, Math.Max(0, value.Length - start))); text.ScrollToVerticalOffset(offset); }
                    break;
                case ComboBox select: if (select.SelectedItem?.ToString() != value) select.SelectedItem = value; break;
                case TextBlock label: if (label.Text != value) label.Text = value; break;
                case Button button when _declarations.TryGetValue(AutomationProperties.GetAutomationId(button), out var declaration) && declaration.Icon is not null:
                    button.ToolTip = value; AutomationProperties.SetName(button, value); break;
                case Button button: if (button.Content?.ToString() != value) button.Content = value; break;
                case System.Windows.Shapes.Ellipse dot: dot.ToolTip = value; AutomationProperties.SetName(dot, value); break;
            }
        }
        finally { _applying = false; }
    }
    private void SetStatus(string value) { _status.Text = value; _status.Visibility = value.Length == 0 ? Visibility.Collapsed : Visibility.Visible; }
    private static string Category(Exception error) => error is PluginException fault ? fault.Code : "plugin-page-failed";
    private sealed class PageCommand(Action execute) : ICommand
    { public bool CanExecute(object? parameter) => true; public void Execute(object? parameter) => execute(); public event EventHandler? CanExecuteChanged { add { } remove { } } }
}
