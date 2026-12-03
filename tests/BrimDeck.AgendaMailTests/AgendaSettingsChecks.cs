using System.Reflection;
using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using BrimDeck.Agenda;
using BrimDeck.Core;
using BrimDeck.Core.Agenda;
using BrimDeck.DesktopContracts;
using BrimDeck.PluginContracts;

internal static class AgendaSettingsChecks
{
    internal static async Task Run(string directory)
    {
        var settings=new DeckSettings();
        settings.PluginValues["fixture.absent"]=new JsonObject {["future"]=17};
        PluginSettings.Write(settings,"brimdeck.agenda",null,new JsonObject {["futureAgenda"]=18});
        var context=new Context(settings);using var plugin=new AgendaPlugin();plugin.Activate(context);
        IAgendaData? data=null;
        var look=new Look();var presentation=DispatchProxy.Create<IPanelPresentation,AgendaPresentationFixture>();
        var environment=new AgendaEnvironment(Path.Combine(directory,"settings"),Dispatcher.CurrentDispatcher,()=>settings,()=>false,_=>{},_=>{})
        {Presentation=presentation,ViewHost=_=>new Host(settings,data!,look)};
        data=plugin.Bind(environment);
        while(!data.ReadState.HasValue)await Task.Delay(20);
        data.Book.SetNote(DateOnly.FromDateTime(DateTime.Today),"settings fixture note");
        string savedBook=AgendaStore.Serialize(data.Book.Snapshot());
        var controls=new Controls();
        var request=new DesktopViewRequest(new(),1,look.Palette,false,null,(color,_)=>color,new(UiFonts.PanelChain),_=>new(UiFonts.PanelChain)){Controls=controls};
        var view=plugin.CreateView("brimdeck.agenda.settings",request)!;
        Check(Walk(view).OfType<Border>().Any(border=>border.Height==64&&AutomationProperties.GetName(border)==Loc.T("收起时的预览","Preview of the island")),
            "planner settings mount the original 64-DIP island preview");
        var sunday=Walk(view).OfType<RadioButton>().Single(button=>button.GroupName=="agenda."+Loc.T("每周第一天","Week starts on")&&button.Content?.ToString()==Loc.T("周日","Sunday"));
        sunday.IsChecked=true;
        var own=PluginSettings.Read(settings,"brimdeck.agenda",null);
        Check(settings.AgendaWeekStart==AgendaWeekStart.Sunday&&(int?)own["futureAgenda"]==18
            &&!own.ContainsKey(nameof(DeckSettings.PluginGlobals))&&!own.ContainsKey(nameof(DeckSettings.PluginValues))
            &&(int?)settings.PluginValues["fixture.absent"]?["future"]==17,
            "planner setting edits stay in the owning opaque bag and preserve future and unrelated values");
        var events=Walk(view).OfType<CheckBox>().Single(box=>AutomationProperties.GetName(box)==Loc.T("日程","Events"));
        events.IsChecked=false;
        var forms=Walk(view).OfType<RadioButton>().Where(button=>button.GroupName=="AgendaStrip"+Loc.T("日程","Events")).ToArray();
        Check(!settings.AgendaStripEvents&&forms.Length==2&&forms.All(button=>!button.IsEnabled),
            "turning off planner events disables the original dependent form segments");
        plugin.ResetSettings("brimdeck.agenda.settings","",null,look.Palette);
        Check(settings.AgendaStripEvents==new DeckSettings().AgendaStripEvents&&settings.AgendaWeekStart==new DeckSettings().AgendaWeekStart
            &&AgendaStore.Serialize(data.Book.Snapshot())==savedBook&&(int?)PluginSettings.Read(settings,"brimdeck.agenda",null)["futureAgenda"]==18,
            "planner page reset restores its habits while retaining the actual book and unknown settings");
    }
    private static void Check(bool passed,string name){if(!passed)throw new InvalidOperationException(name);Console.WriteLine("PASS "+name);}
    private static IEnumerable<DependencyObject> Walk(DependencyObject root)
    {yield return root;foreach(var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())foreach(var nested in Walk(child))yield return nested;}
    private sealed class Context(DeckSettings settings):IPluginContext
    {
        public string PluginId=>"brimdeck.agenda";public CancellationToken Lifetime=>CancellationToken.None;
        public void Register(PluginContribution contribution){}public void Own(IDisposable value){}public void Publish(string id,JsonNode? state){}
        public byte[] ReadResource(string path)=>throw new NotSupportedException();
        public JsonNode? ReadSettings(string? profile)=>PluginSettings.Read(settings,PluginId,profile is null?null:Guid.Parse(profile));
        public void WriteSettings(string? profile,JsonNode? value)=>PluginSettings.Write(settings,PluginId,profile is null?null:Guid.Parse(profile),value!.AsObject());
    }
    private sealed class Host(DeckSettings settings,IAgendaData data,IPanelPalette look):IAgendaViewHost
    {
        public DeckSettings PanelSettings=>settings;public IAgendaData AgendaData=>data;public IPanelPalette Look=>look;
        public void AgendaKeyboard(TextBox box){}public void AgendaBeginTyping(Control box){}public void AgendaEndTyping(){}public void AgendaSettingsEdited(){}
        public bool AgendaNoticeKept(string id)=>false;public void AgendaOpenNotice(string id){}public FrameworkElement AgendaSourceIcon(AgendaSource source,double size)=>new Border();
    }
    private sealed class Look:IPanelPalette
    {
        internal PanelPalette Palette=PanelThemes.Resolve(PanelThemes.BuiltIn(PanelThemes.Dark)!);
        public int Generation=>1;public string Hex(string key)=>Palette[key].ToString();public double Corner(double radius)=>radius;
        public Color ColorOf(string key)=>(Color)ColorConverter.ConvertFromString(Hex(key));public Color? MarqueeBackdrop=>null;public bool InkFade=>false;
    }
    private sealed class Controls:IDesktopSettingsControls
    {
        public Style Style(string key)=>new(key switch {"SettingsChoice" or "SettingsSegment"=>typeof(RadioButton),"SettingsToggle"=>typeof(CheckBox),"SettingsCombo"=>typeof(ComboBox),_=>typeof(Button)});
        public FrameworkElement Label(string text)=>new TextBlock{Text=text};public Brush Divider=>Brushes.Gray;
        public FrameworkElement Row(string title,FrameworkElement control)=>new Grid {Children={new TextBlock{Text=title},control}};
        public FrameworkElement Toggle(string title,bool value,Action<bool> change)
        {var box=new CheckBox{Content=title,IsChecked=value};AutomationProperties.SetName(box,title);box.Checked+=(_,_)=>change(true);box.Unchecked+=(_,_)=>change(false);return box;}
        public FrameworkElement Choice<T>(string title,T value,(T Value,string Label)[] choices,Action<T> change,string group)where T:notnull=>Segments(title,value,choices,change,group);
        public FrameworkElement Segments<T>(string title,T value,(T Value,string Label)[] choices,Action<T> change,string group,double width=292,string? help=null)where T:notnull
        {var panel=new UniformGrid{Columns=choices.Length,Width=width};foreach(var option in choices){var radio=new RadioButton{Content=option.Label,GroupName=group,IsChecked=EqualityComparer<T>.Default.Equals(value,option.Value)};radio.Checked+=(_,_)=>change(option.Value);panel.Children.Add(radio);}return Row(title,panel);}
        public void StylePopup(ComboBox box){}public FrameworkElement ColorGlyph(Color color,bool edit)=>new Border();public void AttachColorPicker(ButtonBase button,Func<string> color,string fallback,Action<string> apply){}
    }
}
public class AgendaPresentationFixture:DispatchProxy
{
    protected override object? Invoke(MethodInfo? method,object?[]? args)=>method!.Name switch
    {
        "get_PanelFont"=>new FontFamily(UiFonts.PanelChain),"CompactMiddle"=>(double)args![0]!/2,
        "CompactAbove"=>(double)args![0]!-(double)args[1]!/2,"PlaceCompact"=>null,
        "Brush"=>new SolidColorBrush((Color)ColorConverter.ConvertFromString((string)args![0]!)),_=>throw new NotSupportedException(method.Name)
    };
}
