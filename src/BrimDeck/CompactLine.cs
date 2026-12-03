using System.Windows.Controls;

namespace BrimDeck;

internal static class CompactLine
{
    private static readonly DesktopContracts.CompactLineMetrics Metrics = new(
        () => Fonts.Face(Core.UiFontRole.Panel), () => Fonts.Version);
    public static double Snap(double value, double dpi) => Metrics.Snap(value, dpi);
    public static double Middle(double height, double dpi) => Metrics.Middle(height, dpi);
    public static double Top(double row, double height, double dpi) => Metrics.Top(row, height, dpi);
    public static double TopOfCentred(double row, double height, double dpi) => Metrics.TopOfCentred(row, height, dpi);
    public static double Baseline(double height, double size, double dpi) => Metrics.Baseline(height, size, dpi);
    public static double Above(double middle, double size, double dpi) => Metrics.Above(middle, size, dpi);
    public static double DigitHeight => Metrics.DigitHeight;
    public static void Place(TextBlock text, double baseline) => Metrics.Place(text, baseline);
}
