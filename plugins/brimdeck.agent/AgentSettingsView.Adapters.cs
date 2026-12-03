using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.Core.Agents;
using BrimDeck.Core.Notices;
using BrimDeck.DesktopContracts;
namespace BrimDeck.Agent;
internal sealed partial class AgentSettingsView
{
 private void RefreshSavedOptions()
 {
  if (_context.ReadSettings(null) is System.Text.Json.Nodes.JsonObject saved)
   _settings.PluginGlobals["brimdeck.agent"] = saved.DeepClone();
 }
 private static IEnumerable<DependencyObject> Descendants(DependencyObject root){yield return root;foreach(var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())foreach(var item in Descendants(child))yield return item;}
 private static bool CopyText(string text){for(int attempt=0;attempt<5;attempt++){try{Clipboard.SetDataObject(new DataObject(DataFormats.UnicodeText,text),true);return true;}catch(System.Runtime.InteropServices.ExternalException){Thread.Sleep(30);}}return false;}
 private Button GlyphButton(string path,double width,double height,string label,Action action){var button=ActionButton("",action);button.Style=_request.Controls?.Style("SettingsGlyphButton");button.Content=Stroke(path,width,height,TextSecondary);AutomationProperties.SetName(button,label);return button;}

 private string Surface=>_palette.Surface;
 private FrameworkElement Row(string title,FrameworkElement content,FrameworkElement? note=null,Func<string>? help=null){var row=_request.Controls is{}ui?(help is null?ui.Row(title,content):ui.Row(title,content,help())):new Grid{Children={new TextBlock{Text=title},content}};if(note is not null&&row is Grid grid&&grid.Children[0] is Panel labels)labels.Children.Add(note);return row;}
 private bool Confirm(string title,string message,string action,bool danger=true)=>_request.Controls?.Confirm(title,message,action,danger)??MessageBox.Show(Window.GetWindow(this),message,title,MessageBoxButton.YesNo)==MessageBoxResult.Yes;
 private void ShowDialog(Window dialog){_dialogs.Add(dialog);using var stop=_context.Lifetime.Register(()=>dialog.Dispatcher.BeginInvoke(dialog.Close));try{if(_request.Controls is{}ui)ui.ShowDialog(dialog);else dialog.ShowDialog();}finally{_dialogs.Remove(dialog);}}
 private FrameworkElement CaptionIcon(string kind)=>Stroke("M 1,1 L 9,9 M 9,1 L 1,9",10,10,TextSecondary);
 private Border SegmentBorder(FrameworkElement content)=>_request.Controls?.SegmentBorder(content)??new Border{Child=content};
 private void FieldFocus(Border frame,UIElement input,Func<Brush> rest)=>input.IsKeyboardFocusWithinChanged+=(_,_)=>frame.BorderBrush=input.IsKeyboardFocusWithin?UI.Brush(_palette.Accent):rest();
 private void TogglePopup(Button button,Popup popup){_request.Controls?.AttachPopup(popup);popup.Opened+=(_,_)=>_shownPopups.Add(popup);popup.Closed+=(_,_)=>_shownPopups.Remove(popup);button.Click+=(_,_)=>popup.IsOpen=!popup.IsOpen;}
 private ComboBox ProfileCombo(string name,IReadOnlyList<string> options,int selected,Action<int> chosen,double width=200){var combo=new ComboBox{Width=width,Style=(Style)FindResource("SettingsCombo"),ItemsSource=options.ToList(),SelectedIndex=Math.Clamp(selected,0,options.Count-1)};AutomationProperties.SetName(combo,name);_request.Controls?.StylePopup(combo);int last=combo.SelectedIndex;combo.SelectionChanged+=(_,_)=>{if(combo.SelectedIndex<0||combo.SelectedIndex==last)return;last=combo.SelectedIndex;chosen(last);};return combo;}
 private FrameworkElement SoundCombo(NoticeLevel level,NoticeStyle style,Action<Action<NoticeStyle>> edit,string label,double width=200)=>_noticeData?.SoundChoice(_request,level,style,edit,label,width)??new ComboBox{Width=width,ItemsSource=new[]{Loc.T("需要通知插件","Notifications plugin required")},SelectedIndex=0,IsEnabled=false};
 private (Slider Slider,TextBox Value) NumericControls(string title,double value,double min,double max,double step,string unit,Action<double> change,double[]? steps=null){var choices=steps??new[]{min,max};int at=Enumerable.Range(0,choices.Length).MinBy(i=>Math.Abs(choices[i]-value));var slider=new Slider{Style=(Style)FindResource("SettingsSlider"),Minimum=0,Maximum=Math.Max(0,choices.Length-1),Value=at,TickFrequency=1,IsSnapToTickEnabled=true,SmallChange=1,LargeChange=1,IsMoveToPointEnabled=true};AutomationProperties.SetName(slider,title);slider.ValueChanged+=(_,_)=>change(choices[Math.Clamp((int)Math.Round(slider.Value),0,choices.Length-1)]);return (slider,new TextBox{Text=value.ToString(System.Globalization.CultureInfo.InvariantCulture)});}
 private static bool Glows(bool liquid,bool light)=>light||!liquid;
 private FrameworkElement NoticeAppIcon(string name,string? iconRef,double size,IDesktopNoticeSettingsData? notices)
 {
  var frame=new Grid{Width=size,Height=size};
  var fallback=new Border{CornerRadius=new CornerRadius(size*.25),Background=UI.Brush(_palette.Inset),Child=new TextBlock{Text=name.Length>0?name[..1]:"?",FontSize=size*.6,Foreground=UI.Brush(TextSecondary),HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center}};
  var image=new Image{Width=size,Height=size,Stretch=Stretch.Uniform};RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.HighQuality);
  frame.Children.Add(fallback);frame.Children.Add(image);
  void Refresh(){if(iconRef is not null&&_agents.GetIcon(iconRef,out _) is{}bitmap){image.Source=bitmap;fallback.Visibility=Visibility.Collapsed;}}
  void Loaded(string reference){if(reference==iconRef)Refresh();}
  frame.Loaded+=(_,_)=>{_agents.IconLoaded+=Loaded;Refresh();};
  frame.Unloaded+=(_,_)=>_agents.IconLoaded-=Loaded;
  Refresh();return frame;
 }

}

internal static class PopupMotion{public static void AfterClose(Action action)=>Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background,action);}
internal static class Soft
{
 internal static bool Enabled=>SystemParameters.ClientAreaAnimation;
 internal static readonly IEasingFunction Out=MakeOut();
 private static IEasingFunction MakeOut(){var easing=new BezierEase(.22,.8,.28,1);easing.Freeze();return easing;}
 internal static DoubleAnimation Fade(double from,double to,int milliseconds,IEasingFunction? easing=null)=>new(from,to,TimeSpan.FromMilliseconds(milliseconds)){EasingFunction=easing};
}
internal static class UI{public static Brush Brush(string color){var brush=new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));brush.Freeze();return brush;}public static double PixelsPerDip(Visual view)=>VisualTreeHelper.GetDpi(view).PixelsPerDip;public static void OpenUrl(string url)=>System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url){UseShellExecute=true});}
