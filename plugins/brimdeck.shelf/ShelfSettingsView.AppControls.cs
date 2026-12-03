using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using BrimDeck.Core;
namespace BrimDeck.Transfer;
internal sealed partial class ShelfSettingsView
{
 private FrameworkElement HelpIcon(string title,Func<string> help,double size)=>_request.Controls?.HelpIcon(title,help(),size)??new TextBlock{Text="ⓘ",FontSize=size,Foreground=UI.Brush(TextTertiary),Margin=new Thickness(6,0,0,0),ToolTip=help(),VerticalAlignment=VerticalAlignment.Center};
 private Button ChevronButton(string name,Action action){var button=GlyphButton("M 2,1 L 6,5 L 2,9",8,10,name,action);button.Width=24;button.Height=24;return button;}
 private static void PointArrow(Button button,bool down){if(button.Content is FrameworkElement arrow){arrow.RenderTransformOrigin=new Point(.5,.5);arrow.RenderTransform=down?new RotateTransform(90):null;}}
 private Button AddAppButton(string name,Action<Button> menu){var button=ActionButton(Loc.T("添加应用","Add app"),()=>{});button.Click+=(_,_)=>menu(button);AutomationProperties.SetName(button,name);return button;}
 private Button RemoveButton(string name,Action remove){var button=GlyphButton("M 0,0 L 8,8 M 8,0 L 0,8",8,8,Loc.T("移除 ","Remove ")+name,remove);button.Width=24;button.Height=26;return button;}
 private ContextMenu AppMenu(Button anchor){var menu=new ContextMenu{PlacementTarget=anchor,Placement=PlacementMode.Bottom};foreach(var pair in new[]{("MenuSurface","SettingsPopup"),("MenuInk","SettingsTextPrimary"),("MenuInkHover","SettingsTextPrimary"),("MenuEdge","SettingsBorder"),("MenuHover","SettingsFillHover"),("MenuRule","SettingsBorder")})if(_request.Controls is{}ui)menu.Resources[pair.Item1]=ui.Brush(pair.Item2);return menu;}
 private MenuItem AppMenuItem(string name,string detail,string path,Action add){var line=new StackPanel{Orientation=Orientation.Horizontal};line.Children.Add(AppIcon(path));line.Children.Add(new TextBlock{Text=name,VerticalAlignment=VerticalAlignment.Center});if(detail.Length>0&&!string.Equals(detail,name,StringComparison.OrdinalIgnoreCase))line.Children.Add(new TextBlock{Text=detail,Opacity=.55,FontSize=11.5,Margin=new Thickness(10,1,0,0),VerticalAlignment=VerticalAlignment.Center});var item=new MenuItem{Header=line,ToolTip=path.Length>0?path:null};AutomationProperties.SetName(item,name);item.Click+=(_,_)=>add();return item;}
 private static FrameworkElement AppIcon(string path){var image=new Image{Source=path.Length>0?ShelfFiles.Icon(path):null,Width=16,Height=16,Margin=new Thickness(0,0,10,0),VerticalAlignment=VerticalAlignment.Center};void Refresh()=>image.Dispatcher.BeginInvoke(()=>{if(image.IsLoaded&&path.Length>0)image.Source=ShelfFiles.Icon(path);});image.Loaded+=(_,_)=>{ShelfFiles.Changed+=Refresh;Refresh();};image.Unloaded+=(_,_)=>ShelfFiles.Changed-=Refresh;return image;}
 private static readonly Dictionary<string,string> AppDescriptions=new(StringComparer.OrdinalIgnoreCase);
 private static string AppName(string process,string path){if(path.Length==0)return process;if(AppDescriptions.TryGetValue(path,out var known))return known.Length>0?known:process;string description="";try{var text=FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim();if(!string.IsNullOrEmpty(text)&&text.Length<=40)description=text;}catch(Exception error)when(error is System.IO.IOException or UnauthorizedAccessException or ArgumentException){}AppDescriptions[path]=description;return description.Length>0?description:process;}
 private static string FileName(string process,string path)=>path.Length>0?System.IO.Path.GetFileName(path):ScreenPolicy.NormalizeName(process)+".exe";
}
