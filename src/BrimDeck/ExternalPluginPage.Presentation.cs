using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using BrimDeck.PluginSdk;
using Loc = BrimDeck.Core.Loc;

namespace BrimDeck;

internal sealed partial class ExternalPluginPage
{
    private PanelLook? _look;
    private SettingsPalette? _settingsPalette;
    private readonly Dictionary<string, string> _tones = [];

    internal void UpdatePresentation(PanelLook? look, SettingsPalette? settingsPalette = null)
    {
        _look = look ?? _look ?? PanelTheme.Main;
        _settingsPalette = settingsPalette;
        string primary = settingsPalette?.Primary ?? _look.Primary;
        string muted = settingsPalette?.Secondary ?? _look.Secondary;
        void Brush(string key, string color) => Resources[key] = UI.Brush(color);
        Brush("ExternalText", primary); Brush("ExternalMuted", muted);
        Brush("ExternalPositive", settingsPalette?.Positive ?? _look.Hex("success"));
        Brush("ExternalNegative", settingsPalette?.Negative ?? _look.Hex("danger"));
        Brush("ExternalDivider", settingsPalette?.Divider ?? _look.Hairline);
        Brush("ExternalInput", settingsPalette?.Input ?? _look.Hex("surface"));
        Brush("ExternalBorder", settingsPalette?.Border ?? _look.Outline);
        Brush("ExternalSurface", settingsPalette?.Surface ?? _look.Hex("surface"));
        Brush("ExternalHover", settingsPalette?.Inset ?? _look.Hex("hover"));
        Brush("ExternalSelection", settingsPalette?.Inset ?? _look.FillSelected);
        SetResourceReference(TextElement.ForegroundProperty, "ExternalText");
        foreach (var (id, element) in _controls) SetTone(element, _tones.GetValueOrDefault(id, "neutral"));
    }

    private FrameworkElement CreatePresented(PluginControl control)
    {
        FrameworkElement element;
        switch (control.Kind)
        {
            case "columns": element = Columns(control); break;
            case "row":
                var row = new ControlRow(control.Variant == "toolbar") { Tag = control.Variant, ClipToBounds = true };
                foreach (var child in control.Children ?? []) row.Children.Add(Create(child));
                if (control.Variant == "toolbar")
                { var border = new Border { Child = row, BorderThickness = new Thickness(0, 0, 0, 1) }; border.SetResourceReference(BorderBrushProperty, "ExternalDivider"); element = border; }
                else element = row;
                element.Tag = control.Variant;
                break;
            case "group" when control.Variant == "icon-badge":
                var mark = new Grid { Width = 20, Height = 20, ClipToBounds = false, Margin = new Thickness(3, 0, 8, 0) };
                mark.Children.Add(Icon(control.Icon!));
                foreach (var child in control.Children ?? [])
                {
                    var dot = Create(child); dot.HorizontalAlignment = HorizontalAlignment.Right; dot.VerticalAlignment = VerticalAlignment.Top;
                    dot.Margin = new Thickness(0, -1, -1, 0); mark.Children.Add(dot);
                }
                element = mark; break;
            case "group":
                var group = new StackPanel();
                if (control.Label is { } title && control.LabelMode != "accessible")
                    group.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 16, 0, 18) });
                foreach (var child in control.Children ?? []) group.Children.Add(Create(child));
                element = group;
                if (control.Variant == "section")
                {
                    var section = new Border { Child = group, Padding = new Thickness(0, 0, 0, 20), Margin = new Thickness(0, 0, 0, 8), BorderThickness = new Thickness(0, 0, 0, 1) };
                    section.SetResourceReference(BorderBrushProperty, "ExternalDivider"); element = section;
                }
                break;
            case "input" when control.Secret:
                element = new SecretEditor(control, value => { if (!_applying) _ = EventAsync("edit", control.Id, value); }); break;
            case "input":
            case "output":
                bool editor = control.Variant == "editor";
                var text = new PresentationTextBox(editor) { Text = control.Value ?? "", IsReadOnly = control.Kind == "output", AcceptsReturn = control.Multiline || editor,
                    TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                    FontSize = 14, Padding = editor ? new Thickness(16, 14, 16, 14) : new Thickness(11, 9, 11, 9), MinHeight = editor ? 0 : 38,
                    BorderThickness = editor ? new Thickness(0) : new Thickness(1), VerticalContentAlignment = VerticalAlignment.Top };
                text.SetResourceReference(Control.BackgroundProperty, editor ? "ExternalSurface" : "ExternalInput");
                text.SetResourceReference(StyleProperty, "ExternalTextBox");
                text.SetResourceReference(Control.BorderBrushProperty, "ExternalBorder");
                TextBlock.SetLineHeight(text, 25.2);
                if (!text.IsReadOnly) text.TextChanged += async (_, _) => { if (!_applying) await EventAsync("edit", control.Id, text.Text); };
                text.GotKeyboardFocus += async (_, _) => await EventAsync("focus", control.Id);
                if (control.Variant == "hotkey")
                {
                    text.MinWidth = 150; text.HorizontalContentAlignment = HorizontalAlignment.Center;
                    text.PreviewKeyDown += (_, args) =>
                    {
                        if (args.Key is Key.Tab or Key.Escape) return;
                        args.Handled = true; var key = args.Key == Key.System ? args.SystemKey : args.Key;
                        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return;
                        if (FormatHotkey(key, Keyboard.Modifiers) is { } gesture) text.Text = gesture;
                    };
                }
                element = text; break;
            case "select":
                var select = new ComboBox { ItemsSource = control.Items ?? [], SelectedItem = control.Value, FontSize = 13, MinHeight = 30,
                    Padding = new Thickness(4, 2, 4, 2), MinWidth = 85, BorderThickness = new Thickness(0) };
                select.SelectionChanged += async (_, _) => { if (!_applying) await EventAsync("select", control.Id, select.SelectedItem?.ToString()); };
                select.SetResourceReference(Control.BackgroundProperty, "ExternalSurface");
                select.SetResourceReference(StyleProperty, "ExternalSelect");
                element = select; break;
            case "button":
                var button = new Button { Padding = new Thickness(7), MinHeight = 30, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                    Content = control.Icon is { } icon ? Icon(icon) : control.Label ?? control.Id, ToolTip = control.Label ?? control.Id };
                if (control.Icon is not null && control.Variant != "icon" && control.LabelMode != "accessible")
                {
                    var action = new StackPanel { Orientation = Orientation.Horizontal };
                    var graphic = (FrameworkElement)button.Content; button.Content = null;
                    action.Children.Add(graphic);
                    action.Children.Add(new TextBlock { Text = control.Label ?? control.Id, Margin = new Thickness(7, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
                    button.Content = action;
                }
                if (control.Variant == "icon") { button.Width = 32; button.Height = 32; }
                button.SetResourceReference(StyleProperty, "ExternalButton");
                button.Click += async (_, _) => await EventAsync("click", control.Id);
                if (control.Gesture is { } gesture)
                {
                    try { InputBindings.Add(new KeyBinding(new PageCommand(() => { if (button.IsEnabled && button.IsVisible) _ = EventAsync("click", control.Id); }), (KeyGesture)new KeyGestureConverter().ConvertFromString(gesture)!)); }
                    catch (NotSupportedException) { }
                }
                element = button; break;
            case "status" when control.Variant == "dot": element = new Ellipse { Width = 5, Height = 5, ToolTip = control.Value ?? control.Label }; break;
            default: element = new TextBlock { Text = control.Value ?? control.Label ?? "", TextWrapping = TextWrapping.Wrap }; break;
        }
        _declarations.Add(control.Id, control); _controls.Add(control.Id, element);
        AutomationProperties.SetAutomationId(element, control.Id);
        AutomationProperties.SetName(element, control.Label ?? control.Id);
        if (element is TextBlock status) status.SetBinding(AutomationProperties.NameProperty, new System.Windows.Data.Binding(nameof(TextBlock.Text)) { Source = status });
        if (control.Description is { } help) AutomationProperties.SetHelpText(element, help);
        SetTone(element, "neutral");
        if (control.Kind is not ("columns" or "row") && control.Variant is not ("editor" or "dot" or "icon-badge")) element.Margin = new Thickness(2, 0, 2, 0);
        element.VerticalAlignment = control.Variant == "editor" || control.Kind == "columns" ? VerticalAlignment.Stretch : VerticalAlignment.Center;
        element.HorizontalAlignment = control.Alignment switch { "end" => HorizontalAlignment.Right, "stretch" => HorizontalAlignment.Stretch, _ => HorizontalAlignment.Left };
        if (control.Alignment is null or "stretch" && (control.Kind is "columns" or "group" || control.Variant == "editor" || control.Kind == "row" && control.Variant != "trailing")) element.HorizontalAlignment = HorizontalAlignment.Stretch;
        FrameworkElement host = element;
        bool label = control.Label is not null && control.LabelMode != "accessible" && control.Kind is "input" or "output" or "select";
        if (label || control.Description is not null || control.Placeholder is not null && element is TextBox)
        {
            var fields = new Grid();
            fields.RowDefinitions.Add(new() { Height = GridLength.Auto });
            fields.RowDefinitions.Add(new() { Height = control.Variant == "editor" ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
            fields.RowDefinitions.Add(new() { Height = GridLength.Auto });
            FrameworkElement input = element;
            if (control.Placeholder is { } placeholder && element is TextBox box)
            {
                var overlay = new Grid(); overlay.Children.Add(element);
                var hint = new TextBlock { Text = placeholder, Margin = box.Padding, IsHitTestVisible = false, TextWrapping = TextWrapping.Wrap };
                hint.SetResourceReference(TextBlock.ForegroundProperty, "ExternalMuted");
                void Hint() => hint.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                box.TextChanged += (_, _) => Hint(); Hint(); overlay.Children.Add(hint); input = overlay;
            }
            Grid.SetRow(input, 1); fields.Children.Add(input);
            if (control.Description is { } description)
            { var helpText = new TextBlock { Text = description, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 7, 2, 0) }; helpText.SetResourceReference(TextBlock.ForegroundProperty, "ExternalMuted"); Grid.SetRow(helpText, 2); fields.Children.Add(helpText); }
            if (label && _layout == "settings-form")
            {
                var field = new Grid { Margin = new Thickness(0, 0, 0, 18) }; field.ColumnDefinitions.Add(new() { Width = new GridLength(120) }); field.ColumnDefinitions.Add(new());
                field.Children.Add(new TextBlock { Text = control.Label, Margin = new Thickness(0, 10, 8, 0), TextWrapping = TextWrapping.Wrap });
                Grid.SetColumn(fields, 1); field.Children.Add(fields); host = field;
                element.HorizontalAlignment = HorizontalAlignment.Stretch;
            }
            else
            { if (label) fields.Children.Add(new TextBlock { Text = control.Label, Margin = new Thickness(2, 0, 2, 5) }); host = fields; }
        }
        _hosts.Add(control.Id, host);
        return host;
    }

    private void ApplyPresentation(string id, JsonNode? tone, JsonNode? visible)
    {
        if (!_controls.TryGetValue(id, out var element)) return;
        if (tone is JsonValue scalar && scalar.TryGetValue<string>(out var name) && name is "neutral" or "positive" or "negative" or "muted")
        { _tones[id] = name; SetTone(element, name); }
        if (visible is JsonValue flag && flag.TryGetValue<bool>(out var show))
        { element.Visibility = show ? Visibility.Visible : Visibility.Collapsed; if (_hosts.TryGetValue(id, out var host)) host.Visibility = element.Visibility; }
    }
    private static void SetTone(FrameworkElement element, string tone)
    {
        string key = tone switch { "positive" => "ExternalPositive", "negative" => "ExternalNegative", "muted" => "ExternalMuted", _ => "ExternalText" };
        element.SetResourceReference(element is Shape ? Shape.FillProperty : TextElement.ForegroundProperty, key);
    }

    private static string? FormatHotkey(Key key, ModifierKeys modifiers)
    {
        if (key is Key.Back or Key.Delete && modifiers == ModifierKeys.None) return "";
        try { return new KeyGestureConverter().ConvertToString(new KeyGesture(key, modifiers)); }
        catch (NotSupportedException) { return null; }
    }
    private sealed class PresentationTextBox(bool editor):TextBox
    {
        protected override Size MeasureOverride(Size constraint)
        {
            var measured=base.MeasureOverride(constraint);
            return editor&&double.IsPositiveInfinity(constraint.Height)?new Size(measured.Width,182):measured;
        }
    }

    private static FrameworkElement Icon(string name)
    {
        string data = name switch
        {
            "languages" => "M3,5 L15,5 M9,3 L9,5 M5,5 Q6,12 13,15 M13,5 Q12,12 3,16 M14,21 L18,11 L22,21 M16,17 L20,17",
            "arrow-right-left" => "M4,7 L20,7 L16,3 M20,17 L4,17 L8,21",
            "copy" => "M9,8 L20,8 L20,21 L9,21 Z M15,4 L4,4 L4,17",
            "scan-text" => "M8,3 L3,3 L3,8 M16,3 L21,3 L21,8 M3,16 L3,21 L8,21 M21,16 L21,21 L16,21 M8,9 L16,9 M8,12 L16,12 M8,15 L13,15",
            "settings-2" => "M3,6 L7,6 M11,6 L21,6 M3,12 L13,12 M17,12 L21,12 M3,18 L6,18 M10,18 L21,18 M11,6 A2,2 0 1 1 7,6 A2,2 0 1 1 11,6 M17,12 A2,2 0 1 1 13,12 A2,2 0 1 1 17,12 M10,18 A2,2 0 1 1 6,18 A2,2 0 1 1 10,18",
            "eye" => "M2,12 Q12,0 22,12 Q12,24 2,12 Z M15,12 A3,3 0 1 1 9,12 A3,3 0 1 1 15,12",
            "eye-off" => "M3,3 L21,21 M2,12 Q12,0 22,12 M2,12 Q12,24 22,12",
            "radar" => "M12,12 L21,3 M20,7 A9,9 0 1 1 17,4 M16,9 A5,5 0 1 1 14,7 M13,12 A1,1 0 1 1 11,12 A1,1 0 1 1 13,12",
            "plug-zap" => "M6,3 L6,8 M12,3 L12,8 M3,8 L15,8 L15,12 Q15,17 9,17 L9,21 M18,5 L16,10 L21,10 L18,16",
            "shield-check" => "M12,2 L21,6 L20,14 Q18,20 12,22 Q6,20 4,14 L3,6 Z M7,12 L11,16 L17,9",
            _ => throw new ArgumentOutOfRangeException(nameof(name))
        };
        var path = new System.Windows.Shapes.Path { Data = Geometry.Parse(data), Width = 16, Height = 16, Stretch = Stretch.Uniform, StrokeThickness = 1.4, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, IsHitTestVisible = false };
        path.SetResourceReference(Shape.StrokeProperty, "ExternalMuted"); return path;
    }

    private sealed class SecretEditor : Grid
    {
        private readonly PasswordBox _password = new() { Padding = new Thickness(10, 8, 10, 8), MinHeight = 38 };
        private readonly TextBox _plain = new() { Padding = new Thickness(10, 8, 10, 8), MinHeight = 38, Visibility = Visibility.Collapsed };
        private bool _syncing;
        internal SecretEditor(PluginControl control, Action<string> changed)
        {
            ColumnDefinitions.Add(new()); ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            var chrome = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6) };
            chrome.SetResourceReference(Border.BackgroundProperty, "ExternalInput"); chrome.SetResourceReference(Border.BorderBrushProperty, "ExternalBorder");
            Grid.SetColumnSpan(chrome, 2); Children.Add(chrome);
            foreach (var field in new Control[] { _password, _plain })
            { field.Background = Brushes.Transparent; field.BorderThickness = new Thickness(0); field.SetResourceReference(Control.ForegroundProperty, "ExternalText"); AutomationProperties.SetName(field, control.Label ?? control.Id); }
            _plain.SetResourceReference(StyleProperty, "ExternalTextBox");
            _password.SetResourceReference(PasswordBox.CaretBrushProperty, "ExternalText");
            Children.Add(_password); Children.Add(_plain);
            var hint = new TextBlock { Text = control.Placeholder ?? "", IsHitTestVisible = false, Margin = new Thickness(11, 9, 0, 0) };
            hint.SetResourceReference(TextBlock.ForegroundProperty, "ExternalMuted"); Children.Add(hint);
            var reveal = new Button { Content = Icon("eye"), Width = 34, Background = Brushes.Transparent, BorderThickness = new Thickness(0) };
            reveal.SetResourceReference(StyleProperty, "ExternalButton");
            AutomationProperties.SetName(reveal, Loc.T("显示密码", "Show password"));
            reveal.Click += (_, _) =>
            {
                bool show = _plain.Visibility != Visibility.Visible;
                _syncing = true;
                try
                {
                    if (show) _plain.Text = _password.Password; else _password.Password = _plain.Text;
                    _plain.Visibility = show ? Visibility.Visible : Visibility.Collapsed; _password.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
                    if (!show) _plain.Clear();
                }
                finally { _syncing = false; }
                reveal.Content = Icon(show ? "eye-off" : "eye"); AutomationProperties.SetName(reveal, show ? Loc.T("隐藏密码", "Hide password") : Loc.T("显示密码", "Show password"));
                if (show) _plain.Focus(); else _password.Focus();
            };
            _password.PasswordChanged += (_, _) => { hint.Visibility = _password.Password.Length == 0 ? Visibility.Visible : Visibility.Collapsed; if (!_syncing) changed(_password.Password); };
            _plain.TextChanged += (_, _) => { if (!_syncing && _plain.IsVisible) { _syncing = true; _password.Password = _plain.Text; _syncing = false; changed(_plain.Text); } };
            Grid.SetColumn(reveal, 1); Children.Add(reveal);
        }
        internal void SetValue(string value) { _syncing = true; try { _password.Password = value; if (_plain.Visibility == Visibility.Visible) _plain.Text = value; } finally { _syncing = false; } }
    }
}
