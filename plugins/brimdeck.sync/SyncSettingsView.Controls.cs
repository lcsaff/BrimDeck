using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;
using Path = System.Windows.Shapes.Path;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;
using BrimDeck.PluginContracts;
namespace BrimDeck.Sync;
internal sealed partial class SyncSettingsView : StackPanel
{
 private FontFamily SettingsPanelFont=>_request.Controls?.Font(UiFontRole.Panel)??_request.PanelFont;
 private readonly DesktopViewRequest _request;
 private readonly IPluginContext _context;
 private readonly ClipboardSyncEnvironment _environment;
 private readonly ClipboardSyncService _service;
 private DeckSettings _settings;
 private readonly HashSet<Window> _dialogs = [];
 private bool _detached;
 private int _page=ClipboardSyncSettingsPage;
 private Panel Target=>this;
 private DeckSettings S=>_settings;
 private string TextPrimary=>Tone("SettingsTextPrimary","#F2F2F4");
 private string TextSecondary=>Tone("SettingsTextSecondary","#99999F");
 private string TextTertiary=>(_request.Controls?.IsDark??true)?"#8E8E9A":"#6B6B78";
 private string Surface=>Tone("SettingsSurface","#202024");
 private string Tone(string key,string fallback)=>_request.Controls?.Brush(key) is SolidColorBrush brush?brush.Color.ToString():fallback;
 internal SyncSettingsView(DesktopViewRequest request,IPluginContext context,ClipboardSyncEnvironment environment,ClipboardSyncService service)
 {
  _request=request;_context=context;_environment=environment;_service=service;
  _settings=request.Options.Deserialize<DeckSettings>()??environment.Settings().Copy();
  Loaded+=(_,_)=>{_detached=false;if(!_syncWatching) ShowPage(_page);};
  Unloaded+=(_,_)=>{_detached=true;foreach(var dialog in _dialogs.ToArray())dialog.Close();};
  ClipboardSyncSettings();
 }
 private void ShowPage(int page){_page=page;Children.Clear();ClipboardSyncSettings();}
 private void Change(Action<DeckSettings> change)
 {
  if(_context.Lifetime.IsCancellationRequested)return;
  var before=Snapshot(S);var next=S.Copy();change(next);var after=Snapshot(next);
  var profile=_request.ProfileId;
  var values=_context.ReadSettings(profile) as JsonObject??new();
  foreach(var pair in after)if(!JsonNode.DeepEquals(pair.Value,before[pair.Key]))values[pair.Key]=pair.Value?.DeepClone();
  _context.WriteSettings(profile,values);_settings=next;_service.Apply();
 }
 private JsonObject Snapshot(DeckSettings settings)
  => ((true?settings.PluginValues:settings.PluginGlobals)["brimdeck.sync"] as JsonObject)?.DeepClone().AsObject()??new JsonObject();

 private object FindResource(string key)=>_request.Controls?.Style(key)??new Style();
 private FrameworkElement Row(string title,FrameworkElement content,Func<string>? help=null)=>_request.Controls is{}ui?(help is null?ui.Row(title,content):ui.Row(title,content,help())):new StackPanel{Children={new TextBlock{Text=title},content}};
 private FrameworkElement Toggle(string title,bool value,Action<bool> change,string? help=null)=>_request.Controls is{}ui?(help is null?ui.Toggle(title,value,change):ui.Toggle(title,value,change,help)):FallbackToggle(title,value,change);
 private static FrameworkElement FallbackToggle(string title,bool value,Action<bool> change){var check=new CheckBox{Content=title,IsChecked=value};check.Click+=(_,_)=>change(check.IsChecked==true);return check;}
 private TextBlock TextLine(string text,double size,string color,FontWeight? weight=null)=>new(){Text=text,FontSize=size,Foreground=UI.Brush(color),FontWeight=weight??FontWeights.Normal,FontFamily=SettingsPanelFont};
 private Button ActionButton(string text,Action action,bool primary=false){var button=new Button{Content=text};if(_request.Controls is{}ui)button.Style=ui.Style(primary?"SettingsPrimaryButton":"SettingsButton");button.Click+=(_,_)=>action();return button;}
 private Path Stroke(string path,double width,double height,string color)=>new(){Data=Geometry.Parse(path),Width=width,Height=height,Stretch=Stretch.Fill,Stroke=UI.Brush(color),StrokeThickness=1.5,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round};
 private FrameworkElement CaptionIcon(string kind)=>Stroke("M 1,1 L 9,9 M 9,1 L 1,9",10,10,TextSecondary);
 private Border SegmentBorder(FrameworkElement content){if(_request.Controls is{}ui)return ui.SegmentBorder(content);var border=new Border{Child=content,CornerRadius=new CornerRadius(7),Padding=new Thickness(2),BorderThickness=new Thickness(1)};border.SetResourceReference(Border.BorderBrushProperty,"SettingsBorder");border.SetResourceReference(Border.BackgroundProperty,"SettingsInset");return border;}
 private Hyperlink InlineLink(string text,string url)
 {
  var link=new Hyperlink(new Run(text)){Foreground=UI.Brush((_request.Controls?.IsDark??true)?"#88B0EE":"#2374DE"),TextDecorations=null,ToolTip=url,Cursor=System.Windows.Input.Cursors.Hand};
  void Underline()=>link.TextDecorations=link.IsMouseOver||link.IsKeyboardFocused?TextDecorations.Underline:null;
  link.MouseEnter+=(_,_)=>Underline();link.MouseLeave+=(_,_)=>Underline();
  link.GotKeyboardFocus+=(_,_)=>Underline();link.LostKeyboardFocus+=(_,_)=>Underline();
  link.Click+=(_,_)=>System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url){UseShellExecute=true});System.Windows.Automation.AutomationProperties.SetName(link,text.TrimEnd(' ','↗'));return link;
 }
 private bool Confirm(string title,string message,string action,bool danger=true)=>_request.Controls?.Confirm(title,message,action,danger)??MessageBox.Show(Window.GetWindow(this),message,title,MessageBoxButton.YesNo,MessageBoxImage.Question)==MessageBoxResult.Yes;
 private void ShowDialog(Window dialog)
 {
  if (_detached || _context.Lifetime.IsCancellationRequested) { dialog.Close(); return; }
  _dialogs.Add(dialog);
  try { if(_request.Controls is{}ui)ui.ShowDialog(dialog);else dialog.ShowDialog(); }
  finally { _dialogs.Remove(dialog); }
 }
}
internal static class UI
{
 public static Brush Brush(string color){var brush=new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));brush.Freeze();return brush;}
}
