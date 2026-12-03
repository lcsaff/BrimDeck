using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BrimDeck.Music;

internal static partial class Program
{
    private static void VisualRegressionChecks()
    {
        var assembly = typeof(MusicPlugin).Assembly;
        var snapshot = assembly.GetType("BrimDeck.Music.PageHandover", true)!
            .GetMethod("Snapshot", BindingFlags.Public | BindingFlags.Static)!;
        foreach (var (monitor, scale) in new[] { (1.0, 1.5), (1.25, 1.5), (1.5, 1.25) })
        {
            var page = new Border { Width = 120, Height = 40, Background = Brushes.White };
            var host = new Grid { LayoutTransform = new ScaleTransform(scale, scale) };
            host.Children.Add(page);
            host.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            host.Arrange(new Rect(host.DesiredSize));
            var image = (BitmapSource)snapshot.Invoke(null, [page, 120d, 40d, new DpiScale(monitor, monitor)])!;
            Check(image.PixelWidth == (int)Math.Ceiling(120 * monitor * scale) && image.PixelHeight == (int)Math.Ceiling(40 * monitor * scale),
                "the music package captures monitor DPI and panel scale");
            Check(Math.Abs(image.Width - 120) < .01 && Math.Abs(image.Height - 40) < .01,
                "the leaving music page keeps its logical size");
        }
        var type = assembly.GetType("BrimDeck.Music.MusicMarquee", true)!;
        var marquee = Activator.CreateInstance(type)!;
        type.GetProperty("HighContrast")!.SetValue(marquee, true);
        type.GetProperty("HighContrastTertiary")!.SetValue(marquee, Colors.Lime);
        type.GetProperty("Foreground")!.SetValue(marquee, Brushes.Red);
        var faded = (SolidColorBrush)type.GetProperty("KaraokeFaded", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(marquee)!;
        var sweep = (LinearGradientBrush)type.GetProperty("SweepBrush", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(marquee)!;
        Check(faded.Color == Colors.Lime && faded.Color.A == 255, "unsung lyrics use the opaque high contrast text color");
        Check(sweep.GradientStops[^1].Color == Colors.Lime, "the karaoke sweep ends in the same high contrast text color");

        static void Check(bool condition, string name)
        {
            if (!condition) throw new InvalidOperationException(name);
            Console.WriteLine("PASS " + name);
        }
    }
}
