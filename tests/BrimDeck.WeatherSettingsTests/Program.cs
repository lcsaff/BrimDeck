using System.Reflection;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;
using BrimDeck.PluginContracts;
using BrimDeck.Weather;

internal static class Program
{
    [STAThread]static int Main()
    {
        try {Run();CheckLateCompact();return 0;}catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
    private static void Run()
    {
        var settings=new DeckSettings();settings.Weather.UseLocation=false;
        settings.WeatherCities=[new("One",1,2),new("Two",3,4)];settings.WeatherSelected=1;
        var raw=PluginSettings.Read(settings,"brimdeck.weather",null);raw["futureWeather"]=17;raw["Weather"]!["futurePreference"]=18;
        PluginSettings.Write(settings,"brimdeck.weather",null,raw);settings.PluginValues["fixture.absent"]=new JsonObject{["future"]=19};
        var context=new Context(settings);using var plugin=new WeatherPlugin();plugin.Activate(context);
        var descriptor=((IDesktopSettingsPages)plugin).SettingsPages("brimdeck.weather.settings").Single();
        Check(descriptor.Title=="天气设置"&&descriptor.TitleEn=="Weather settings"&&descriptor.ContentTitle=="天气"&&descriptor.ContentTitleEn=="Weather","weather separates the original navigation label from its original content heading through generic metadata");
        var look=DispatchProxy.Create<IPanelControls,LookProxy>();var host=new Host(settings,look);
        plugin.Bind(new(()=>null,()=>settings.Weather,()=>MemoryMode.Balanced,()=>false,()=>false,()=>false,_=>{}){ViewHost=_=>host});
        var controls=new Controls();var palette=PanelThemes.Resolve(PanelThemes.BuiltIn(PanelThemes.Dark)!);
        var request=new DesktopViewRequest(new(),1,palette,false,null,(color,_)=>color,new(UiFonts.PanelChain),_=>new(UiFonts.PanelChain)){Controls=controls};
        var view=plugin.CreateView("brimdeck.weather.settings",request)!;
        Check(Walk(view).OfType<Border>().Any(b=>b.Height==64&&AutomationProperties.GetName(b)==Loc.T("收起时的预览","Preview of the island")),"weather mounts the original island preview and structured settings");
        Check(Walk(view).OfType<Border>().Count(b=>b.Height==45&&b.Tag is City)==2&&!Walk(view).Any(item=>item is ComboBox combo&&combo.Name=="SavedCities"),"saved cities use the original 45-DIP reorder rows");
        var unit=Walk(view).OfType<ComboBox>().Single(c=>AutomationProperties.GetName(c)==Loc.T("温度单位","Temperature unit"));unit.SelectedIndex=1;
        var saved=PluginSettings.Read(settings,"brimdeck.weather",null);
        Check(settings.Weather.Temperature==TemperatureUnit.Fahrenheit&&(int?)saved["futureWeather"]==17&&(int?)saved["Weather"]!["futurePreference"]==18&&(int?)settings.PluginValues["fixture.absent"]!["future"]==19&&!saved.ContainsKey("PluginGlobals")&&!saved.ContainsKey("PluginValues"),"weather edits preserve nested future fields and unrelated package state");
        var remove=Walk(view).OfType<Button>().Single(b=>AutomationProperties.GetName(b)==Loc.T("删除 ","Remove ")+"One");remove.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(settings.WeatherCities.Count==1&&settings.WeatherCities[settings.WeatherSelected].Name=="Two","removing an earlier city keeps the selected city's identity");
        ((IDesktopSettingsNavigation)view).NavigateSettingsControl("CitySearch");
        System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(()=>{},System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        Check(controls.Dialog is {Width:520}&&Walk(controls.Dialog).OfType<TextBox>().Single().Height==34&&Walk(controls.Dialog).OfType<ScrollViewer>().Single().Height==340,"first-use deep link opens the original 520-DIP city dialog and fixed search viewport");
        controls.Dialog!.Close();controls.Dialog=null;
        var build=view.GetType().GetMethod("FillAddCity",BindingFlags.Instance|BindingFlags.NonPublic)!;
        var body=new StackPanel();bool closed=false;
        var place=new Place("Paris",["Île-de-France"],"France",PlaceKind.Abroad,48.9,2.3);
        var search=(TextBox)build.Invoke(view,[body,(Action)(()=>closed=true),CancellationToken.None,"Paris",new PlaceAnswer(new([place],[]),false)])!;
        using(var source=new HwndSourceFixture(body))
        {
            search.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(search)!,0,Key.Enter){RoutedEvent=Keyboard.PreviewKeyDownEvent});
        }
        Check(closed&&settings.WeatherCities[settings.WeatherSelected].Latitude==48.9,"Enter on the selected resolved result saves and selects a first-use city");
        var add=Walk(view).OfType<Button>().Single(b=>b.Content?.ToString()==Loc.T("设置","Set up"));add.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(controls.Dialog is {Width:460}&&Walk(controls.Dialog).OfType<PasswordBox>().Any(),"QWeather uses the original encrypted-key setup dialog");controls.Dialog!.Close();
        Check(PlaceSearch.ProvinceOf("浙江省")=="浙江"&&PlaceSearch.ProvinceResults("浙江",[("杭州市","101210101")],PlaceResults.None) is {Places.Count:1,Below.Count:1} results&&results.Places[0].Kind==PlaceKind.Province&&results.Below[0].Code=="101210101","province search retains the original unaddable province and addable city hierarchy");
    }
    private static void CheckLateCompact()
    {
        var directory=System.IO.Directory.CreateTempSubdirectory("BrimDeck-weather-compact-");string previousRoot=WeatherFiles.Root;
        var previous=WeatherSources.All[0];var delayed=new DelayedCurrent();using var stop=new CancellationTokenSource();
        var settings=new DeckSettings();settings.Weather.UseLocation=false;settings.Weather.Warnings=false;settings.Weather.RainAlerts=false;
        var city=new City("Late fixture "+Guid.NewGuid().ToString("N"),48.9,2.3){CountryCode="FR",TimeZoneId="Europe/Paris"};settings.WeatherCities=[city];settings.WeatherSelected=0;
        var look=DispatchProxy.Create<IPanelControls,LookProxy>();var host=new Host(settings,look,false);using var plugin=new WeatherPlugin();plugin.Activate(new Context(settings,stop.Token));
        Window? window=null;var previousContext=SynchronizationContext.Current;SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
        try
        {
            WeatherSources.All[0]=delayed;
            plugin.Bind(new(()=>city,()=>settings.Weather,()=>MemoryMode.Balanced,()=>true,()=>false,()=>false,_=>{}){DataDirectory=directory.FullName,ViewHost=_=>host});
            var palette=PanelThemes.Resolve(PanelThemes.BuiltIn(PanelThemes.Dark)!);
            var slot=plugin.CreateView("brimdeck.weather.compact",new(new(),1,palette,false,null,(color,_)=>color,new(UiFonts.PanelChain),_=>new(UiFonts.PanelChain)))!;
            Check(slot is IDesktopCompactView,"the real weather compact view owns its changing metrics contract");
            var metrics=(IDesktopCompactView)slot;int changes=0;metrics.CompactMetricsChanged+=(_,_)=>changes++;
            Check(metrics.CompactMetrics.PreferredWidth==0,"a not-yet-read weather source starts with no placeholder width");
            // The host's original zero-capacity viewport is still mounted: the source must tell it when real weather arrives.
            var zeroCapacity=new Grid{Width=0,Height=0,ClipToBounds=true,Children={slot}};
            window=new Window{Content=zeroCapacity,Width=200,Height=80,Left=-10000,Top=-10000,ShowActivated=false,ShowInTaskbar=false};window.Show();
            Pump(()=>delayed.Calls>0,"late weather fixture never began its isolated read");
            delayed.Finish.SetResult(new WeatherPart{Current=new(){Temperature=9,ObservedAt=DateTimeOffset.Now,Code=1}});
            Pump(()=>metrics.CompactMetrics.PreferredWidth>0,"late first reading never notified compact metrics");
            double first=metrics.CompactMetrics.PreferredWidth;
            Check(changes>0&&metrics.CompactMetrics.MinimumWidth==first&&metrics.CompactMetrics.Height==16,"a real delayed first reading advertises its fixed natural width and wakes the zero-capacity host slot");
            var live=typeof(WeatherPlugin).Assembly.GetType("BrimDeck.Weather.WeatherLive")!;
            live.GetMethod("FromDetails",BindingFlags.Static|BindingFlags.NonPublic)!.Invoke(null,[city,WeatherSettings.AutoSource,new WeatherSnapshot{Current=new(){Temperature=-123.4,ObservedAt=DateTimeOffset.Now.AddSeconds(1),Code=1}}]);
            Pump(()=>metrics.CompactMetrics.PreferredWidth>first,"changed temperature text never widened compact metrics");
            Check(changes>=2&&metrics.CompactMetrics.MinimumWidth==metrics.CompactMetrics.PreferredWidth,"a later wider temperature updates the fixed allocation without recreating its weather lease");
            Check(delayed.Calls==1,"resizing the weather mark retains its original shared source lease");
        }
        finally
        {
            window?.Close();stop.Cancel();plugin.Dispose();WeatherSources.All[0]=previous;WeatherFiles.UseRoot(previousRoot);SynchronizationContext.SetSynchronizationContext(previousContext);
            try{directory.Delete(true);}catch(System.IO.IOException){}
        }
    }
    private static void Pump(Func<bool> condition,string failure)
    {
        var timeout=System.Diagnostics.Stopwatch.StartNew();while(!condition()&&timeout.Elapsed<TimeSpan.FromSeconds(5))
        {var frame=new System.Windows.Threading.DispatcherFrame();System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,()=>frame.Continue=false);System.Windows.Threading.Dispatcher.PushFrame(frame);Thread.Sleep(5);}
        if(!condition())throw new InvalidOperationException(failure);
    }
    private sealed class DelayedCurrent:IWeatherSource
    {
        public WeatherSourceInfo Info{get;}=new("openmeteo","Fixture",[WeatherDomain.Current]);public int Calls;
        public TaskCompletionSource<WeatherPart?> Finish{get;}=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool CanServe(City city,WeatherSettings settings)=>true;
        public Task<WeatherPart?> FetchAsync(City city,WeatherSettings settings,IReadOnlyCollection<WeatherDomain> need,CancellationToken token){Calls++;return Finish.Task.WaitAsync(token);}
    }
    private static void Check(bool yes,string text){if(!yes)throw new InvalidOperationException(text);Console.WriteLine("PASS "+text);}
    private static IEnumerable<DependencyObject> Walk(DependencyObject root){yield return root;foreach(var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())foreach(var nested in Walk(child))yield return nested;}
    private sealed class HwndSourceFixture:IDisposable
    {readonly Window _window;public HwndSourceFixture(FrameworkElement child){_window=new(){Content=child,Width=520,Height=500,Left=-10000,Top=-10000,ShowActivated=false,ShowInTaskbar=false};_window.Show();_window.UpdateLayout();}public void Dispose()=>_window.Close();}
    private sealed class Context(DeckSettings settings,CancellationToken lifetime=default):IPluginContext
    {public string PluginId=>"brimdeck.weather";public CancellationToken Lifetime=>lifetime;public void Register(PluginContribution c){}public void Own(IDisposable value){}public void Publish(string id,JsonNode? state){}public byte[] ReadResource(string path)=>throw new NotSupportedException();public JsonNode? ReadSettings(string? profile)=>PluginSettings.Read(settings,PluginId,null);public void WriteSettings(string? profile,JsonNode? node)=>PluginSettings.Write(settings,PluginId,null,node!.AsObject());}
    private sealed class Host(DeckSettings settings,IPanelControls look,bool offline=true):IWeatherViewHost
    {public IPanelControls Controls=>look;public bool Offline=>offline;public WeatherSettings Preferences=>settings.Weather;public List<City> Cities=>settings.WeatherCities;public int Selected{get=>settings.WeatherSelected;set=>settings.WeatherSelected=value;}public void Save(){}public void OpenSettings(bool addCity=false){}}
    private sealed class Controls:IDesktopSettingsControls
    {
        public Window? Dialog;public void ShowDialog(Window dialog){Dialog=dialog;dialog.Close();}
        public Brush Divider=>Brushes.Gray;public Brush Brush(string name)=>Brushes.Gray;
        public Style Style(string key)=>new(key switch{"SettingsToggle"=>typeof(CheckBox),"SettingsCombo"=>typeof(ComboBox),"SettingsField"=>typeof(TextBox),"SettingsPassword"=>typeof(PasswordBox),"SettingsScrollViewer"=>typeof(ScrollViewer),_=>typeof(Button)});
        public FrameworkElement Label(string text)=>new TextBlock{Text=text};public FrameworkElement Row(string title,FrameworkElement value)=>new Grid{Children={new TextBlock{Text=title},value}};
        public FrameworkElement Toggle(string title,bool value,Action<bool> changed){var box=new CheckBox{IsChecked=value};AutomationProperties.SetName(box,title);box.Checked+=(_,_)=>changed(true);box.Unchecked+=(_,_)=>changed(false);return box;}
        public FrameworkElement Choice<T>(string title,T value,(T Value,string Label)[] choices,Action<T> changed,string group)where T:notnull=>new TextBlock();
        public void StylePopup(ComboBox box){}public FrameworkElement ColorGlyph(Color color,bool edit)=>new Border();public void AttachColorPicker(ButtonBase button,Func<string> color,string fallback,Action<string> apply){}
    }
}
public class LookProxy:DispatchProxy
{
    private readonly PanelPalette _palette=PanelThemes.Resolve(PanelThemes.BuiltIn(PanelThemes.Dark)!);
    protected override object? Invoke(MethodInfo? method,object?[]? args)
    {
        var name=method!.Name;
        return name switch
        {
            "get_Current"=>_palette,"get_PanelFont"=>new FontFamily(UiFonts.PanelChain),"get_HighContrast"=>false,"get_Generation"=>1,"get_Animations"=>false,
            "get_Primary"=>_palette["textPrimary"].ToString(),"get_Secondary"=>_palette["textSecondary"].ToString(),"get_Accent"=>_palette["accent"].ToString(),
            "Hex"=>_palette[(string)args![0]!].ToString(),"Readable"=>(string)args![0]!,"Mix"=>(string)args![0]!,"Corner"=>args![0],
            "Brush"=>new SolidColorBrush((Color)ColorConverter.ConvertFromString((string)args![0]!)),
            "Line"=>new TextBlock{Text=(string)args![0]!,FontSize=(double)args[1]!,FontFamily=new(UiFonts.PanelChain),Foreground=new SolidColorBrush((Color)ColorConverter.ConvertFromString((string)args[2]!))},
            "PlaceCompactLabel"=>null,_=>throw new NotSupportedException(name)
        };
    }
}
