using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Shell;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;
namespace BrimDeck.Weather;

// The original dev settings builders use these presentation-only adapters; all writes stay in this package's opaque settings.
internal sealed partial class WeatherSettingsView : StackPanel, IDesktopSettingsNavigation
{
    private readonly IWeatherViewHost _host;
    private readonly IDesktopSettingsControls _controls;
    private readonly Action _notify;
    private readonly Action<JsonObject> _save;
    private readonly Action<string> _open;
    private readonly CancellationToken _lifetime;
    private StackPanel _content=>this;
    private readonly DeckSettings S;
    private JsonObject _previous;
    private StackPanel Target=>_content;
    private string Hex(string key)=>_controls.Brush(key) is SolidColorBrush color?color.Color.ToString():"#808080";
    private string TextPrimary=>Hex("SettingsTextPrimary");private string TextSecondary=>Hex("SettingsTextSecondary");private string TextTertiary=>Hex("SettingsTextTertiary");
    private string Divider=>Hex("SettingsDivider");
    private Palette _palette=>new(Hex("SettingsRowDivider"),Hex("SettingsInset"),Hex("SettingsPositive"),Hex("SettingsNegative"));
    private sealed record Palette(string RowDivider,string Inset,string Positive,string Negative);
    internal WeatherSettingsView(IWeatherViewHost host,IDesktopSettingsControls controls,DeckSettings settings,Action<JsonObject> save,Action notify,Action<string> open,CancellationToken lifetime)
    {_host=host;_controls=controls;S=settings;_save=save;_notify=notify;_open=open;_lifetime=lifetime;_previous=PluginSettings.Read(S,"brimdeck.weather",null);}
    internal FrameworkElement Build(){WeatherSettings();return this;}
    public bool NavigateSettingsControl(string controlName){if(controlName!="CitySearch")return false;OpenWeatherAddCity();return true;}
    private void Persist()
    {
        var next=PluginSettings.Read(S,"brimdeck.weather",null);var patch=new JsonObject();
        foreach(var (key,value) in next)
            if(!JsonNode.DeepEquals(_previous[key],value))
            {
                if(key=="Weather"&&value is JsonObject obj&&_previous[key] is JsonObject before)
                {
                    var delta=new JsonObject();foreach(var pair in obj)if(!JsonNode.DeepEquals(before[pair.Key],pair.Value))delta[pair.Key]=pair.Value?.DeepClone();patch[key]=delta;
                }
                else patch[key]=value?.DeepClone();
            }
        if(patch.Count>0){_save(patch);_previous=next;}
    }
    private void Change(Action<DeckSettings> change){change(S);Persist();}
    private void NotifyChanged()=>_notify();
    private object FindResource(string key)=>_controls.Style(key);
    private static Brush Brush(string value)=>new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));
    private TextBlock TextLine(string text,double size,string color,FontWeight? weight=null)=>new(){Text=text,FontSize=size,Foreground=Brush(color),FontFamily=_controls.Font(UiFontRole.Panel),FontWeight=weight??FontWeights.Normal};
    private TextBlock Centered(string text,double size,string color)=>TextLine(text,size,color);
    private static Path Stroke(string geometry,double width,double height,string color)=>new(){Data=Geometry.Parse(geometry),Width=width,Height=height,Stretch=Stretch.Fill,Stroke=Brush(color),StrokeThickness=1.2,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round};
    private static FrameworkElement Grip(string color)
    {
        var grip=new System.Windows.Controls.Primitives.UniformGrid {Columns=2,Rows=3,Width=9,Height=14,VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center};
        for(int i=0;i<6;i++)grip.Children.Add(new Ellipse{Width=2.4,Height=2.4,Fill=Brush(color),HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center});return grip;
    }
    private FrameworkElement CaptionIcon()
    {
        var path=Stroke("M 1,1 L 11,11 M 11,1 L 1,11",12,12,TextSecondary);
        path.SetBinding(Shape.StrokeProperty,new System.Windows.Data.Binding("Foreground"){RelativeSource=new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor,typeof(Button),1)});return path;
    }
    private void AttachDrag(Border handle,string name,Func<Panel?> rows,double height,Action<Panel> reordered)=>_controls.AttachReorder(handle,name,rows,height,reordered);
    private void SectionTitle(string title,FrameworkElement? action=null)=>_content.Children.Add(_controls.Section(title,action,null));
    private void Group(params FrameworkElement[] rows)=>_content.Children.Add(_controls.Group(rows));
    private FrameworkElement Row(string title,FrameworkElement control,TextBlock? note=null)=>note is null?_controls.Row(title,control):_controls.Row(title,control,note);
    private FrameworkElement Toggle(string title,bool value,Action<bool> change)=>_controls.Toggle(title,value,change);
    private Button ActionButton(string title,Action action){var button=new Button{Content=title,Style=_controls.Style("SettingsButton")};button.Click+=(_,_)=>action();return button;}
    private void ShowPage(int page)=>_open(page==1?"settings.appearance":"brimdeck.weather.settings");
    private ComboBox ProfileCombo(string title,IReadOnlyList<string> options,int selected,Action<int> choose,double width=200)
    {
        var box=new ComboBox{Width=width,Style=_controls.Style("SettingsCombo"),ItemsSource=options.ToList(),SelectedIndex=Math.Clamp(selected,0,options.Count-1)};
        AutomationProperties.SetName(box,title);_controls.StylePopup(box);int last=box.SelectedIndex;
        box.SelectionChanged+=(_,_)=>{if(box.SelectedIndex<0||box.SelectedIndex==last)return;last=box.SelectedIndex;choose(last);};return box;
    }
    private sealed class State(WeatherSettingsView view)
    {
        public List<City> Cities {get=>view.S.WeatherCities;set=>view.S.WeatherCities=value;}
        public int Selected{get=>view.S.WeatherSelected;set=>view.S.WeatherSelected=value;}
        public City? LocatedCity{get;set;}
        public string AutoKey=>WeatherData.AutoKey;
        public bool TrySnapshot(string key,out WeatherSnapshot snapshot)=>WeatherData.TryReadSnapshot(key,out snapshot);
    }
    private sealed record SyncDialogShell(Window Window,StackPanel Body);
    private SyncDialogShell SyncDialog(string title,double width)
    {
        var dialog=new Window{Title=title,Width=width,SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterOwner,ShowInTaskbar=false};
        var layout=new Grid();layout.RowDefinitions.Add(new(){Height=GridLength.Auto});layout.RowDefinitions.Add(new(){Height=GridLength.Auto});
        var heading=TextLine(title,16,TextPrimary,FontWeights.SemiBold);heading.Margin=new Thickness(24,18,56,0);heading.TextTrimming=TextTrimming.CharacterEllipsis;layout.Children.Add(heading);
        var close=ActionButton("",dialog.Close);close.Content=CaptionIcon();close.Style=_controls.Style("SettingsCloseButton");close.Width=close.Height=32;close.Padding=new Thickness(0);close.Margin=new Thickness(0,10,10,0);close.HorizontalAlignment=HorizontalAlignment.Right;close.VerticalAlignment=VerticalAlignment.Top;close.IsCancel=true;WindowChrome.SetIsHitTestVisibleInChrome(close,true);AutomationProperties.SetName(close,Loc.T("关闭","Close"));layout.Children.Add(close);
        var body=new StackPanel{Margin=new Thickness(24,16,24,24)};Grid.SetRow(body,1);layout.Children.Add(body);
        var frame=new Border{BorderThickness=new Thickness(1),Child=layout};frame.SetResourceReference(Border.BorderBrushProperty,"SettingsBorder");frame.SetResourceReference(Border.BackgroundProperty,"SettingsSurface");dialog.Content=frame;
        return new(dialog,body);
    }
}
