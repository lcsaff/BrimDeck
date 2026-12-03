using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using BrimDeck.DesktopContracts;

namespace BrimDeck.Clock;

internal static class ClockToolbar
{
    internal static FrameworkElement Create(DesktopViewRequest request)
    {
        var text = new TextBlock { FontFamily = request.PanelFont, FontSize = 12 * request.Scale,
            Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(request.Palette["textTertiary"].ToString())),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false };
        var timer = new DispatcherTimer(DispatcherPriority.Background);
        void Update()
        {
            var now = request.PreviewTime ?? DateTime.Now;
            text.Text = now.ToString("HH:mm");
            timer.Interval = TimeSpan.FromMilliseconds(60050 - now.Second * 1000 - now.Millisecond);
        }
        timer.Tick += (_, _) => Update();
        text.Loaded += (_, _) => { Update(); if (request.PreviewTime is null) timer.Start(); };
        text.Unloaded += (_, _) => timer.Stop();
        text.IsVisibleChanged += (_, _) => { if (text.IsVisible) { Update(); if (request.PreviewTime is null) timer.Start(); } else timer.Stop(); };
        Update();
        return text;
    }
}
