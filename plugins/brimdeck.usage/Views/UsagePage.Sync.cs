using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using BrimDeck.Core;
namespace BrimDeck.Usage;
internal sealed partial class UsagePage
{
    private string _syncSpin="";
    private DispatcherTimer? _syncRingTimer;
    private bool _syncCountdown;
    private readonly Func<bool> _automatic,_asked;
    private readonly Func<DateTime> _cycleStarted;
    private readonly Action<bool> _setAutomatic;
    private readonly Button SyncButton=new();
    private readonly System.Windows.Shapes.Path SyncTrack=new(),SyncProgress=new(),SyncArrows=new(),SyncSlash=new();
    private readonly Viewbox SyncGlyph=new();
    private readonly RotateTransform SyncRotation=new(0,12,12);
    private DispatcherTimer MakeSyncTimer()
    {var timer=new DispatcherTimer(DispatcherPriority.Background,Dispatcher){Interval=TimeSpan.FromSeconds(1)};timer.Tick+=(_,_)=>UpdateSyncRing();return timer;}
    private void BuildSyncButton()
    {
        SyncButton.SetResourceReference(StyleProperty,"PanelGlyphButton");SyncButton.Margin=new Thickness(0,0,4,0);
        SyncButton.Click+=(_,_)=> {if(_details)SyncNow();else _setAutomatic(!Settings.UsageAutoSync);};
        var box=new Grid {Width=24,Height=24};
        SyncTrack.Data=new EllipseGeometry(new Point(12,12),10,10);SyncTrack.Stroke=UI.Brush(Look.Track);SyncTrack.StrokeThickness=1.2;box.Children.Add(SyncTrack);
        SyncProgress.StrokeThickness=1.2;SyncProgress.StrokeStartLineCap=SyncProgress.StrokeEndLineCap=PenLineCap.Round;box.Children.Add(SyncProgress);
        var arrows=new Grid {Width=24,Height=24};SyncGlyph.Width=SyncGlyph.Height=18;SyncGlyph.HorizontalAlignment=HorizontalAlignment.Center;SyncGlyph.VerticalAlignment=VerticalAlignment.Center;SyncGlyph.Child=arrows;
        SyncArrows.Data=Geometry.Parse("M 3,11 A 9,9 0 0 1 18.4,5.6 L 21,8 M 21,3 L 21,8 L 16,8 M 21,13 A 9,9 0 0 1 5.6,18.4 L 3,16 M 3,21 L 3,16 L 8,16");
        SyncArrows.StrokeThickness=1.65;SyncArrows.StrokeStartLineCap=SyncArrows.StrokeEndLineCap=PenLineCap.Round;SyncArrows.StrokeLineJoin=PenLineJoin.Round;SyncArrows.RenderTransform=SyncRotation;arrows.Children.Add(SyncArrows);
        SyncSlash.Data=Geometry.Parse("M 4,4 L 20,20");SyncSlash.StrokeThickness=1.9;SyncSlash.StrokeStartLineCap=SyncSlash.StrokeEndLineCap=PenLineCap.Round;arrows.Children.Add(SyncSlash);
        foreach(var path in new[]{SyncProgress,SyncArrows,SyncSlash})path.SetBinding(System.Windows.Shapes.Shape.StrokeProperty,new System.Windows.Data.Binding("Foreground"){Source=SyncButton});
        box.Children.Add(SyncGlyph);SyncButton.Content=box;
    }
    private void RenderSyncButton()
    {
        bool paused = !_details && !Settings.UsageAutoSync;
        SyncButton.Visibility = Settings.UsagePage ? Visibility.Visible : Visibility.Collapsed;
        SyncButton.Foreground = UI.Brush(paused ? Look.Hex("danger") : Look.Secondary);
        SyncSlash.Visibility = paused ? Visibility.Visible : Visibility.Collapsed;
        var tip = _details ? Refreshing ? Loc.T("正在同步用量与模型消耗…", "Syncing usage and model consumption…") : Loc.T("立即同步用量与模型消耗", "Sync usage and model consumption now")
            : Settings.UsageAutoSync ? Loc.T("每 60 秒自动同步一次，点击关闭同步", "Syncs automatically every 60 seconds. Click to turn syncing off.")
            : Loc.T("同步已关闭，点击开启", "Syncing is off. Click to turn it on.");
        if (SyncButton.ToolTip is System.Windows.Controls.ToolTip shown) shown.Content = tip; else SyncButton.ToolTip = UI.LeftwardToolTip(tip);
        AutomationProperties.SetName(SyncButton, _details ? tip : Settings.UsageAutoSync ? Loc.T("关闭自动同步", "Turn off automatic sync") : Loc.T("开启自动同步", "Turn on automatic sync"));

        bool onScreen = IsVisible && Settings.UsagePage;
        _syncCountdown = !_details && Settings.UsageAutoSync && _automatic();
        SyncTrack.Visibility = SyncProgress.Visibility = _syncCountdown ? Visibility.Visible : Visibility.Collapsed;
        // Inside the ring the arrows shrink to 13 DIP; the stroke stays 1.24 DIP like the standalone icon. The arrows keep the ring's
        // 24 DIP box and are scaled about its centre: a smaller box centred by layout starts at (24 - 13) / 2 = 5.5 DIP, and layout
        // rounding then moves it up to half a device pixel off the ring's centre (the 18 DIP box too, at some scales such as 150 %).
        double glyph = (_syncCountdown ? 13 : 18) / 24d;
        SyncGlyph.Width = SyncGlyph.Height = 24; SyncGlyph.RenderTransformOrigin = new Point(.5, .5);
        if (SyncGlyph.RenderTransform is ScaleTransform { IsFrozen: false } scale) scale.ScaleX = scale.ScaleY = glyph;
        else SyncGlyph.RenderTransform = new ScaleTransform(glyph, glyph);
        SyncArrows.StrokeThickness = _syncCountdown ? 1.65 * 18 / 13 : 1.65;
        UpdateSyncRing();
        var ringTimer = _syncRingTimer ??= MakeSyncTimer();
        if (_syncCountdown && onScreen) { if (!ringTimer.IsEnabled) ringTimer.Start(); }
        else ringTimer.Stop();

        // A read asked for by hand, or on the details page, spins until it ends; an automatic sync turns the arrows once.
        bool animations = Animates;
        string spin = !onScreen || !animations || !Refreshing ? "" : _details || _asked() ? "details" : _syncCountdown ? "once" : "";
        if (_syncSpin == spin) return;
        _syncSpin = spin;
        SyncRotation.BeginAnimation(RotateTransform.AngleProperty, spin.Length == 0 ? null : new DoubleAnimation
        {
            From = 0, To = 360, Duration = TimeSpan.FromSeconds(1),
            RepeatBehavior = spin == "details" ? RepeatBehavior.Forever : new RepeatBehavior(1), FillBehavior = FillBehavior.Stop
        });
    }

    private void UpdateSyncRing()
    {
        if (!_syncCountdown) { SyncProgress.Data = null; return; }
        double fraction = Refreshing ? 1 : Math.Clamp((DateTime.UtcNow - _cycleStarted()).TotalSeconds / 60d, 0, 1);
        SyncProgress.Data = RingArc(fraction);
    }

    // The arc starts at 12 o'clock and grows clockwise, like the compact quota rings.
    private static Geometry? RingArc(double fraction)
    {
        const double center = 12, radius = 10;
        if (fraction <= 0) return null;
        Geometry geometry;
        if (fraction >= .999) geometry = new EllipseGeometry(new Point(center, center), radius, radius);
        else
        {
            double angle = fraction * Math.PI * 2;
            var figure = new PathFigure { StartPoint = new Point(center, center - radius), IsClosed = false };
            figure.Segments.Add(new ArcSegment(new Point(center + radius * Math.Sin(angle), center - radius * Math.Cos(angle)),
                new Size(radius, radius), 0, fraction > .5, SweepDirection.Clockwise, true));
            geometry = new PathGeometry([figure]);
        }
        geometry.Freeze();
        return geometry;
    }
}
