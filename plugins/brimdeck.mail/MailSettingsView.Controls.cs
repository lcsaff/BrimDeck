using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using BrimDeck.Core;
using BrimDeck.Core.Mail;
using BrimDeck.DesktopContracts;
using BrimDeck.PluginContracts;
using Path=System.Windows.Shapes.Path;
namespace BrimDeck.Mail;
internal sealed partial class MailSettingsView:StackPanel
{
 private FontFamily SettingsPanelFont=>_request.Controls?.Font(UiFontRole.Panel)??_request.PanelFont;
 private readonly DesktopViewRequest _request;private readonly IPluginContext _context;private readonly MailEnvironment _environment;private readonly MailCenter _center;private readonly INoticesDesktop? _notices;private readonly IDesktopNoticeSettingsData? _noticeData;private readonly Func<string,byte[]?> _readIcon;private DeckSettings _settings;private readonly HashSet<Window> _dialogs=[];
 private Panel Target=>this;private Panel _content=>this;private DeckSettings S=>_settings;private MailSettingsPalette _palette=>new(_request.Controls?.IsDark??true);private string TextPrimary=>_palette.Primary;private string TextSecondary=>_palette.Secondary;private string TextTertiary=>_palette.Tertiary;private string CautionColor=>_palette.Caution;
 internal MailSettingsView(DesktopViewRequest request,IPluginContext context,MailEnvironment environment,MailCenter center,INoticesDesktop? notices,IDesktopNoticeSettingsData? noticeData,Func<string,byte[]?> readIcon){_request=request;_context=context;_environment=environment;_center=center;_notices=notices;_noticeData=noticeData;_readIcon=readIcon;_settings=request.Options.Deserialize<DeckSettings>()??new();_settings.MailAccounts=environment.Accounts().Select(account=>account.Copy()).ToList();Unloaded+=(_,_)=>{foreach(var dialog in _dialogs.ToArray())dialog.Close();};MailSettings();}
 private void ShowPage(int page){Children.Clear();MailSettings();}
 private void Change(Action<DeckSettings> change)
 {
  if(_context.Lifetime.IsCancellationRequested)return;
  var before=Snapshot(S);var next=S.Copy();change(next);var after=Snapshot(next);
  string? profile=null;
  var values=_context.ReadSettings(profile) as JsonObject??new();
  foreach(var pair in after)if(!JsonNode.DeepEquals(pair.Value,before[pair.Key]))values[pair.Key]=pair.Value?.DeepClone();
  _context.WriteSettings(profile,values);_settings=next;_center.ApplySettings();
 }
 private JsonObject Snapshot(DeckSettings settings)
  => ((false?settings.PluginValues:settings.PluginGlobals)["brimdeck.mail"] as JsonObject)?.DeepClone().AsObject()??new JsonObject();

 private object FindResource(string key)=>_request.Controls?.Style(key)??new Style();
 private void Group(params FrameworkElement[] rows){var group=_request.Controls?.Group(rows);if(group is null){var stack=new StackPanel();foreach(var row in rows)stack.Children.Add(row);group=stack;}Target.Children.Add(group);}
 private void SectionTitle(string title,Func<string>? help=null)=>SectionTitle(title,null,help);
 private void SectionTitle(string title,FrameworkElement? action,Func<string>? help=null)
 {
  if(_request.Controls is{}ui){Target.Children.Add(ui.Section(title,action,help?.Invoke()));return;}
  var row=new Grid{Height=20,Margin=new Thickness(0,0,0,6)};row.Children.Add(new TextBlock{Text=title});
  if(action is not null){action.HorizontalAlignment=HorizontalAlignment.Right;row.Children.Add(action);}Target.Children.Add(row);
 }

 private TextBlock TextLine(string text,double size,string color,FontWeight? weight=null)=>new(){Text=text,FontSize=size,Foreground=UI.Brush(color),FontWeight=weight??FontWeights.Normal,FontFamily=SettingsPanelFont};
 private Button ActionButton(string text,Action action,bool primary=false){var button=new Button{Content=text};if(_request.Controls is{}ui)button.Style=ui.Style(primary?"SettingsPrimaryButton":"SettingsButton");button.Click+=(_,_)=>action();return button;}
 private Path Stroke(string path,double width,double height,string color)=>new(){Data=Geometry.Parse(path),Width=width,Height=height,Stretch=Stretch.Fill,Stroke=UI.Brush(color),StrokeThickness=1.5,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round};
 private FrameworkElement HelpIcon(string title,Func<string> help,double size)=>_request.Controls?.HelpIcon(title,help(),size)??new TextBlock{Text="ⓘ",FontSize=size,Foreground=UI.Brush(TextTertiary),Margin=new Thickness(6,0,0,0),ToolTip=help(),VerticalAlignment=VerticalAlignment.Center};
 private Button ChevronButton(string name,Action action){var button=ActionButton("",action);button.Style=_request.Controls?.Style("SettingsGlyphButton");button.Content=Stroke("M 2,1 L 6,5 L 2,9",8,10,TextSecondary);button.Width=24;button.Height=24;AutomationProperties.SetName(button,name);return button;}
 private static void PointArrow(Button button,bool down){if(button.Content is FrameworkElement arrow){arrow.RenderTransformOrigin=new Point(.5,.5);arrow.RenderTransform=down?new RotateTransform(90):null;}}
 private Button RemoveButton(string name,Action remove){var button=ActionButton("",remove);button.Style=_request.Controls?.Style("SettingsGlyphButton");button.Content=Stroke("M 0,0 L 8,8 M 8,0 L 0,8",8,8,TextSecondary);button.Width=24;button.Height=26;AutomationProperties.SetName(button,Loc.T("移除 ","Remove ")+name);return button;}
 private Hyperlink InlineLink(string text,string url)
 {
  var link=new Hyperlink(new Run(text)){Foreground=UI.Brush(_palette.Link),TextDecorations=null,ToolTip=url,Cursor=System.Windows.Input.Cursors.Hand};
  void Underline()=>link.TextDecorations=link.IsMouseOver||link.IsKeyboardFocused?TextDecorations.Underline:null;
  link.MouseEnter+=(_,_)=>Underline();link.MouseLeave+=(_,_)=>Underline();
  link.GotKeyboardFocus+=(_,_)=>Underline();link.LostKeyboardFocus+=(_,_)=>Underline();
  link.Click+=(_,_)=>UI.OpenUrl(url);System.Windows.Automation.AutomationProperties.SetName(link,text.TrimEnd(' ','↗'));return link;
 }
 private void NoticesOffRow()=>Target.Children.Add(_request.Controls?.Placement("brimdeck.mail.settings","mail.off")??new StackPanel());
 private static void CenterInColumn(FrameworkElement view){view.HorizontalAlignment=HorizontalAlignment.Center;view.VerticalAlignment=VerticalAlignment.Center;if(view is CheckBox check)check.Padding=new Thickness(0);}
 private CheckBox NoticeToggle(string title,bool value,Action<bool> change){var check=new CheckBox{Style=_request.Controls?.Style("SettingsToggle"),IsChecked=value,VerticalAlignment=VerticalAlignment.Center};AutomationProperties.SetName(check,title);check.Click+=(_,_)=>change(check.IsChecked==true);return check;}
 private bool Confirm(string title,string message,string action,bool danger=true,FrameworkElement? subject=null)=>_request.Controls?.Confirm(title,message,action,danger)??MessageBox.Show(Window.GetWindow(this),message,title,MessageBoxButton.YesNo)==MessageBoxResult.Yes;
 private void FieldFocus(Border frame,UIElement input,Func<Brush> rest)=>input.IsKeyboardFocusWithinChanged+=(_,_)=>frame.BorderBrush=input.IsKeyboardFocusWithin?UI.Brush(_palette.Accent):rest();
 private sealed record SyncDialogShell(Window Window,StackPanel Body);
 private SyncDialogShell SyncDialog(string title,double width,FrameworkElement heading){var window=new Window{Title=title,Width=width,SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterOwner,ShowInTaskbar=false,FontFamily=SettingsPanelFont};var body=new StackPanel{Margin=new Thickness(24,16,24,24)};var grid=new Grid();grid.RowDefinitions.Add(new(){Height=GridLength.Auto});grid.RowDefinitions.Add(new(){Height=GridLength.Auto});heading.Margin=new Thickness(24,9,56,0);heading.MinHeight=34;grid.Children.Add(heading);var close=ActionButton("",window.Close);close.Style=_request.Controls?.Style("SettingsCloseButton");close.Content=Stroke("M 1,1 L 9,9 M 9,1 L 1,9",10,10,TextSecondary);close.Width=close.Height=32;close.Padding=new Thickness(0);close.Margin=new Thickness(0,10,10,0);close.HorizontalAlignment=HorizontalAlignment.Right;close.VerticalAlignment=VerticalAlignment.Top;close.IsCancel=true;System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(close,true);AutomationProperties.SetName(close,Loc.T("关闭","Close"));grid.Children.Add(close);Grid.SetRow(body,1);grid.Children.Add(body);var frame=new Border{Child=grid,BorderThickness=new Thickness(1)};frame.SetResourceReference(Border.BorderBrushProperty,"SettingsBorder");frame.SetResourceReference(Border.BackgroundProperty,"SettingsSurface");window.Content=frame;return new(window,body);}
 private void ShowDialog(Window dialog){_dialogs.Add(dialog);using var stop=_context.Lifetime.Register(()=>dialog.Dispatcher.BeginInvoke(dialog.Close));try{if(_request.Controls is{}ui)ui.ShowDialog(dialog);else dialog.ShowDialog();}finally{_dialogs.Remove(dialog);}}
}
internal static class Soft{internal static bool Enabled=>SystemParameters.ClientAreaAnimation;}
internal static class UI{public static Brush Brush(string color){var brush=new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));brush.Freeze();return brush;}public static double PixelsPerDip(Visual view)=>VisualTreeHelper.GetDpi(view).PixelsPerDip;public static void OpenUrl(string url)=>System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url){UseShellExecute=true});}
