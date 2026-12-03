using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;
using BrimDeck.PluginContracts;
using BrimDeck.Transfer;
using BrimDeck.Sync;
class Program
{
 static int passed;
 [STAThread] static int Main(string[] args){try{Run(args);Console.WriteLine($"{passed} shelf/sync settings checks passed.");return 0;}catch(Exception error){Console.Error.WriteLine(error);return 1;}}
 static void Check(string name,bool yes){if(!yes)throw new Exception(name);Console.WriteLine("PASS "+name);passed++;}
 static void Run(string[] args){var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};ShelfWheelTests.Run(Check);var folder=Directory.CreateTempSubdirectory("BrimDeckShelfSyncSettings-");var output=Path.GetFullPath(args.Length>0?args[0]:"artifacts/shelf-sync-settings");Directory.CreateDirectory(output);
 var context=new Context();context.Settings.PluginValues["fixture.absent"]=new JsonObject{["future"]=99};context.Settings.PluginGlobals["fixture.absent"]=new JsonObject{["secret"]=73};var shelf=new ShelfPlugin();shelf.Activate(context);var fileShare=new FileShareFixture();var workspace=shelf.Bind(new(folder.FullName,Dispatcher.CurrentDispatcher,()=>context.Settings,()=>new Platform(),()=>false,true){FileShare=()=>fileShare});
 using var sync=new ClipboardSyncPlugin();sync.Activate(context);var sessions=sync.Bind(new(folder.FullName,Dispatcher.CurrentDispatcher,()=>context.Settings,workspace,()=>0));
 var controls=new Controls();var palette=PanelThemes.Resolve(PanelThemes.BuiltIn(PanelThemes.Dark)!);DesktopViewRequest Request(string group)=>new(JsonSerializer.SerializeToNode(context.Settings)!.AsObject(),1,palette,false,null,(color,_)=>color,new("Segoe UI"),_=>new("Segoe UI")){Group=group,Controls=controls,ProfileId="fixture"};
 FrameworkElement View(string group)=>shelf.CreateView("brimdeck.shelf.settings",Request(group))!;
 void Layout(FrameworkElement view,string name){view.Measure(new(690,double.PositiveInfinity));view.Arrange(new(0,0,690,Math.Max(1,view.DesiredSize.Height)));view.UpdateLayout();var rtb=new RenderTargetBitmap(690,Math.Min(900,(int)Math.Ceiling(view.ActualHeight)),96,96,PixelFormats.Pbgra32);rtb.Render(view);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(rtb));using var stream=File.Create(Path.Combine(output,name+".png"));encoder.Save(stream);}
 var layout=View("layout");Layout(layout,"shelf-layout");var arrangement=Walk(layout).OfType<RadioButton>().Where(c=>c.GroupName=="ShelfArrangement").ToArray();
 Check("Arrangement is shown as original two scene cards",arrangement.Length==2&&arrangement.All(card=>card.Content is Viewbox));var scenes=arrangement.Select(card=>(Viewbox)card.Content).Select(box=>(FrameworkElement)box.Child).ToArray();Check("Arrangement scenes retain original 372 by 136 drawing coordinates",scenes.All(scene=>scene.Width==372&&scene.Height==136));
 Check("Clipboard view choices retain all three original scene cards",Walk(layout).OfType<RadioButton>().Count(c=>c.GroupName=="ShelfClipView")==3);Check("File view choices retain all five original scene cards",Walk(layout).OfType<RadioButton>().Count(c=>c.GroupName=="ShelfFileView")==5);
 var slider=Walk(layout).OfType<Slider>().Single();Check("Column width slider describes clipboard share, not reversed file share",Math.Abs(slider.Value-60)<.01);int saved=context.Writes;
 slider.RaiseEvent(new DragStartedEventArgs(0,0){RoutedEvent=Thumb.DragStartedEvent});slider.Value=55;Check("Dragging changes preview without persisting every step",context.Writes==saved&&controls.Preview is not null&&(double?)controls.Preview[nameof(DeckSettings.ShelfFileShare)]==45);slider.RaiseEvent(new DragCompletedEventArgs(0,0,false){RoutedEvent=Thumb.DragCompletedEvent});Check("Drag completion saves once and clears preview",context.Writes==saved+1&&context.Settings.ShelfFileShare==45&&controls.Preview is null);
 arrangement[1].IsChecked=true;Check("Stacked card applies actual arrangement",context.Settings.ShelfArrangement==ShelfArrangement.Stacked);Check("Stacked controls replace width slider in the visible options",Walk(layout).OfType<CheckBox>().Count(c=>c.IsVisible||c.Visibility==Visibility.Visible)>=3);
 var clipboard=View("clipboard");Layout(clipboard,"clipboard");Button ButtonNamed(FrameworkElement parent,string label)=>Walk(parent).OfType<Button>().Single(button=>AutomationProperties.GetName(button)==label);
 ButtonNamed(clipboard,Loc.T("新建剪贴板分类","New clipboard category")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));Check("New clipboard category writes package workspace",workspace.Data.OwnCategories(ShelfSide.Clipboard).Count()==1);
 var category=workspace.Data.OwnCategories(ShelfSide.Clipboard).Single();ButtonNamed(clipboard,Loc.T($"{category.Name}的自动规则",$"{category.Name}: what goes in by itself")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));ButtonNamed(clipboard,Loc.T($"给{category.Name}添加条件",$"Add a condition to {category.Name}")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));Check("Category options edit the real automatic rule",category.Rule?.Conditions.Count==1);
 ButtonNamed(clipboard,Loc.T("新建常用语","New phrase")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));var phrase=Walk(clipboard).OfType<TextBox>().Single(box=>AutomationProperties.GetName(box)==Loc.T("常用语内容","Phrase text"));phrase.Text="fixture phrase";Walk(clipboard).OfType<Button>().Single(button=>button.Content?.ToString()==Loc.T("保存","Save")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));Check("Inline phrase editor persists a favorite entry",workspace.Data.Clips.Any(clip=>clip.Manual&&clip.Text=="fixture phrase"&&clip.Categories.Contains(ShelfData.Favorites)));
 var transfer=View("transfer");ButtonNamed(transfer,Loc.T("新建文件中转分类","New file transfer category")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));Check("Transfer categories edit the independent file category list",workspace.Data.OwnCategories(ShelfSide.Files).Count()==1);Layout(transfer,"transfer");
 ShelfPageChecks.Run(Check,shelf,workspace,()=>Request(""),edit=>edit(context.Settings),output,fileShare);
 context.Owner="brimdeck.sync";var syncView=sync.CreateView("brimdeck.sync.settings",Request(""))!;Layout(syncView,"sync");var cards=Walk(syncView).OfType<Border>().Where(border=>border.CornerRadius==new CornerRadius(8)&&border.Padding.Left==16&&border.BorderThickness==new Thickness(1)).ToArray();Check("Sync exposes original three connection state cards",cards.Length==3);Check("Sync cards preserve the original 10 DIP separation and 14 DIP vertical inset",cards.All(card=>card.Margin.Bottom==10&&card.Padding.Top==14));Check("Disconnected cards offer one connect action each",Walk(syncView).OfType<Button>().Count(button=>new[]{Loc.T("配对","Pair"),Loc.T("关联设备","Link a device"),Loc.T("登录","Sign in")}.Contains(button.Content?.ToString()))==3);Check("Disconnected sync cards do not expose automatic-sync switches",!Walk(syncView).OfType<CheckBox>().Any());
 var boxType=typeof(ClipboardSyncPlugin).Assembly.GetType("BrimDeck.Sync.SyncCodeBox")!;var code=(FrameworkElement)Activator.CreateInstance(boxType)!;boxType.GetProperty("Text")!.SetValue(code,"12-3 456a7");Check("Original six-cell code control normalizes pasted digits",(string)boxType.GetProperty("Text")!.GetValue(code)! == "123456");Check("Pairing code retains original cell geometry",code.Width==302&&code.Height==50);
 Check("Settings edits retain unrelated package objects without nesting any package containers",(int?)context.Settings.PluginValues["fixture.absent"]?["future"]==99&&(int?)context.Settings.PluginGlobals["fixture.absent"]?["secret"]==73&&context.LastWrite is not null&&!context.LastWrite.ContainsKey("PluginValues")&&!context.LastWrite.ContainsKey("PluginGlobals"));
 syncView.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));((IDisposable)shelf).Dispose();folder.Delete(true);
 }
 static IEnumerable<DependencyObject> Walk(DependencyObject item){yield return item;foreach(var child in LogicalTreeHelper.GetChildren(item).OfType<DependencyObject>())foreach(var inner in Walk(child))yield return inner;}
}
class Context:IPluginContext
{
 public string Owner="brimdeck.shelf";public DeckSettings Settings=new(){ClipboardRecord=false,ClipboardPage=false};public int Writes;public JsonObject? LastWrite;public string PluginId=>Owner;public CancellationToken Lifetime=>CancellationToken.None;public void Register(PluginContribution c){}public void Own(IDisposable r){}public void Publish(string id,JsonNode? state){}public byte[] ReadResource(string p)=>[];
 public JsonNode? ReadSettings(string? profile)=>(profile is null?Settings.PluginGlobals:Settings.PluginValues)[Owner]?.DeepClone()??new JsonObject();
 public void WriteSettings(string? profile,JsonNode? values){if(values is JsonObject data&&(data.ContainsKey("PluginValues")||data.ContainsKey("PluginGlobals")))throw new Exception("An owning package cannot persist all package containers");Writes++;LastWrite=values?.DeepClone().AsObject();(profile is null?Settings.PluginGlobals:Settings.PluginValues)[Owner]=values?.DeepClone();}
}

class Platform:IShelfPlatform{public bool Put(DataObject data)=>true;public void Paste(nint target,Action<PasteResult> done)=>done(PasteResult.Copied);public bool ReleaseFileIcons()=>true;public void Dispose(){}}
class Controls:IDesktopSettingsControls
{
 public JsonObject? Preview; public bool IsDark=>true; public Brush Brush(string key)=>new SolidColorBrush((Color)ColorConverter.ConvertFromString(key switch{"SettingsTextPrimary"=>"#F1F1F4","SettingsTextSecondary"=>"#A5A5AF","SettingsSurface"=>"#141416","SettingsInset"=>"#25252B","SettingsAccent"=>"#348AEB","SettingsError"=>"#F0A6AA",_=>"#42424B"}));public Style Style(string key)=>new(key.Contains("Field")?typeof(TextBox):key.Contains("Slider")?typeof(Slider):key.Contains("Combo")?typeof(ComboBox):key.Contains("Chip")?typeof(ToggleButton):key.Contains("Choice")?typeof(RadioButton):typeof(Button));public Brush Divider=>Brushes.Gray;public FrameworkElement Label(string t)=>new TextBlock{Text=t};public FrameworkElement Section(string t)=>new TextBlock{Text=t,Height=20,Margin=new Thickness(0,0,0,6)};public FrameworkElement Group(params FrameworkElement[] rows){var panel=new StackPanel{Margin=new Thickness(0,0,0,28)};foreach(var row in rows)panel.Children.Add(row);return panel;}public FrameworkElement Row(string title,FrameworkElement content)=>new Grid{MinHeight=44,Children={new TextBlock{Text=title,VerticalAlignment=VerticalAlignment.Center},new Border{Child=content,HorizontalAlignment=HorizontalAlignment.Right}}};public FrameworkElement Toggle(string title,bool on,Action<bool> change){var check=new CheckBox{Content=title,IsChecked=on};check.Click+=(_,_)=>change(check.IsChecked==true);return check;}public FrameworkElement Choice<T>(string title,T value,(T Value,string Label)[] options,Action<T> change,string group)where T:notnull{var combo=new ComboBox{ItemsSource=options.Select(o=>o.Label).ToArray(),SelectedIndex=Array.FindIndex(options,o=>o.Value.Equals(value))};combo.SelectionChanged+=(_,_)=>{if(combo.SelectedIndex>=0)change(options[combo.SelectedIndex].Value);};return Row(title,combo);}public void StylePopup(ComboBox combo){}public FrameworkElement ColorGlyph(Color color,bool edit)=>new Border();public void AttachColorPicker(ButtonBase target,Func<string> current,string fallback,Action<string> apply){}public void PreviewOptions(string id,JsonObject? patch)=>Preview=patch;
}


internal sealed class FileShareFixture:IDesktopFileShare
{
 public string Label=>"Fixture file share";public bool Available=>true;public bool HasOpenShare{get;set;}public int Calls;public int Inboxes;public string? ReceiveLabel=>"Fixture inbox";public void ReceiveFiles(Window? owner)=>Inboxes++;
 public void Share(Window? owner,IReadOnlyList<string> paths)=>Calls++;
}
