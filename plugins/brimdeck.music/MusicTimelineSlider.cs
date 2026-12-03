using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using BrimDeck.Core;
namespace BrimDeck.Music;

public sealed class MusicTimelineSlider : Slider
{
    // The look of the panel this element is drawn in (PanelLook.Of); the main look outside a panel.
    public bool Dark { get; set; } = true;
    public static readonly DependencyProperty BarHeightProperty = DependencyProperty.Register(nameof(BarHeight), typeof(double), typeof(MusicTimelineSlider), new PropertyMetadata(4d));
    public static readonly DependencyProperty BubbleXProperty = DependencyProperty.Register(nameof(BubbleX), typeof(double), typeof(MusicTimelineSlider), new PropertyMetadata(0d));
    public static readonly DependencyProperty BubbleTextProperty = DependencyProperty.Register(nameof(BubbleText), typeof(string), typeof(MusicTimelineSlider), new PropertyMetadata(""));
    public static readonly DependencyProperty BubbleVisibleProperty = DependencyProperty.Register(nameof(BubbleVisible), typeof(Visibility), typeof(MusicTimelineSlider), new PropertyMetadata(Visibility.Collapsed));
    public static readonly DependencyProperty SeekingProperty = DependencyProperty.Register(nameof(Seeking), typeof(bool), typeof(MusicTimelineSlider), new PropertyMetadata(false, StateChanged));
    public double BarHeight { get => (double)GetValue(BarHeightProperty); set => SetValue(BarHeightProperty, value); }
    public double BubbleX { get => (double)GetValue(BubbleXProperty); set => SetValue(BubbleXProperty, value); }
    public string BubbleText { get => (string)GetValue(BubbleTextProperty); set => SetValue(BubbleTextProperty, value); }
    public Visibility BubbleVisible { get => (Visibility)GetValue(BubbleVisibleProperty); set => SetValue(BubbleVisibleProperty, value); }
    public bool Seeking { get => (bool)GetValue(SeekingProperty); set => SetValue(SeekingProperty, value); }
    public double RestHeight { get; set; } = 4;
    public double HoverHeight { get; set; } = 8;
    public double DurationSeconds { get; set; }
    public bool AnimationsEnabled { get; set; }
    public Color Accent { get; set; }
    private readonly SolidColorBrush _fill = new();
    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (_fill is not null && (e.Property == IsMouseOverProperty || e.Property == IsEnabledProperty)) UpdateState();
    }
    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate(); Foreground = _fill;
        // A layout rebuild must start in its final color, not animate from the
        // new brush's transparent white. Animate only subsequent interaction.
        UpdateState(animate: false);
    }
    private static void StateChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((MusicTimelineSlider)d).UpdateState();
    private void UpdateState(bool animate = true)
    {
        animate &= AnimationsEnabled && IsLoaded;
        // Touch and a pen do not hover (motion-review F4); a drag to seek still raises the bar.
        bool active = IsEnabled && (PressFeedback.Hovers((bool)GetValue(IsMouseOverProperty), _touched) || Seeking);
        MusicFeedback.Glide(this, BarHeightProperty, active ? HoverHeight : RestHeight, animate);
        // On a dark surface the hover color is lighter, on a light one darker, so hovering only ever adds contrast.
        bool dark = Dark;
        byte Shift(byte value) => (byte)Math.Round(dark ? value + (255 - value) * .12 : value * .88);
        var color = active ? Color.FromArgb(Accent.A, Shift(Accent.R), Shift(Accent.G), Shift(Accent.B)) : Accent;
        MusicFeedback.Glide(_fill, color, animate);
        Cursor = IsEnabled ? Cursors.Hand : Cursors.Arrow;
        BubbleVisible = active ? Visibility.Visible : Visibility.Collapsed;
        UpdateBubble();
    }
    private bool _touched;
    protected override void OnMouseEnter(MouseEventArgs e) { _touched = e.StylusDevice is not null; base.OnMouseEnter(e); UpdateState(); }
    protected override void OnPreviewMouseDown(MouseButtonEventArgs e) { Source(e); base.OnPreviewMouseDown(e); }
    private void Source(MouseEventArgs e)
    {
        bool touch = e.StylusDevice is not null;
        if (_touched == touch) return;
        _touched = touch; UpdateState();
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Source(e);
        if (Seeking && IsMouseCaptured && Mouse.LeftButton == MouseButtonState.Pressed)
            Value = Math.Clamp(e.GetPosition(this).X / Math.Max(1, ActualWidth), 0, 1);
        UpdateBubble();
    }
    protected override void OnValueChanged(double oldValue, double newValue) { base.OnValueChanged(oldValue, newValue); UpdateBubble(); }
    private void UpdateBubble()
    {
        double x = Math.Clamp(Mouse.GetPosition(this).X, 0, Math.Max(0, ActualWidth));
        double fraction = Seeking ? Value : x / Math.Max(1, ActualWidth);
        if (Seeking) x = ActualWidth * fraction;
        var time = TimeSpan.FromSeconds(Math.Floor(DurationSeconds * fraction));
        BubbleText = time.TotalHours >= 1 ? $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}" : $"{(int)time.TotalMinutes}:{time.Seconds:00}";
        BubbleX = Math.Clamp(x - 26, 0, Math.Max(0, ActualWidth - 52));
    }
}
