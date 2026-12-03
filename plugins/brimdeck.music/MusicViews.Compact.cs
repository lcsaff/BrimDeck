using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Data;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;

namespace BrimDeck.Music;

public sealed partial class MusicPlugin
{
    private sealed partial class MusicCompactPanel(DeckSettings options, double scale) : StackPanel, IDesktopCompactView, IDesktopCompactLeadingView
    {
        private double _columnWidth, _lastPreferred = -1, _lastLeading = -1;
        private Image? _cover, _leading;
        private MusicMarquee? _title;
        private bool _motion;
        public event EventHandler? CompactMetricsChanged;
        internal void ConfigureTitle(MusicMarquee title, bool motion) { _title = title; _motion = motion; }
        public FrameworkElement? LeadingCompactView
        {
            get
            {
                if (_leading is not null) return _leading;
                _cover = Children.OfType<Image>().FirstOrDefault();
                if (_cover is null) return null;
                _leading = new Image { Width = CompactGeometry.Whole(20 * scale), Height = CompactGeometry.Whole(20 * scale),
                    Stretch = Stretch.UniformToFill, VerticalAlignment = VerticalAlignment.Center, Clip = _cover.Clip?.CloneCurrentValue() };
                _leading.SetBinding(Image.SourceProperty, new Binding(nameof(Image.Source)) { Source = _cover });
                _leading.SetBinding(VisibilityProperty, new Binding(nameof(Visibility)) { Source = _cover });
                RenderOptions.SetBitmapScalingMode(_leading, BitmapScalingMode.HighQuality);
                // Keep the source and its bindings under the mounted business root.
                // Its mirror is independently arranged before every other region.
                _cover.Width = _cover.Height = 0; _cover.Margin = new Thickness(0);
                return _leading;
            }
        }
        public DesktopCompactMetrics LeadingCompactMetrics => new(
            _cover is { Source: not null, Visibility: Visibility.Visible } ? CompactGeometry.Whole(20 * scale) : 0,
            _cover is { Source: not null, Visibility: Visibility.Visible } ? CompactGeometry.Whole(20 * scale) : 0,
            CompactGeometry.Whole(20 * scale), ColumnPreferredWidth: CompactGeometry.Whole(20 * scale), CenteredInk: true);
        public DesktopCompactMetrics CompactMetrics
        {
            get
            {
                var title = _title is { Visibility: Visibility.Visible, Text.Length: > 0 } active ? active : null;
                var cover = Children.OfType<Image>().FirstOrDefault(image => image.Visibility == Visibility.Visible && image.Source != null);
                double coverWidth = cover == null || _leading != null ? 0 : cover.Width + CompactGeometry.Gap(scale);
                double other = Children.OfType<FrameworkElement>().Where(child => child is not MusicMarquee and not Image and not WrapPanel && child.Visibility == Visibility.Visible)
                    .Sum(child => child.DesiredSize.Width);
                double textWidth = title == null ? 0 : CompactGeometry.Whole(CompactMusicLayout.TextSlot * scale);
                bool follow = title != null && (options.MusicText == CompactMusicText.Lyrics ? options.MusicLyricAutoWidth : options.MusicTitleAutoWidth);
                if (follow && title != null)
                {
                    var font = new Typeface(title.PanelFont, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
                    textWidth = CompactMusicLayout.FollowSlot(CompactText.Width(title.Text, font, title.FontSize, VisualTreeHelper.GetDpi(this).PixelsPerDip), scale);
                }
                double preferred = coverWidth + other + textWidth;
                if (title == null && coverWidth > 0) preferred -= CompactGeometry.Gap(scale);
                double minimum = coverWidth + other + (title == null ? 0 : 18 * scale);
                if (title == null && coverWidth > 0) minimum -= CompactGeometry.Gap(scale);
                return new(preferred, minimum, CompactGeometry.Whole(24 * scale), FlexibleText: title != null,
                    ColumnPreferredWidth: Math.Max(36 * scale, cover?.Width ?? other), CenteredInk: title is not null);
            }
        }
        protected override Size MeasureOverride(Size availableSize)
        {
            double room = _columnWidth > 0 ? _columnWidth : availableSize.Width;
            if (_title is { } title)
            {
                double fixedWidth = Orientation == Orientation.Vertical ? 0 : Children.OfType<FrameworkElement>()
                    .Where(child => child is not MusicMarquee && child.Visibility == Visibility.Visible).Sum(child =>
                    { child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); return child.DesiredSize.Width; });
                double textRoom = double.IsFinite(room) ? Math.Max(0, room - fixedWidth) : Math.Max(0, CompactMetrics.PreferredWidth - fixedWidth);
                title.Width = textRoom;
                title.SetScrolling(_motion && textRoom >= CompactMusicLayout.MinimumText * scale);
            }
            var measured = base.MeasureOverride(availableSize);
            RefreshCompactMetrics();
            return measured;
        }
        internal void RefreshCompactMetrics()
        {
            double preferred = CompactMetrics.PreferredWidth, leading = LeadingCompactMetrics.PreferredWidth;
            if (Math.Abs(preferred - _lastPreferred) > .01 || Math.Abs(leading - _lastLeading) > .01)
            { _lastPreferred = preferred; _lastLeading = leading; CompactMetricsChanged?.Invoke(this, EventArgs.Empty); }
        }
        public void ArrangeCompactColumn(double width, Func<FrameworkElement, DesktopCompactMetrics, FrameworkElement> viewport)
        {
            _columnWidth = width; Orientation = Orientation.Vertical; Width = width;
            bool first = true;
            foreach (var child in Children.OfType<FrameworkElement>())
            {
                if (child.Visibility != Visibility.Visible || child is WrapPanel || ReferenceEquals(child, _cover)) continue;
                child.Margin = new Thickness(0, first ? 0 : CompactGeometry.Gap(scale), 0, 0);
                child.HorizontalAlignment = HorizontalAlignment.Center; first = false;
            }
        }
    }
}
