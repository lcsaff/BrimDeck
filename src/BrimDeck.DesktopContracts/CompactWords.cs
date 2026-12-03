using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace BrimDeck.DesktopContracts;

// Shared collapsed-row text. The owning plugin supplies its font and colors.
public sealed class CompactWords : FrameworkElement
{
    private readonly List<Run> _runs = [];
    private sealed record Run(string Text, double Size, FontWeight Weight, Brush Brush, FontFamily Font);
    public CompactWords(string text, double size, string color, FontFamily font, FontWeight? weight = null)
        => Add(text, size, color, font, weight);
    public CompactWords Add(string text, double size, string color, FontFamily font, FontWeight? weight = null)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        brush.Freeze();
        _runs.Add(new(text, size, weight ?? FontWeights.Normal, brush, font));
        InvalidateMeasure(); InvalidateVisual();
        return this;
    }
    public string Text
    {
        get => string.Concat(_runs.Select(run => run.Text));
        set
        {
            if (_runs.Count == 0 || _runs[0].Text == value) return;
            _runs[0] = _runs[0] with { Text = value };
            InvalidateMeasure(); InvalidateVisual();
        }
    }
    public double FontSize => _runs.Count == 0 ? 0 : _runs.Max(run => run.Size);
    public double? Middle { get; set; }
    private static Typeface Face(Run run) => new(run.Font, FontStyles.Normal, run.Weight, FontStretches.Normal);
    private double Dpi => VisualTreeHelper.GetDpi(this).PixelsPerDip;
    public double WordsWidth => _runs.Sum(run => CompactText.Width(run.Text, Face(run), run.Size, Dpi));
    protected override Size MeasureOverride(Size available) => new(WordsWidth,
        double.IsFinite(Height) ? Height : _runs.Count == 0 ? 0 : _runs.Max(run => run.Font.LineSpacing * run.Size));
    protected override void OnRender(DrawingContext drawing)
    {
        double dpi = Dpi, middle = Middle ?? Math.Round(RenderSize.Height * dpi / 2, MidpointRounding.AwayFromZero) / dpi, x = 0;
        foreach (var run in _runs)
            x += CompactText.Draw(drawing, this, run.Text, Face(run), run.Size, run.Brush, x, middle, dpi);
    }
}

// A mark occupies the same midline as its neighboring text at every display scale.
public sealed class CompactMark : Decorator
{
    public CompactMark(FrameworkElement child, double height)
    {
        Child = child; Height = height; Width = child.Width;
        UseLayoutRounding = false;
    }
    protected override Size MeasureOverride(Size constraint)
    {
        Child?.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
        return new(Child?.DesiredSize.Width ?? 0, Height);
    }
    protected override Size ArrangeOverride(Size size)
    {
        if (Child is not null)
        {
            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            double middle = Math.Round(size.Height * dpi / 2, MidpointRounding.AwayFromZero) / dpi;
            Child.Arrange(new Rect(0, middle - Child.DesiredSize.Height / 2, Child.DesiredSize.Width, Child.DesiredSize.Height));
        }
        return size;
    }
}
