using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BrimDeck.Core;
using BrimDeck.Core.Notices;
using BrimDeck.DesktopContracts;
namespace BrimDeck.Notices;
public sealed partial class NoticesPlugin
{
    private sealed partial class NoticePageView
    {
        private const double WordsFadeHeight = 18;
        private readonly List<Action<DateTimeOffset>> _focusTimes = [];
        private (Border Glow, Notice Notice)? _focusGlow;
        private FocusTypography? _focusUI;
        private FocusTypography FocusUI => _focusUI ??= new(_ui);
        private static readonly Lazy<ResourceDictionary> FocusTextResources = new(() => new ResourceDictionary { Source = new Uri("/BrimDeck.Notices;component/NoticeFocusResources.xaml", UriKind.Relative) });
        private Style FocusTextStyle() => (Style)FocusTextResources.Value["PanelSelectableText"];
        private void PostFocusWords(Action pass)
        {
            int generation = _focusWordsGeneration;
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () =>
            {
                if (generation == _focusWordsGeneration && IsLoaded && !_owner._disposed) pass();
            });
        }
        private int _focusWordsGeneration;
        private static void SetTime(TextBlock when, Notice notice, DateTimeOffset now)
        { string text = NoticeText.Relative(notice.ReceivedAt, now); if (when.Text != text) when.Text = text; }
        private StackPanel FocusDotWords(string text,double size,double height,string dot,string color,double gap,FontWeight? weight=null)
        {
            var line=new StackPanel{Orientation=Orientation.Horizontal,Height=height};
            line.Children.Add(new System.Windows.Shapes.Ellipse{Width=6,Height=6,Fill=_ui.Brush(dot),VerticalAlignment=VerticalAlignment.Center,Margin=new(0,0,gap,0)});
            line.Children.Add(FocusUI.Fixed(text,size,height,color,weight));return line;
        }
        private ContextMenu NewFocusMenu(){var menu=new ContextMenu();_ui.PrepareMenu(menu);return menu;}
        private MenuItem FocusMenuItem(string title,Action action){var item=new MenuItem{Header=title};item.Click+=(_,_)=>action();return item;}
        private string CopyText(Notice notice,IReadOnlyList<Notice> group)
        {
            var lines=group.Where(n=>n.Body.Length>0).OrderBy(n=>n.ReceivedAt).Select(n=>NoticeCodes.Words(n,Settings.CodesHidden).Body).ToList();
            if(lines.Count==0)lines.Add(NoticeCodes.Words(notice,Settings.CodesHidden).Title);return string.Join(Environment.NewLine,lines);
        }
        private static bool CopyWords(string text)
        {
            for(int attempt=0;attempt<5;attempt++)
            {try{Clipboard.SetDataObject(new DataObject(DataFormats.UnicodeText,text),true);return true;}catch(System.Runtime.InteropServices.ExternalException){Thread.Sleep(30);}}
            return false;
        }
        private FrameworkElement NoticeCodeBlock(string code)
        {
            var text=new TextBox{Style=FocusTextStyle(),Text=code,FontFamily=new("Cascadia Mono, Consolas, Courier New"),FontSize=12,Foreground=_ui.Brush(_ui.Primary),TextWrapping=TextWrapping.Wrap,FlowDirection=FlowDirection.LeftToRight};
            text.PreviewMouseLeftButtonDown+=(_,_)=>_desktop.BeginTextInput(text);WatchWords(text);
            AutomationProperties.SetName(text,Loc.T("命令：","Command: ")+code);
            return new Border{Child=text,Background=_ui.Brush(_ui.Fill),BorderBrush=_ui.Brush(_ui.Hairline),BorderThickness=new(1),CornerRadius=new(_ui.Corner(8)),Padding=new(10,7,10,7),Margin=new(0,8,0,0),MaxHeight=140};
        }
        private readonly Dictionary<string,(BitmapSource? Image,Color? Color)> _focusPictures=new(StringComparer.Ordinal);
        private BitmapSource? FocusPicture(string? reference,out Color? accent)
        {
            accent=null;if(reference is not {Length:>0})return null;
            if(_icons?.Handles(reference)==true)return _icons.GetIcon(reference,out accent);
            var image=_owner.ReadNoticeIcon(reference);
            if(_focusPictures.TryGetValue(reference,out var kept)&&ReferenceEquals(image,kept.Image)){accent=kept.Color;return image;}
            if(image is not null)
            {
                var scaled=new TransformedBitmap(image,new ScaleTransform(16d/image.PixelWidth,16d/image.PixelHeight));
                var sample=new FormatConvertedBitmap(scaled,PixelFormats.Bgra32,null,0);var pixels=new byte[16*16*4];sample.CopyPixels(pixels,64,0);
                if(ColorMath.Dominant(pixels) is{} main)accent=ToneFocus(main.R/255d,main.G/255d,main.B/255d);
            }
            if(_focusPictures.Count>=192)_focusPictures.Clear();_focusPictures[reference]=(image,accent);return image;
        }
        private Color ToneFocus(double r,double g,double b)
        {
            double max=Math.Max(r,Math.Max(g,b)),min=Math.Min(r,Math.Min(g,b)),light=(max+min)/2,delta=max-min;
            double saturation=delta==0?0:delta/(1-Math.Abs(2*light-1));
            double hue=delta==0?0:max==r?((g-b)/delta+(g<b?6:0))/6:max==g?((b-r)/delta+2)/6:((r-g)/delta+4)/6;
            saturation=Math.Max(.35,saturation);light=_ui.Current.IsDark?Math.Clamp(light,.62,.78):Math.Clamp(light,.30,.42);
            double chroma=(1-Math.Abs(2*light-1))*saturation,x=chroma*(1-Math.Abs(hue*6%2-1)),m=light-chroma/2;
            (r,g,b)=(hue*6) switch{<1=>(chroma,x,0d),<2=>(x,chroma,0d),<3=>(0d,chroma,x),<4=>(0d,x,chroma),<5=>(x,0d,chroma),_=>(chroma,0d,x)};
            return _request.Readable(Color.FromRgb((byte)((r+m)*255),(byte)((g+m)*255),(byte)((b+m)*255)),PanelThemes.GraphicContrast);
        }
        private Color FocusAccent(Notice notice)
        {FocusPicture(notice.IconRef,out var accent);return _request.Readable(NoticeAccent(notice,Settings,accent),PanelThemes.GraphicContrast);}
        private void PaintGlow(Border glow,Notice notice)
        {
            Color color;
            if(ThemeColor.TryParse(Settings.NoticeRule(notice.AppKey)?.AccentColor,out var chosen))color=Color.FromArgb(chosen.A,chosen.R,chosen.G,chosen.B);
            else if(FocusPicture(notice.Picture,out var avatar) is not null)color=avatar??(Color)ColorConverter.ConvertFromString(_ui.Secondary);
            else if(FocusPicture(notice.IconRef,out var icon) is not null)color=icon??(Color)ColorConverter.ConvertFromString(_ui.Secondary);
            else color=FocusAccent(notice);
            color=_request.Readable(color,PanelThemes.GraphicContrast);
            byte center=NoticeGlow.Center(new(255,color.R,color.G,color.B),_ui.Current);
            var stops=new GradientStopCollection();foreach(var(offset,share)in NoticeGlow.Stops)stops.Add(new(Color.FromArgb((byte)Math.Round(center*share),color.R,color.G,color.B),offset));
            var brush=new RadialGradientBrush(stops);brush.Freeze();glow.Background=brush;
        }
        private FrameworkElement FocusPlate(Notice notice,double size)
        {
            if(_owner.NoticeMark(notice,Settings,_ui,size,DesktopNoticeMarkSlot.Page) is{} mark)return mark;
            var plate=new Grid{Width=size,Height=size};
            if(FocusPicture(notice.Picture,out _) is{} avatar)
            {
                var brush=new ImageBrush(avatar){Stretch=Stretch.UniformToFill};RenderOptions.SetBitmapScalingMode(brush,BitmapScalingMode.HighQuality);
                plate.Children.Add(new System.Windows.Shapes.Ellipse{Width=size,Height=size,Fill=brush});
                if(FocusPicture(notice.IconRef,out _) is{} logo)
                {
                    var small=new Image{Source=logo,Stretch=Stretch.Uniform,Width=20,Height=20};RenderOptions.SetBitmapScalingMode(small,BitmapScalingMode.HighQuality);
                    plate.Children.Add(new Border{Width=24,Height=24,CornerRadius=new(8),Background=_ui.Brush(_ui.Hex("surface")),Padding=new(2),HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Bottom,Margin=new(0,0,-4,-4),Child=small});
                }
            }
            else if(FocusPicture(notice.IconRef,out _) is{} logo){var picture=new Image{Source=logo,Width=size,Height=size,Stretch=Stretch.Uniform};RenderOptions.SetBitmapScalingMode(picture,BitmapScalingMode.HighQuality);plate.Children.Add(picture);}
            else plate.Children.Add(_desktop.IconPlate(notice.AppName,NoticeIconPath(notice.IconRef),size,FocusAccent(notice)));
            return plate;
        }
    }
    private sealed class FocusTypography(IPanelControls controls)
    {
        internal FontFamily PanelFont=>controls.PanelFont;internal string Primary=>controls.Primary;internal string Secondary=>controls.Secondary;internal string Tertiary=>controls.Tertiary;internal string Hairline=>controls.Hairline;internal string Track=>controls.Track;
        internal Brush Brush(string color)=>controls.Brush(color);
        internal TextBlock Fixed(string text,double size,double height,string color,FontWeight? weight=null)
        {var block=controls.Words(text,size,height,color,weight);block.Height=height;block.VerticalAlignment=VerticalAlignment.Center;return block;}
    }
}
