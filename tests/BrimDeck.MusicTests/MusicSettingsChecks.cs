using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;
using BrimDeck.Music;
using BrimDeck.PluginContracts;
using BrimDeck.PluginHost;
internal static partial class Program
{
    private static async Task SettingsChecks()
    {
        int count=0;
        void Check(bool value,string name){if(!value)throw new Exception(name);Console.WriteLine("PASS "+name);count++;}
        const string id="brimdeck.music",contribution=id+".settings",profile="music-form-profile";
        var settings=new DeckSettings {MusicPage=true,MusicText=CompactMusicText.Lyrics,IgnoredMediaApps=[new("fixture.exe","Fixture","fixture.exe")]};
        var store=new Store(settings);
        await using var runtime=new PluginRuntime(new Version(1,4,0),store);
        var manifest=JsonSerializer.Deserialize<PluginManifest>(System.IO.File.ReadAllText(System.IO.Path.Combine(AppContext.BaseDirectory,"music.json")),new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        runtime.Load([new(manifest,()=>new MusicPlugin())]);
        var plugin=runtime.GetProvider<IMusicDesktop>(id+".sessions")!;
        string folder=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"BrimDeckMusicForms-"+Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(folder);
        plugin.Bind(new(System.Windows.Threading.Dispatcher.CurrentDispatcher,folder,()=>settings));
        var factory=runtime.GetProvider<IDesktopViewFactory>(contribution)!;
        var palette=PanelThemes.Resolve(PanelThemes.BuiltIn(PanelThemes.Dark)!);
        var controls=new MusicFormControls();
        settings.Animations=false;settings.MemoryMode=MemoryMode.Smooth;
        var compact=factory.CreateView("brimdeck.music.compact",new(new JsonObject{[nameof(DeckSettings.MusicText)]=(int)CompactMusicText.None},1,palette,false,null,(color,_)=>color,new FontFamily("Segoe UI"),_=>new FontFamily("Segoe UI")))!;
        var effective=(DeckSettings)compact.GetType().GetFields(System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance).Single(field=>field.FieldType==typeof(DeckSettings)).GetValue(compact)!;
        Check(!effective.Animations&&effective.MemoryMode==MemoryMode.Smooth&&effective.MusicText==CompactMusicText.None,"opaque music view options preserve actual shared motion and memory settings while applying owned overrides");
        FrameworkElement Form(string group)=>factory.CreateView(contribution,new(JsonSerializer.SerializeToNode(settings)!.AsObject(),1,palette,false,null,(color,_)=>color,new FontFamily("Segoe UI"),_=>new FontFamily("Segoe UI")){ProfileId=profile,Group=group,Controls=controls})!;
        var style=Form("style");
        Check(controls.Sections.SequenceEqual(new[]{Loc.T("通用","General"),Loc.T("收起时","When collapsed"),Loc.T("展开时","When expanded")}),"music style restores the original three sections");
        Check(Descendants<RadioButton>(style).Count(button=>button.GroupName=="MusicLyricsLayout")==2,"music layout uses the two source preview cards");
        var simulated=Descendants<CheckBox>(style).Single(button=>AutomationProperties.GetName(button)==Loc.T("模拟逐字高亮","Simulate word highlighting"));
        simulated.IsChecked=true;
        Check(store.Read(id,profile)?[nameof(DeckSettings.MusicSimulatedKaraoke)]?.GetValue<bool>()==true,"style changes persist in selected profile");
        Check(store.Read(id,profile)?["PluginValues"] is null,"settings edit does not nest the host or other package settings");
        var sliders=Descendants<Slider>(style).ToArray();
        sliders[0].Value=9;
        Check(store.Read(id,profile)?[nameof(DeckSettings.EqualizerBars)]?.GetValue<int>()==9,"collapsed bars and original number control callback preserve earlier changes");
        controls.Sections.Clear();
        var players=Form("players");
        Check(controls.Sections.Count==6,"players restores playback sources and five player sections");
        Check(Descendants<Button>(players).Any(button=>AutomationProperties.GetName(button)==Loc.T("添加要忽略的应用","Add an app to ignore")),"ignored app picker retains the source add menu");
        var apple=Descendants<CheckBox>(players).Last();apple.IsChecked=true;
        Check(store.Read(id,null)?[nameof(DeckSettings.AppleMusicFullControl)]?.GetValue<bool>()==true && store.Read(id,profile)?[nameof(DeckSettings.AppleMusicFullControl)] is null,"player controls are global across profiles");
        var remove=Descendants<Button>(players).Single(button=>AutomationProperties.GetName(button)==Loc.T("移除 ","Remove ")+"Fixture");
        remove.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Check(store.Read(id,null)?[nameof(DeckSettings.IgnoredMediaApps)]?.AsArray().Count==0,"removing an ignored app updates owning global store");
        Check(Descendants<CheckBox>(players).Count(button=>AutomationProperties.GetAutomationId(button) is nameof(DeckSettings.NeteaseFullControl) or nameof(DeckSettings.KugouFullControl))==2,"file controls retain distinct state-driven switches");
        controls.Sections.Clear();var gestures=Form("gestures");
        Check(Descendants<ComboBox>(gestures).Count()==6,"quick actions restores six independently configurable gestures");
        var combo=Descendants<ComboBox>(gestures).First();combo.SelectedIndex=1;
        Check(store.Read(id,profile)?[nameof(DeckSettings.MusicDragLeft)] is not null,"gesture callback persists at profile scope");
        var reset=(IDesktopSettingsReset)factory;
        reset.ResetSettings(contribution,"players",profile,palette);
        Check(store.Read(id,null)?[nameof(DeckSettings.AppleMusicFullControl)]?.GetValue<bool>()==new DeckSettings().AppleMusicFullControl,"players reset uses original safe preference scope");
        Check(store.Read(id,null)?[nameof(DeckSettings.NeteaseFullControl)] is null,"players reset does not mutate native file controls");
        Console.WriteLine($"{count} music settings checks passed");
        System.IO.Directory.Delete(folder,true);
    }
    private sealed class MusicFormControls:IDesktopSettingsControls
    {
        internal List<string> Sections=[];
        public Brush Divider=>Brushes.Gray;
        public Style Style(string key)=>new(typeof(FrameworkElement));
        public FrameworkElement Label(string text)=>new TextBlock {Text=text};
        public FrameworkElement Section(string text){Sections.Add(text);return Label(text);}
        public FrameworkElement Row(string title,FrameworkElement content){var row=new Grid();row.ColumnDefinitions.Add(new());row.ColumnDefinitions.Add(new());row.Children.Add(Label(title));Grid.SetColumn(content,1);row.Children.Add(content);return row;}
        public FrameworkElement Toggle(string title,bool value,Action<bool> changed){var button=new CheckBox {IsChecked=value};AutomationProperties.SetName(button,title);button.Checked+=(_,_)=>changed(true);button.Unchecked+=(_,_)=>changed(false);return Row(title,button);}
        public FrameworkElement Choice<T>(string title,T value,(T Value,string Label)[] choices,Action<T> change,string group) where T:notnull {var panel=new StackPanel();foreach(var choice in choices){var button=new RadioButton {Content=choice.Label,GroupName=group,IsChecked=EqualityComparer<T>.Default.Equals(value,choice.Value)};button.Checked+=(_,_)=>change(choice.Value);panel.Children.Add(button);}return Row(title,panel);}
        public void StylePopup(ComboBox combo){}
        public FrameworkElement ColorGlyph(Color color,bool edit)=>new Border {Background=new SolidColorBrush(color)};
        public void AttachColorPicker(ButtonBase target,Func<string> current,string fallback,Action<string> apply){}
    }
}
