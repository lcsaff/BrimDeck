using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;
using Path=System.Windows.Shapes.Path;
namespace BrimDeck.Transfer;
// The original CompactStacks.Tray, kept with the file count's package and live workspace.
internal sealed class ShelfCompactBadge:Grid,IDesktopCompactView
{
 private readonly IShelfWorkspace _shelf;private readonly DesktopViewRequest _request;private bool _watching;
 internal ShelfCompactBadge(IShelfWorkspace shelf,DesktopViewRequest request)
 {
  _shelf=shelf;_request=request;UseLayoutRounding=false;
  Loaded+=(_,_)=>{if(!_watching){_shelf.Changed+=Refresh;_watching=true;}Refresh();};
  Unloaded+=(_,_)=>{if(_watching)_shelf.Changed-=Refresh;_watching=false;};Refresh();
 }
 public DesktopCompactMetrics CompactMetrics=>new(Width,Width,Height,ColumnPreferredWidth:Width);
 public event EventHandler? CompactMetricsChanged;
 protected override void OnDpiChanged(DpiScale oldDpi,DpiScale newDpi){base.OnDpiChanged(oldDpi,newDpi);Refresh();}
 private void Refresh()
 {
  double width=Width,height=Height;Children.Clear();int count=_shelf.Data.Files.Count;
  if(count==0){Width=Height=0;}else{var tray=Tray(count,_request.Scale,VisualTreeHelper.GetDpi(this).DpiScaleX);Width=tray.Width;Height=tray.Height;Children.Add(tray);}
  ToolTip=Loc.T($"文件中转：{count} 个文件",count==1?"File transfer: 1 file":$"File transfer: {count} files");AutomationProperties.SetName(this,ToolTip.ToString());
  if(width!=Width||height!=Height)CompactMetricsChanged?.Invoke(this,EventArgs.Empty);
 }
 private static double Snap(double value,double dpi)=>Math.Round(value*dpi,MidpointRounding.AwayFromZero)/dpi;
 private static double Middle(double height,double dpi)=>Snap(height/2,dpi);
 private double Above(double middle,double size,double dpi)
 {
  const double sample=100;var text=new FormattedText("0123456789",CultureInfo.InvariantCulture,FlowDirection.LeftToRight,new Typeface(_request.PanelFont,FontStyles.Normal,FontWeights.Normal,FontStretches.Normal),sample,Brushes.Black,1);
  var ink=text.BuildGeometry(new Point()).Bounds;double rise=ink.IsEmpty||ink.Height<=0?.35:Math.Clamp((text.Baseline-(ink.Top+ink.Bottom)/2)/sample,.2,.5);
  return Snap(middle+rise*size,dpi);
 }
 private static void Place(TextBlock text,double baseline)
 {
  text.Measure(new(double.PositiveInfinity,double.PositiveInfinity));double own=text.BaselineOffset;if(!double.IsFinite(own))own=text.FontFamily.Baseline*text.FontSize;
  text.VerticalAlignment=VerticalAlignment.Top;text.UseLayoutRounding=false;var margin=text.Margin;text.Margin=new(margin.Left,baseline-own,margin.Right,0);
 }
    private Grid Tray(int count, double scale, double dpi)
    {
        double s = CompactGeometry.SafeScale(scale), icon = CompactGeometry.Whole(14 * s), gap = CompactGeometry.Whole(3 * s);
        // The number starts on a whole device pixel and the badge ends on one. Layout rounding moves a margin that lies between two
        // pixels onto the next (17 DIPs are 25.5 pixels at 150% and become 26), which took the room from the number: a count of two
        // digits no longer fit and, wrapping as every TextBlock does by default (App.xaml), stood on two lines cut by the badge.
        double start = DevicePixels.Up(icon + gap, dpi);
        var number = new TextBlock
        {
            Text = count.ToString(CultureInfo.InvariantCulture), FontFamily = _request.PanelFont, FontSize = CompactGeometry.Half(11.5 * s), FontWeight = FontWeights.SemiBold,
            Foreground = ShelfUI.Brush(_request.Palette["textPrimary"].ToString()), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, TextWrapping = TextWrapping.NoWrap
        };
        Typography.SetNumeralAlignment(number, FontNumeralAlignment.Tabular);
        number.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double digits = number.DesiredSize.Width;
        number.Margin = new Thickness(start, 0, 0, 0);
        // The tray is centred on the part's midline and the number stands on the row's baseline (CompactLine). The number used to be
        // centred by its line box and the tray by its box, whose drawing lay half a unit low: both stood a device pixel below the
        // figures and the rings beside them (150 %).
        double height = CompactGeometry.Whole(16 * s), middle = Middle(height, dpi);
        Place(number, Above(middle, number.FontSize, dpi));
        var badge = new Grid { Width = DevicePixels.Up(start + digits, dpi), Height = height, Background = Brushes.Transparent };
        // The tray on the 16 unit grid of the row's other marks (PowerIcons), scaled to the icon's size with the same 1.35 DIP line,
        // rather than a larger drawing stretched to fit, which thickened and blurred it. It spans 3 to 13, about the grid's centre.
        double grid = icon / 16;
        var tray = new Path
        {
            Data = Geometry.Parse("M 1.5,8.5 L 3.5,3 H 12.5 L 14.5,8.5 V 12 A 1,1 0 0 1 13.5,13 H 2.5 A 1,1 0 0 1 1.5,12 Z M 1.5,8.5 H 5.5 L 6.5,10 H 9.5 L 10.5,8.5 H 14.5"),
            Stroke = ShelfUI.Brush(_request.Palette["textSecondary"].ToString()), StrokeThickness = 1.35 / grid, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            Width = 16, Height = 16, LayoutTransform = new ScaleTransform(grid, grid), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            UseLayoutRounding = false, Margin = new Thickness(0, middle - icon / 2, 0, 0)
        };
        badge.Children.Add(tray); badge.Children.Add(number);
        return badge;
    }

}
