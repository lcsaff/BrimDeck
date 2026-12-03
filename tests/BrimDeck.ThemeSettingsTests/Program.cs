using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Markup;
using System.Xml.Linq;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;
#if !BEFORE
using BrimDeck.Themes;
#endif

internal static class Program
{
 [STAThread] private static int Main(string[] args)
 {
  try { Run(args); return 0; } catch(Exception error) {Console.Error.WriteLine(error);return 1;}
 }
 private static void Run(string[] args)
 {
  string root=Path.GetFullPath(args[0]), output=Path.GetFullPath(args[1]); Directory.CreateDirectory(output);
  var app=new Application(); var resources=Resources(root); app.Resources=resources;
  var temp=Directory.CreateTempSubdirectory("BrimDeckThemeVisual-");
  try {
   PanelThemes.UseContributions(Directory.GetFiles(Path.Combine(root,"plugins/brimdeck.themes/Themes"),"*.json").ToDictionary(path=>Path.GetFileNameWithoutExtension(path)!,File.ReadAllText));
   var desktop=DispatchProxy.Create<IDesktopPlatform,DesktopProxy>(); var state=(DesktopProxy)(object)desktop;
   state.Folder=temp.FullName;
   var palette=PanelThemes.Resolve(PanelThemes.BuiltIn(PanelThemes.Dark)!);
   var controls=new Controls(resources);
   var request=new DesktopViewRequest(new(),1,palette,false,null,(color,_)=>color,new("Segoe UI"),_=>new("Segoe UI")){Controls=controls};
#if BEFORE
   var assembly=Assembly.LoadFrom(Path.Combine(root,".artifacts/experience-complete-final-portable/BrimDeck/plugins/brimdeck.themes/BrimDeck.Themes.dll"));
   var plugin=Activator.CreateInstance(assembly.GetType("BrimDeck.Themes.ThemePlugin")!)!;
   ((IDesktopBinding)plugin).Attach(desktop);
   var view=((IDesktopViewFactory)plugin).CreateView("brimdeck.themes.settings",request)!;
#else
   var view=new ThemeSettingsView(desktop,request,CancellationToken.None).Build();
#endif
   var frame=new Border {Background=Brush("#141416"),Child=view,Width=690};
   frame.Measure(new(690,double.PositiveInfinity));frame.Arrange(new(0,0,690,frame.DesiredSize.Height));frame.UpdateLayout();
   Save(frame,Path.Combine(output,"themes.png"),690,668);
   // Pixel positions are the original 6b1be settings-08-theme viewport at x227,y117.
   // At the first card's capsule centre, the original preview is 168 DIP wide and black.
   var rendered=Render(frame,690,668);
   int DarkRun(int y,int from,int to) {int count=0;for(int x=from;x<to;x++){var c=Pixel(rendered,x,y);if(c.R<20&&c.G<20&&c.B<20)count++;}return count;}
   // Probe below the glyph ink (baseline screen y210, content origin y115) so font rasterization cannot change the surface measurement.
   Check(DarkRun(95,20,210)>130,"first theme preview reproduces the original capsule width and vertical placement");
   var cards=Walk(view).OfType<RadioButton>().Where(c=>c.GroupName=="PanelTheme").Take(3).ToArray();
   var boxes=cards.Select(c=>c.TransformToAncestor(frame).TransformBounds(new(0,0,c.ActualWidth,c.ActualHeight))).ToArray();
   Check(boxes.Length==3&&Math.Abs(boxes[1].X-boxes[0].X-234)<1&&Math.Abs(boxes[2].X-boxes[1].X-234)<1,"basic card spacing matches the original three-column viewport");
   cards[0].IsChecked=true; Check(state.Settings.PanelTheme==PanelThemes.SystemId,"selecting the system card applies its stable theme id");
   cards[1].IsChecked=true;
   var chips=Walk(view).OfType<Button>().Where(b=>b.ToolTip?.ToString()=="fixture-picker").ToArray();
   Check(chips.Length>=3,"color editor binds real picker callbacks");
#if !BEFORE
   var themePlugin = new ThemePlugin(); themePlugin.Attach(desktop);
   Check(themePlugin.GetType().GetInterfaces().Any(type=>type.Name=="IDesktopSettingsReset"),
       "theme package exposes original page reset through the generic host capability");
   state.Settings.PanelTheme=PanelThemes.Light;state.Settings.ClockStyle=ClockStyle.Digits;
   state.Settings.ClockCustomColor="#AABBCC";
   state.Settings.PluginValues["fixture.absent"]=new System.Text.Json.Nodes.JsonObject{["future"]=17};
   state.Settings.ThemeChoices["fixture.other"]=new ThemeChoices();
   themePlugin.ResetSettings("brimdeck.themes.settings","themes",null,palette);
   Check(state.Settings.PanelTheme==new DeckSettings().PanelTheme&&state.Settings.ClockStyle==new DeckSettings().ClockStyle
       &&state.Settings.ClockCustomColor==new DeckSettings().ClockCustomColor,"theme reset restores the original palette and clock fields");
   Check(state.Settings.ThemeChoices.ContainsKey("fixture.other")&&(int?)state.Settings.PluginValues["fixture.absent"]?["future"]==17,
       "theme reset preserves other remembered themes and absent package values");
   Directory.CreateDirectory(Path.Combine(temp.FullName,"themes"));
   string themePath=Path.Combine(temp.FullName,"themes/parity.json");
   string original="""
   { // keep this author comment
     "formatVersion":1,"id":"parity","name":"Parity","base":"dark",
     "colors":{"surface":"#182838"},"apps":{"codex":"#54B098"},
     "dusk":{"colors":{"surface":"#283848"}},"night":{"colors":{"surface":"#121212"}},
     "daylight":{"day":"06:45","night":"19:30"},"custom":{"untouched":true}
   }
   """;
   File.WriteAllText(themePath,original);state.Settings.PanelTheme="parity";
   view=new ThemeSettingsView(desktop,request,CancellationToken.None).Build();frame.Child=view;
   void Layout(){frame.Measure(new(690,double.PositiveInfinity));frame.Arrange(new(0,0,690,frame.DesiredSize.Height));frame.UpdateLayout();}
   T Find<T>(string id)where T:FrameworkElement=>Logical(view).OfType<T>().Single(item=>System.Windows.Automation.AutomationProperties.GetAutomationId(item)==id);
   void Click(string id)=>Find<Button>(id).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
   Layout();Click("theme.advanced");Layout();
   string previous=Find<TextBox>("theme.color.textPrimary").Text;
   Find<TextBox>("theme.color.surface").Text="#F0F0F0";
   Check(Find<TextBox>("theme.color.textPrimary").Text!=previous,"background seed still derives its readable foreground");
   Find<TextBox>("theme.app.codex").Text="#AABBCC";
   Find<TextBox>("theme.effect.shadowBlur").Text="27";
   Check(File.ReadAllText(themePath)==original,"editor changes remain drafts before saving");
   Find<ComboBox>("theme.look").SelectedIndex=1;
   Find<TextBox>("theme.color.reminder").Text="#ABCDEF";
   Find<ComboBox>("theme.look").SelectedIndex=2;
   Check(Find<TextBox>("theme.app.codex").Text=="#AABBCC","night preview inherits the unsaved day layer without stamping an override");
   Find<TextBox>("theme.color.indicator").Text="#123456";
   Find<ComboBox>("theme.look").SelectedIndex=0;
   Check(Find<TextBox>("theme.app.codex").Text=="#AABBCC","switching look retains the day app draft");
   Check(Find<TextBox>("theme.effect.shadowBlur").Text=="27","switching look retains the day effect draft");
   Click("theme.save");
   var saved=PanelThemes.Parse(File.ReadAllText(themePath));
   Check(saved.Apps?["codex"]=="#AABBCC"&&saved.Effects?.ShadowBlur==27,"saving retains edited apps and numeric effects");
   Check(saved.Night?.Apps==null||!saved.Night.Apps.ContainsKey("codex"),"saving an inherited app color does not flatten it into the night layer");
   Check(saved.Dusk?.Colors?["reminder"]=="#ABCDEF"&&saved.Night?.Colors?["indicator"]=="#123456","saving commits all three independent look drafts");
   Check(File.ReadAllText(themePath).Contains("keep this author comment")&&File.ReadAllText(themePath).Contains("untouched"),"saving preserves comments and unrelated file members");
   Layout();
   var editor=Logical(view).OfType<Button>().Single(button=>System.Windows.Automation.AutomationProperties.GetAutomationId(button)=="theme.advanced").TransformToAncestor(frame).Transform(new Point()).Y-250;
   SaveOffset(frame,Path.Combine(output,"editor.png"),690,900,Math.Max(0,editor));
   int previousReload=state.Reloads;Click("theme.reload");Check(state.Reloads>previousReload,"reload continues through the desktop appearance facade");
#endif
   Console.WriteLine("Theme settings visual and interaction checks passed.");
  } finally {temp.Delete(true);}
 }
 private static void Check(bool condition,string label){if(!condition)throw new Exception(label);Console.WriteLine("PASS "+label);}
 private static IEnumerable<DependencyObject> Walk(DependencyObject item){yield return item;for(int i=0;i<VisualTreeHelper.GetChildrenCount(item);i++)foreach(var child in Walk(VisualTreeHelper.GetChild(item,i)))yield return child;}
 private static IEnumerable<DependencyObject> Logical(DependencyObject item){yield return item;foreach(var child in LogicalTreeHelper.GetChildren(item).OfType<DependencyObject>())foreach(var inner in Logical(child))yield return inner;}
 private static SolidColorBrush Brush(string hex)=>new((Color)ColorConverter.ConvertFromString(hex));
 private static RenderTargetBitmap Render(Visual view,int width,int height){var target=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);target.Render(view);return target;}
 private static Color Pixel(BitmapSource image,int x,int y){var bytes=new byte[4];image.CopyPixels(new Int32Rect(x,y,1,1),bytes,4,0);return Color.FromArgb(bytes[3],bytes[2],bytes[1],bytes[0]);}
 private static void Save(Visual view,string path,int width,int height){var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(Render(view,width,height)));using var stream=File.Create(path);encoder.Save(stream);}
 private static void SaveOffset(FrameworkElement source,string path,int width,int height,double offset){var full=Render(source,width,(int)Math.Ceiling(source.ActualHeight));int top=(int)Math.Floor(offset);var cropped=new CroppedBitmap(full,new Int32Rect(0,top,width,Math.Min(height,full.PixelHeight-top)));var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(cropped));using var file=File.Create(path);encoder.Save(file);}
 private static ResourceDictionary Resources(string root)
 {
  var result=new ResourceDictionary();
  foreach(var (key,value) in new[]{("SettingsTextPrimary","#F1F1F4"),("SettingsTextSecondary","#A5A5AF"),("SettingsTextTertiary","#8E8E9A"),("SettingsInset","#25252B"),("SettingsBorder","#42424B"),("SettingsDivider","#2D2D33"),("SettingsRowDivider","#242429"),("SettingsAccent","#348AEB"),("SettingsInput","#202026"),("SettingsInputBorder","#6F6F79"),("SettingsNegative","#F0A6AA")}) result[key]=Brush(value);
  string resource=Path.Combine(root,"src/BrimDeck/SettingsResources.xaml");var doc=XDocument.Load(resource);XNamespace x="http://schemas.microsoft.com/winfx/2006/xaml";
  var names=new[]{"SettingsFocus","SettingsCardFocus","SettingsChoice","SettingsAddCard","SettingsSaveCard","SettingsButton","SettingsLink"};
  var selected=doc.Root!.Elements().Where(e=>names.Contains((string?)e.Attribute(x+"Key"))).Select(e=>new XElement(e)).ToArray();
  foreach(var attribute in selected.SelectMany(e=>e.Descendants().Attributes()).Where(a=>a.Name.LocalName=="ContentTemplateSelector").ToArray())attribute.Remove();
  var dictionary=new XElement(doc.Root.Name,doc.Root.Attributes().Where(a=>a.IsNamespaceDeclaration),selected);
  result.MergedDictionaries.Add((ResourceDictionary)XamlReader.Parse(dictionary.ToString()));
  result["SettingsCombo"]=new Style(typeof(ComboBox));result["SettingsSlider"]=new Style(typeof(Slider));result["SettingsToggle"]=new Style(typeof(CheckBox));return result;
 }
}
public class DesktopProxy:DispatchProxy
{
 public string Folder=""; public int Reloads; public DeckSettings Settings=new(){PanelTheme=PanelThemes.Dark};
 protected override object? Invoke(MethodInfo? method,object?[]? args)=>method!.Name switch
 {"get_DataDirectory"=>Folder,"Profile"=>Settings,"get_Settings"=>Settings,"ApplyProfile" or "SaveProfile"=>Apply(args),"ReloadPanelAppearance"=>Reload(),_=>throw new NotSupportedException(method.Name)};
 private object? Reload(){Reloads++;return null;}
 private object? Apply(object?[]? args){Settings=(DeckSettings)args![1]!;return null;}
}
internal sealed class Controls(ResourceDictionary resources):IDesktopSettingsControls
{
 public Style Style(string key)=>(Style)resources[key];public FrameworkElement Label(string title)=>new TextBlock{Text=title};public Brush Divider=>Brushes.Gray;
 public FrameworkElement Row(string title,FrameworkElement content){var row=new Grid{MinHeight=44};row.ColumnDefinitions.Add(new());row.ColumnDefinitions.Add(new(){Width=GridLength.Auto});var labels=new StackPanel{VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,12,0)};labels.Children.Add(new TextBlock{Text=title,FontSize=13,FontWeight=FontWeights.SemiBold,Foreground=Brushes.LightGray,VerticalAlignment=VerticalAlignment.Center});row.Children.Add(labels);Grid.SetColumn(content,1);content.HorizontalAlignment=HorizontalAlignment.Right;content.VerticalAlignment=VerticalAlignment.Center;row.Children.Add(content);return row;}
 public FrameworkElement Section(string title)=>new Border{Height=20,Margin=new Thickness(0,0,0,6),Child=new TextBlock{Text=title,FontSize=11,Foreground=Brushes.LightGray,VerticalAlignment=VerticalAlignment.Center}};
 public FrameworkElement Group(params FrameworkElement[] rows){var stack=new StackPanel();foreach(var row in rows){if(stack.Children.Count>0)stack.Children.Add(new Border{Height=1,Background=Brushes.DimGray});stack.Children.Add(row);}return new Border{Child=stack,BorderThickness=new Thickness(0,1,0,0),BorderBrush=Brushes.DimGray,Margin=new Thickness(0,0,0,28)};}
 public FrameworkElement Toggle(string title,bool value,Action<bool> change)=>new CheckBox{Content=title,IsChecked=value};
 public FrameworkElement Choice<T>(string title,T value,(T Value,string Label)[] choices,Action<T> change,string group)where T:notnull=>new ComboBox();
 public void StylePopup(ComboBox combo){}public FrameworkElement ColorGlyph(Color color,bool edit)=>new Border{Background=new SolidColorBrush(color)};
 public void AttachColorPicker(ButtonBase button,Func<string> current,string fallback,Action<string> apply){button.ToolTip="fixture-picker";button.Click+=(_,_)=>apply("#AABBCC");}
}
