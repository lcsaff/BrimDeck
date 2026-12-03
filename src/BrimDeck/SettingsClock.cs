using System.Windows;
using BrimDeck.DesktopContracts;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;

using BrimDeck.Core;

namespace BrimDeck;

public sealed partial class SettingsWindow
{
    private readonly Dictionary<CompactStyle, RadioButton> _styleCards = [];

    // The clock's row among the collapsed parts; the switch only turns the clock on or off.
    private Border ClockRow(CompactStyle style, StackPanel rows)
    {
        bool notch = style == CompactStyle.Notch;
        return OptionsPartRow(style, CompactPart.Clock, rows, Loc.T("时间", "Clock"), Loc.T("时间设置", "Clock settings"), S.ShowsClock(style), on =>
        {
            Change(s => { if (notch) s.NotchClock = on; else s.CapsuleClock = on; });
            if (_styleCards.TryGetValue(style, out var card)) card.Content = CompactStylePreview.Create(style, _palette.Dark, on);
        }, ClockOptions(style), new Thickness(16, 14, 16, 0));
    }

    private FrameworkElement ClockOptions(CompactStyle style)
    {
        var provider = _app.Plugins?.GetProvider<IDesktopViewFactory>(ClockViews.SettingsId);
        var request = ClockViews.Request(S, PanelTheme.Main, _app.PreviewDeck.CoverColor, 1) with
        {
            Group = style.ToString(), Controls = new PluginFormControls(this), ProfileId = S.CurrentProfile.ToString()
        };
        return provider?.CreateView(ClockViews.SettingsId, request) ?? new Border();
    }

    private sealed class PluginFormControls(SettingsWindow window) : IDesktopSettingsControls
    {
        public Style Style(string key) => (Style)window.FindResource(key);
        public FrameworkElement Label(string text) => window.TextLine(text, 11.5, window.TextSecondary);
        public Brush Divider => UI.Brush(window.Divider);
        public FrameworkElement Row(string title, FrameworkElement content) => window.Row(title, content);
        public FrameworkElement Toggle(string title, bool value, Action<bool> change) => window.Toggle(title, value, change);
        public FrameworkElement Choice<T>(string title, T value, (T Value, string Label)[] choices, Action<T> change, string group) where T : notnull =>
            window.MusicChoice(title, value, choices, change, group: group, onCard: true);
        public void StylePopup(ComboBox combo) => PopupMotion.Attach(combo);
        public FrameworkElement ColorGlyph(Color color, bool edit) => edit ? Pencil(color) : MusicVisuals.Icon("music", 13, UI.Brush(SwatchInk(color)));
        public void AttachColorPicker(ButtonBase target, Func<string> current, string fallback, Action<string> apply) =>
            window.AttachClockPicker(target, current, fallback, apply);
    }

    private static string ColorName(ClockColor color) => color switch
    {
        ClockColor.Amber => Loc.T("琥珀", "Amber"), ClockColor.Cyan => Loc.T("青色", "Cyan"), ClockColor.Pink => Loc.T("粉色", "Pink"),
        ClockColor.Lime => Loc.T("柠檬绿", "Lime"), ClockColor.Gradient => Loc.T("渐变", "Gradient"), ClockColor.Cover => Loc.T("跟随封面", "Cover color"),
        ClockColor.Custom => Loc.T("自定义颜色", "Custom color"), _ => Loc.T("主题默认色", "Theme default")
    };
    private static readonly Color SampleCover = Color.FromRgb(0xE0, 0xA4, 0x8C);
    // A mark over a swatch (the cover's note, the custom color's pencil): dark on light colors and light on dark ones.
    private static string SwatchInk(Color under) => .2126 * under.R + .7152 * under.G + .0722 * under.B > 150 ? "#B3202027" : "#E6FFFFFF";
    // A pencil over the custom color marks it as editable.
    private static FrameworkElement Pencil(Color under)
    {
        var path = new Path { Data = Geometry.Parse("M 4,20 L 5,15.5 L 15.5,5 L 19,8.5 L 8.5,19 Z M 13.5,7 L 17,10.5"), Stroke = UI.Brush(SwatchInk(under)),
            StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
        var canvas = new Canvas { Width = 24, Height = 24 }; canvas.Children.Add(path);
        return new Viewbox { Width = 12, Height = 12, Child = canvas, IsHitTestVisible = false };
    }
    // Opens the color picker under the button with the color as it is when clicked; "默认" restores the fallback.
    private void AttachClockPicker(ButtonBase target, Func<string> current, string fallback, Action<string> apply)
    {
        var popup = new Popup { PlacementTarget = target, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true, VerticalOffset = 4 };
        popup.Opened += (_, _) => target.IsHitTestVisible = false;
        PopupMotion.Attach(popup);
        popup.Closed += (_, _) => target.IsHitTestVisible = true;
        target.Click += (_, _) =>
        {
            var color = current();
            popup.Child = ColorPicker(color, string.Equals(color, fallback, StringComparison.OrdinalIgnoreCase), value => { popup.IsOpen = false; PopupMotion.AfterClose(() => apply(value.Length > 0 ? value : fallback)); });
            popup.IsOpen = true;
        };
    }
}
