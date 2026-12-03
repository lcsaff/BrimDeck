using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace BrimDeck;

// Common panel text, icons, buttons and segmented controls.
internal static class PanelDrawing
{
    public static TextBlock Words(string text, double size, double line, string color, FontWeight? weight = null, bool wrap = false)
    {
        var block = new TextBlock
        {
            Text = text, FontFamily = UI.PanelFont, FontSize = size, Foreground = UI.Brush(color), FontWeight = weight ?? FontWeights.Normal,
            LineHeight = line, LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis
        };
        Typography.SetNumeralAlignment(block, FontNumeralAlignment.Tabular);
        return block;
    }

    // A 24 unit drawing shown at size, stroked as the page switch's icons are.
    public static Viewbox Icon(string data, double size, string color, double stroke = 1.65)
    {
        var path = new Path { Data = Geometry.Parse(data), Stroke = UI.Brush(color), StrokeThickness = stroke, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round };
        var canvas = new Canvas { Width = 24, Height = 24 };
        canvas.Children.Add(path);
        return new Viewbox { Width = size, Height = size, Child = canvas, IsHitTestVisible = false };
    }

    // The color at opacity times its own.
    public static string Tint(string color, double opacity)
    {
        var c = (Color)ColorConverter.ConvertFromString(color);
        return Color.FromArgb((byte)Math.Round(c.A * Math.Clamp(opacity, 0, 1)), c.R, c.G, c.B).ToString(CultureInfo.InvariantCulture);
    }

    // An opaque color share of the way from under to over: the block view's blocks, which the "now" line runs under.
    public static string Mix(string under, string over, double share)
    {
        var a = (Color)ColorConverter.ConvertFromString(under);
        var b = (Color)ColorConverter.ConvertFromString(over);
        byte Part(byte x, byte y) => (byte)Math.Round(x + (y - x) * share);
        return Color.FromRgb(Part(a.R, b.R), Part(a.G, b.G), Part(a.B, b.B)).ToString(CultureInfo.InvariantCulture);
    }

    public static double Width(string text, double size, FontWeight? weight = null)
        => new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(UI.PanelFont, FontStyles.Normal, weight ?? FontWeights.Normal, FontStretches.Normal),
            size, Brushes.White, 1).WidthIncludingTrailingWhitespace;

    // A button that draws only its content; hover and press are the caller's (paint gets over and down).
    public static Button Bare(object content, string name, Action click, Action<bool, bool>? paint = null)
    {
        var button = new Button
        {
            Content = content, Cursor = Cursors.Hand, Focusable = false, Background = Brushes.Transparent,
            Template = new ControlTemplate(typeof(Button)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) }
        };
        AutomationProperties.SetName(button, name);
        if (paint is not null)
        {
            Feedback.SetOwnHover(button, true);
            bool over = false, down = false;
            button.MouseEnter += (_, _) => paint(over = true, down);
            button.MouseLeave += (_, _) => paint(over = false, down = false);
            button.PreviewMouseLeftButtonDown += (_, _) => paint(over, down = true);
            button.PreviewMouseLeftButtonUp += (_, _) => paint(over, down = false);
        }
        button.Click += (_, e) => { e.Handled = true; click(); };
        button.MouseRightButtonUp += (_, e) => e.Handled = true;
        return button;
    }

    // A face with a fill that changes under the pointer. rest: its fill at rest, or transparent; hover: its fill under the pointer,
    // by default the hover fill on a bare face and the selected fill on a filled one. Pressed, it takes the pressed fill.
    public static Button Face(PanelLook look, FrameworkElement child, string name, Action click, double height, double radius, Thickness padding, string? rest = null, string? hover = null)
    {
        var face = new Border { Height = height, CornerRadius = new CornerRadius(look.Corner(radius)), Padding = padding, Child = child, Background = rest is null ? Brushes.Transparent : UI.Brush(rest) };
        string over = hover ?? (rest is null ? look.Hex("hover") : look.FillSelected);
        var button = Bare(face, name, click, (on, down) =>
            face.Background = down ? UI.Brush(look.Hex("pressed")) : on ? UI.Brush(over) : rest is null ? Brushes.Transparent : UI.Brush(rest));
        button.IsEnabledChanged += (_, _) => button.Opacity = button.IsEnabled ? 1 : .4;
        return button;
    }

    // A small icon button (24 x 20, the icon at 13): the month's arrows, a to-do's actions.
    public static Button IconButton(PanelLook look, string data, string name, Action click, double width = 24, double height = 20, double icon = 13)
    {
        var glyph = Icon(data, icon, look.Secondary);
        glyph.HorizontalAlignment = HorizontalAlignment.Center; glyph.VerticalAlignment = VerticalAlignment.Center;
        // In the exact middle, not moved to a whole pixel (CentredIcon).
        glyph.UseLayoutRounding = false;
        var grid = new Grid { Width = width, Children = { glyph } };
        var button = Face(look, grid, name, click, height, 6, new Thickness(0));
        button.ToolTip = name;
        return button;
    }

    // A capsule button of the forms (24 high): the fill (over the form's own), or the text color for the main one.
    public static Button Pill(PanelLook look, string text, Action click, bool main = false, bool danger = false)
    {
        string fill = main ? look.Primary : look.Fill;
        var label = Label(text, 12, main ? look.Hex("surface") : danger ? look.Hex("danger") : look.Primary, FontWeights.SemiBold);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        var face = new Border { Height = 24, CornerRadius = new CornerRadius(look.Corner(12)), Padding = new Thickness(12, 0, 12, 0), Background = UI.Brush(fill), Child = label };
        label.FitHeight(face, 24);
        var button = Bare(face, text, click, (over, down) =>
        {
            if (main) face.Opacity = down ? .76 : over ? .88 : 1;
            else face.Background = UI.Brush(down ? look.Hex("pressed") : over ? look.FillSelected : fill);
        });
        button.IsEnabledChanged += (_, _) => { button.Opacity = button.IsEnabled ? 1 : .4; button.Cursor = button.IsEnabled ? Cursors.Hand : Cursors.Arrow; };
        return button;
    }

    // A button's words, centred top to bottom in the height they are given by their letters as drawn (InkCentredText), whatever
    // the font and display scale. Words centres its line box instead, and the panel font's Chinese sits about 1 DIP low in it.
    // The text keeps the font's own line height: InkCentredText measures the letters in that line.
    public static InkCentredText Label(string text, double size, string color, FontWeight? weight = null)
    {
        var block = new TextBlock { Text = text, FontFamily = UI.PanelFont, FontSize = size, Foreground = UI.Brush(color), FontWeight = weight ?? FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis };
        Typography.SetNumeralAlignment(block, FontNumeralAlignment.Tabular);
        return new InkCentredText(block) { VerticalAlignment = VerticalAlignment.Stretch };
    }

    // An icon beside a Label: centred top to bottom exactly, not moved to a whole device pixel, so that its middle meets the
    // middle of the label's letters at any display scale. The icons are drawn centred in their 24 unit box.
    public static Viewbox CentredIcon(string data, double size, string color)
    {
        var icon = Icon(data, size, color);
        icon.VerticalAlignment = VerticalAlignment.Center;
        icon.UseLayoutRounding = false;
        return icon;
    }

    // A label's box is height tall, or one device pixel taller where that leaves the letters exactly in its middle
    // (InkCentredText.FitHeight); words: everything the label may show.
    public static void Fit(Button button, InkCentredText label, double height, params string[] words)
    {
        if (button.Content is FrameworkElement face) label.FitHeight(face, height, words);
    }

    // A segmented switch: a track, and on it the chosen segment's fill. The other segments take no fill under the pointer; their
    // content turns brighter (brighten), so the switch reads as one control. The segments are equally wide, or each as wide as its
    // content with gap between them when fit (the notices page's source filter, whose words differ in length).
    //
    // The fill lies under the segments and is placed on the chosen one once they are laid out. from: the segment chosen before,
    // when the switch is drawn anew for another choice (the page draws its head again on each choice); the fill then glides from
    // it to the chosen one, as the panel's page switch does (Soft.Choose, Soft.Follow), unless animate is false.
    public static Border Segments(PanelLook look, IReadOnlyList<Button> segments, int chosen, int? from, bool animate, bool fit = false, double gap = 0)
    {
        Panel row = fit ? new StackPanel { Orientation = Orientation.Horizontal } : new UniformGrid { Rows = 1 };
        for (int i = 0; i < segments.Count; i++)
        {
            if (fit && i > 0) segments[i].Margin = new Thickness(gap, 0, 0, 0);
            row.Children.Add(segments[i]);
        }
        var shift = new TranslateTransform();
        var fill = new Border { Background = UI.Brush(look.FillSelected), CornerRadius = new CornerRadius(look.Corner(SegmentRadius)), HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Stretch, RenderTransform = shift, IsHitTestVisible = false, Visibility = Visibility.Hidden };
        bool placed = false;
        row.SizeChanged += (_, _) => Place();
        foreach (var segment in segments) segment.SizeChanged += (_, _) => Place();
        return new Border { Background = UI.Brush(look.Hex("switchFill")), CornerRadius = new CornerRadius(look.Corner(SegmentRadius + SegmentInset)), Padding = new Thickness(SegmentInset),
            Child = new Grid { Children = { fill, row } }, VerticalAlignment = VerticalAlignment.Center };

        // When the segments are laid out or change size (their words change with the counts): the fill takes the chosen one's place.
        void Place()
        {
            if (chosen < 0 || chosen >= segments.Count || segments[chosen] is not { ActualWidth: > 0 } target) return;
            double x = target.TranslatePoint(new Point(), row).X;
            if (placed && Math.Abs(shift.X - x) < .01 && Math.Abs(fill.Width - target.ActualWidth) < .01) return;
            fill.Width = target.ActualWidth;
            if (!placed && from is int was && was != chosen && was >= 0 && was < segments.Count && animate)
            {
                shift.X = segments[was].TranslatePoint(new Point(), row).X;
                Soft.Glide(shift, TranslateTransform.XProperty, x, true, Soft.Choose);
                // Segments of their own widths: the fill takes the new width on the way, from the one it leaves.
                if (fit && segments[was].ActualWidth > 0)
                {
                    fill.Width = segments[was].ActualWidth;
                    Soft.Glide(fill, FrameworkElement.WidthProperty, target.ActualWidth, true, Soft.Choose);
                }
            }
            else if (!placed || shift.HasAnimatedProperties == false) shift.X = x;
            placed = true;
            fill.Visibility = Visibility.Visible;
        }
    }

    public static Button Segment(PanelLook look, FrameworkElement content, string name, bool on, Action click, Action<bool> brighten, double height, Thickness padding)
    {
        content.HorizontalAlignment = HorizontalAlignment.Center;
        var face = new Border { Height = height, CornerRadius = new CornerRadius(look.Corner(SegmentRadius)), Padding = padding, Child = content, Background = Brushes.Transparent };
        var button = Bare(face, name, on ? () => { } : click, (over, down) =>
        {
            if (on) return;
            brighten(over);
            face.Opacity = down ? .6 : 1;
        });
        if (on) button.Cursor = Cursors.Arrow;
        return button;
    }

    private const double SegmentRadius = 6, SegmentInset = 2;

    public const string Chevron = "m6 9 6 6 6-6", Left = "m15 18-6-6 6-6", Right = "m9 18 6-6-6-6", Plus = "M5 12h14M12 5v14";
}
