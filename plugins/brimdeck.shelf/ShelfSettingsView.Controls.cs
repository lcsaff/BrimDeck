using System.Text.Json;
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
using Path=System.Windows.Shapes.Path;
namespace BrimDeck.Transfer;
internal sealed record ShelfSettingsTones(bool Dark,string Primary,string Secondary);
internal sealed partial class ShelfSettingsView:StackPanel
{
 private FontFamily SettingsPanelFont=>_request.Controls?.Font(UiFontRole.Panel)??_request.PanelFont;
 private readonly DesktopViewRequest _request; private readonly IPluginContext _context; private readonly ShelfService _shelf; private readonly Func<DeckSettings> _settings; private readonly Func<int,(string Name,string Path)> _identify;
 private const int ClipboardSettingsPage=13,TransferSettingsPage=14;
 private int _page;private Panel Target=>this;private DeckSettings S=>_settings();
 private string Tone(string key,string fallback)=>_request.Controls?.Brush(key) is SolidColorBrush brush?brush.Color.ToString():fallback;
 private string TextPrimary=>Tone("SettingsTextPrimary","#F2F2F4");private string TextSecondary=>Tone("SettingsTextSecondary","#99999F");private string TextTertiary=>(_request.Controls?.IsDark??true)?"#8E8E9A":"#6B6B78";private string Divider=>(_request.Controls?.IsDark??true)?"#2D2D33":"#E0E0E6";private string RowDivider=>(_request.Controls?.IsDark??true)?"#242429":"#EDEDF1";private string Inset=>Tone("SettingsInset","#18181C");private string Accent=>Tone("SettingsAccent","#0A84FF");private string Negative=>Tone("SettingsError","#FF453A");
 private ShelfSettingsTones Tones=>new(_request.Controls?.IsDark??true,TextPrimary,TextSecondary);
 internal ShelfSettingsView(DesktopViewRequest request,IPluginContext context,ShelfService shelf,Func<DeckSettings> settings,Func<int,(string Name,string Path)> identify)
 { _request=request;_context=context;_shelf=shelf;_settings=settings;_identify=identify;_page=request.Group switch{"clipboard"=>ClipboardSettingsPage,"transfer"=>TransferSettingsPage,_=>ShelfLayoutSettingsPage};Loaded+=(_,_)=>{if(!_shelfWatching)WatchShelf();};ShowPage(_page); }
 private void ShowPage(int page){_page=page;Children.Clear();_categorySummaries.Clear();if(page==ClipboardSettingsPage)ClipboardSettings();else if(page==TransferSettingsPage)TransferSettings();else ShelfLayoutSettings();}
 private void Change(Action<DeckSettings> change)
 {
  if(_context.Lifetime.IsCancellationRequested)return;
  var before=Snapshot(S);var next=S.Copy();change(next);var after=Snapshot(next);
  var profile=_page==ShelfLayoutSettingsPage?_request.ProfileId:null;
  var values=_context.ReadSettings(profile) as JsonObject??new();
  foreach(var pair in after)if(!JsonNode.DeepEquals(pair.Value,before[pair.Key]))values[pair.Key]=pair.Value?.DeepClone();
  _context.WriteSettings(profile,values);_shelf.Apply(_settings());
 }
 private JsonObject Snapshot(DeckSettings settings)
  => ((_page==ShelfLayoutSettingsPage?settings.PluginValues:settings.PluginGlobals)["brimdeck.shelf"] as JsonObject)?.DeepClone().AsObject()??new JsonObject();

 private object FindResource(string key)=>key is "SettingsInputBorder"?(_request.Controls?.Brush(key)??Brushes.Gray):_request.Controls?.Style(key)??new Style();
 private void Group(params FrameworkElement[] rows)=>Target.Children.Add(_request.Controls?.Group(rows)??new StackPanel{Children={}}.WithRows(rows));
 private void SectionTitle(string text,Func<string>? help=null)=>Target.Children.Add(_request.Controls?.Section(text,help?.Invoke())??new TextBlock{Text=text,Margin=new Thickness(0,0,0,6)});
 private StackPanel Collect(Action build){var start=Target.Children.Count;build();var result=new StackPanel();var children=Target.Children.Cast<UIElement>().Skip(start).ToArray();Target.Children.RemoveRange(start,children.Length);foreach(var child in children)result.Children.Add(child);return result;}
 private void SwapOptions(Grid host,FrameworkElement incoming,int direction){if(_request.Controls is{}ui)ui.SwapOptions(host,incoming,direction);else {host.Children.Clear();host.Children.Add(incoming);}}
 private FrameworkElement Row(string title,FrameworkElement content,Func<string>? help=null)=>_request.Controls is{}ui?(help is null?ui.Row(title,content):ui.Row(title,content,help())):new StackPanel{Children={new TextBlock{Text=title},content}};
 private FrameworkElement Toggle(string title,bool value,Action<bool> change,string? help=null)=>_request.Controls is{}ui?(help is null?ui.Toggle(title,value,change):ui.Toggle(title,value,change,help)):FallbackToggle(title,value,change);
 private static FrameworkElement FallbackToggle(string title,bool value,Action<bool> change){var check=new CheckBox{Content=title,IsChecked=value};check.Click+=(_,_)=>change(check.IsChecked==true);return check;}
 private FrameworkElement MusicChoice<T>(string title,T value,(T Value,string Label)[] choices,Action<T> change,bool enabled=true,double width=292,string? help=null)where T:notnull {var row=_request.Controls?.Segments(title,value,choices,change,"shelf."+title,width,help)??new TextBlock{Text=title};row.IsEnabled=enabled;return row;}
 private TextBlock TextLine(string text,double size,string color,FontWeight? weight=null)=>new(){Text=text,FontSize=size,Foreground=UI.Brush(color),FontWeight=weight??FontWeights.Normal,FontFamily=SettingsPanelFont};
 private Button ActionButton(string text,Action action,bool primary=false){var button=new Button{Content=text};if(_request.Controls is{}ui)button.Style=ui.Style(primary?"SettingsPrimaryButton":"SettingsButton");button.Click+=(_,_)=>action();return button;}
 private Path Stroke(string path,double width,double height,string color)=>new(){Data=Geometry.Parse(path),Width=width,Height=height,Stretch=Stretch.Fill,Stroke=UI.Brush(color),StrokeThickness=1.5,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round};
 private Button GlyphButton(string path,double width,double height,string label,Action action){var button=ActionButton("",action);button.Style=_request.Controls?.Style("SettingsGlyphButton");button.Content=Stroke(path,width,height,TextSecondary);AutomationProperties.SetName(button,label);return button;}
 private FrameworkElement Grip(string color){var grip=new UniformGrid{Columns=2,Rows=3,Width=9,Height=14,VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center};for(int i=0;i<6;i++)grip.Children.Add(new System.Windows.Shapes.Ellipse{Width=2.4,Height=2.4,Fill=UI.Brush(color),HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center});return grip;}

 private void UpdateDividers(Panel rows){int i=0;foreach(var row in rows.Children.OfType<Border>())row.BorderThickness=new Thickness(0,i++>0?1:0,0,0);}
 private bool Confirm(string title,string message,string action,bool danger=true)=>_request.Controls?.Confirm(title,message,action,danger)??MessageBox.Show(Window.GetWindow(this),message,title,MessageBoxButton.YesNo,MessageBoxImage.Question)==MessageBoxResult.Yes;
 private static double LeastShare(FileView value)=>value==FileView.Column?ShelfColumnPreference.SingleColumnMinimum:ShelfColumnPreference.Minimum;
 private static string LengthName(HistoryLength length)=>length switch{HistoryLength.Day=>Loc.T("1 天","1 day"),HistoryLength.Week=>Loc.T("7 天","7 days"),_=>Loc.T("30 天","30 days")};
 private string HistoryFate()=>!S.ClipboardKeepHistory?Loc.T("退出时清除","Cleared on exit"):S.ClipboardKeepFor switch{HistoryLength.Day=>Loc.T("保留 1 天","Kept 1 day"),HistoryLength.Week=>Loc.T("保留 7 天","Kept 7 days"),_=>Loc.T("保留 30 天","Kept 30 days")};
    private void ClipboardSettings()
    {
        WatchShelf();
        var record = Toggle(Loc.T("记录剪贴板", "Record the clipboard"), S.ClipboardRecord, value => { Change(s => s.ClipboardRecord = value); ShowPage(_page); },
            help: Loc.T("记录复制的文字和图片，只保存在本机。", "Keeps the text and pictures you copy, only on this computer."));
        // Whether the history outlives BrimDeck, and for how long; the categories set to keep are not affected (KeepSwitch).
        var keep = Toggle(Loc.T("退出后保留历史", "Keep history after exit"), S.ClipboardKeepHistory, value => { Change(s => s.ClipboardKeepHistory = value); ShowPage(_page); },
            help: Loc.T("开启后，退出时不清除历史，超过保存时长的自动删除。记录越多，占用的内存越多。",
                "On, the history stays after exit and entries older than the chosen length are deleted. More entries use more memory."));
        var length = MusicChoice(Loc.T("保存时长", "Keep for"), S.ClipboardKeepFor, [.. Enum.GetValues<HistoryLength>().Select(value => (value, LengthName(value)))],
            value => { Change(s => s.ClipboardKeepFor = value); ShowPage(_page); }, enabled: S.ClipboardKeepHistory, width: 216,
            help: Loc.T("从最后一次复制起计算。", "Counted from the last copy."));
        AutomationProperties.SetAutomationId(record, nameof(S.ClipboardRecord));
        AutomationProperties.SetAutomationId(keep, nameof(S.ClipboardKeepHistory));
        AutomationProperties.SetAutomationId(length, nameof(S.ClipboardKeepFor));
        Group(record, _excludedHost = new Border { Child = ExcludedAppsContent() }, keep, length);
        Group(Toggle(Loc.T("单击只复制，不粘贴", "Click copies only"), S.ClipboardClickCopyOnly, value => Change(s => s.ClipboardClickCopyOnly = value),
            help: Loc.T("开启后，单击一条记录只复制，不粘贴到当前窗口。右键菜单仍可粘贴。",
                "On, clicking an entry only copies it, without pasting it into the current window. Its right-click menu can still paste.")));
        SectionTitle(Loc.T("分类", "Categories"), help: () => Loc.T("一条内容可以放进多个分类。关闭“一直保留”的分类，其中的内容与普通历史一样清除。单击筛选按钮设置自动放入的规则。拖动调整顺序。",
            "An entry can be in several categories. What is in a category with Keep off is cleared with the rest of the history. The filter button sets what goes in by itself. Drag to reorder."));
        CategoryList(ShelfSide.Clipboard);
        SectionTitle(Loc.T("常用", "Favorites"));
        FavoritesList();
    }
    private void TransferSettings()
    {
        WatchShelf();
        // One choice for both buttons: the right button always does what the left does not.
        Group(MusicChoice(Loc.T("拖出文件", "Drag files out"), S.TransferDragOut,
                [(TransferDragOut.Copy, Loc.T("左键复制，右键移动", "Left copies, right moves")), (TransferDragOut.Move, Loc.T("左键移动，右键复制", "Left moves, right copies"))],
                value => Change(s => s.TransferDragOut = value), width: Loc.IsEnglish ? 344 : 292,
                // The last Chinese sentence is two characters wider than the description's width and would leave them alone on a
                // line, so it breaks at its comma.
                help: Loc.T("复制：原文件不动，复制一份到新位置，中转站里同样保留。\n移动：原文件移到新位置，并从中转站里移除。\n聊天软件、浏览器不支持移动，\n拖到这些地方时一律按复制处理。",
                    "Copy: the original stays where it is, a copy goes to the new place, and the file stays in the file transfer.\nMove: the original goes to the new place and leaves the file transfer.\nChat apps and browsers cannot take a move; files dragged there are always copied.")),
            Toggle(Loc.T("移动到不支持移动的目标后，从中转站移除", "Remove from transfer after a move to a copy-only target"),
                S.TransferRemoveAfterCopyDrop, value => Change(s => s.TransferRemoveAfterCopyDrop = value)));
        SectionTitle(Loc.T("分类", "Categories"), help: () => Loc.T("一个文件可以放进多个分类。单击筛选按钮设置自动放入的规则。拖动调整顺序。原文件不受影响。",
            "A file can be in several categories. The filter button sets what goes in by itself. Drag to reorder. The original files are not touched."));
        CategoryList(ShelfSide.Files);
    }
    private bool _excludedOpen;
    private Border? _excludedHost;
    private void RefreshExcludedApps() { if (_excludedHost is not null) _excludedHost.Child = ExcludedAppsContent(); }

    // An app picked from the menu or a file is kept by its path, for its icon and name; one typed in earlier versions by its
    // process name. Either way every process of that executable is left out.
    private FrameworkElement ExcludedAppsContent() => AppListRow(Loc.T("不记录的应用", "Apps not recorded"),
        () => Loc.T("从这些应用复制的内容不会记录。“添加应用”列出有窗口的应用，也可以浏览可执行文件。",
            "What you copy from these apps is not recorded. \"Add app\" lists apps with windows, or browse for an executable."),
        Loc.T("展开不记录的应用", "Show apps not recorded"), Loc.T("添加不记录的应用", "Add an app not to record"),
        [.. S.ClipboardExcluded.Select(ExcludedAppLine)], ExcludedAppMenu, _excludedOpen, open => _excludedOpen = open, S.ClipboardRecord);

    private FrameworkElement ExcludedAppLine(string entry)
    {
        string process = ClipboardExclusions.ProcessName(entry), path = ClipboardExclusions.IsPath(entry) ? entry : "";
        string name = AppName(process, path);
        return AppLine(name, FileName(process, path), path, path, () =>
        {
            Change(s => s.ClipboardExcluded.RemoveAll(other => string.Equals(ClipboardExclusions.ProcessName(other), process, StringComparison.OrdinalIgnoreCase)));
            RefreshExcludedApps();
        });
    }

    private void ExcludedAppMenu(Button anchor)
    {
        var menu = AppMenu(anchor);
        var apps = ShelfRunningApps.WithWindows(_identify)
            .Where(app => !ClipboardExclusions.Excludes(S.ClipboardExcluded, app.Name))
            .Select(app => (App: app, Name: AppName(app.Name, app.Path)))
            .OrderBy(entry => entry.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        foreach (var (app, name) in apps)
            menu.Items.Add(AppMenuItem(name, FileName(app.Name, app.Path), app.Path, () => AddExcludedApp(app.Path.Length > 0 ? app.Path : app.Name)));
        if (apps.Count == 0) menu.Items.Add(new MenuItem { Header = Loc.T("没有可添加的应用", "No apps to add"), IsEnabled = false });
        AddBrowseItem(menu, Loc.T("选择不记录的应用", "Choose an app not to record"), AddExcludedApp);
        menu.IsOpen = true;
    }

    private void AddExcludedApp(string entry)
    {
        if (ClipboardExclusions.Excludes(S.ClipboardExcluded, ClipboardExclusions.ProcessName(entry))) return;
        Change(s => s.ClipboardExcluded.Add(entry));
        RefreshExcludedApps();
    }


}
internal static class ShelfSettingsPanelExtensions{internal static StackPanel WithRows(this StackPanel panel,FrameworkElement[] rows){foreach(var row in rows)panel.Children.Add(row);return panel;}}
internal static class UI{public static FontFamily PanelFont=>new("Segoe UI");public static Brush Brush(string color){var brush=new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));brush.Freeze();return brush;}}
