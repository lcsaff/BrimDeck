using System.Reflection;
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
using BrimDeck.Core.Notices;
using BrimDeck.DesktopContracts;
using BrimDeck.PluginContracts;

internal static class NoticeAgendaChecks
{
    internal static async Task Run(string directory)
    {
        using var stop=new CancellationTokenSource();using var plugin=new AgendaPlugin();
        Check((object)plugin is IDesktopNoticePageAddons,"planner supplies the optional original notice-page editor contribution");
        var settings=new DeckSettings();var palette=PanelThemes.Resolve(PanelThemes.BuiltIn(PanelThemes.Dark)!);
        var platform=DispatchProxy.Create<IDesktopPlatform,NoticeAgendaPlatform>();var fake=(NoticeAgendaPlatform)platform;
        fake.Settings=settings;fake.Directory=System.IO.Path.Combine(directory,"notice-agenda");fake.Palette=palette;
        fake.Presentation=DispatchProxy.Create<IPanelPresentation,NoticeAgendaPresentation>();
        fake.Look=new Palette(palette);fake.Controls=DispatchProxy.Create<IPanelControls,NoticeAgendaControls>();((NoticeAgendaControls)fake.Controls).Palette=palette;
        fake.Notices=DispatchProxy.Create<INoticesDesktop,NoticeAgendaNotices>();((NoticeAgendaNotices)fake.Notices).Inbox=fake.Inbox;
        plugin.Activate(new Context(stop.Token));plugin.Attach(platform);
        var data=plugin.Data!;while(!data.ReadState.HasValue)await Task.Delay(10);
        var tomorrow=DateTime.Today.AddDays(1).AddHours(15);
        var notice=new Notice{Id="notice-agenda-fixture",Origin=NoticeOrigin.Windows,AppKey="fixture",AppName="Fixture",Title="Planning review",Body="Meet tomorrow at 15:00",CreatedAt=DateTimeOffset.Now,ReceivedAt=DateTimeOffset.Now};fake.Inbox.Items.Add(notice);
        int changed=0,focus=0,dismissed=0;
        var view=new DesktopViewRequest([],1,palette,false,null,(color,_)=>color,new(UiFonts.PanelChain),_=>new(UiFonts.PanelChain)){ProfileId=settings.CurrentProfile.ToString()};
        var request=new DesktopNoticePageAddonRequest(view,fake.Controls,_=>[new(tomorrow,null,false,false,0,5,"15:00","tomorrow 15:00","Tomorrow 15:00","From body")],()=>changed++,_=>focus++,()=>{})
            {HasCode=value=>!string.IsNullOrEmpty(value.Code),Dismiss=id=>{fake.Inbox.Find(id)!.AgendaDismissed=true;dismissed++;}};
        var addon=((IDesktopNoticePageAddons)(object)plugin).CreateNoticePageAddon(request)!;
        var window=new Window{Width=680,Height=420,Left=-10000,Top=-10000,ShowActivated=false,ShowInTaskbar=false,Content=new Grid()};window.Show();
        try
        {
            addon.FocusChanged(notice);var strip=addon.Strip(notice)!;window.Content=strip;window.UpdateLayout();
            Check(strip is Border{Padding.Left:10,Padding.Top:7}&&Buttons(strip).Any(button=>Name(button)==Loc.T("修改日期和时间","Change the date and time")),"recognized times use the original framed strip and pencil action");
            Click(strip,button=>Name(button).StartsWith(Loc.T("加入日程：","Add event: "),StringComparison.Ordinal));await Idle();
            var item=data.Book.Events.Single();
            Check(item.Start==tomorrow&&item.End==tomorrow.AddMinutes(settings.AgendaEventMinutes)&&item.Source?.NoticeId==notice.Id,"the original strip adds the recognized event with default duration and source association");
            strip=addon.Strip(notice)!;window.Content=strip;window.UpdateLayout();
            Click(strip,button=>Name(button)==Loc.T("修改日程","Change the event"));await Idle();
            Check(addon.EditorOpen&&addon.Holds(true)&&focus==1,"the pencil opens the actual planner form and requests its normal input ownership");
            var editor=(ScrollViewer)addon.Editor(notice,280)!;window.Content=editor;window.UpdateLayout();
            Check(((FrameworkElement)editor.Content).Margin.Top==0,"the original short-panel form starts at the focus column's top below 300 DIP");
            var title=Walk(editor).OfType<TextBox>().Single(box=>Name(box)==Loc.T("标题","Title"));title.Text="Edited fixture event";
            var repeat=Walk(editor).OfType<FrameworkElement>().Single(element=>element.GetType().Name=="AgendaRepeatField");
            Click(repeat,button=>Name(button)==Loc.T("重复","Repeat"));await Idle();
            var popup=repeat.GetType().GetProperty("Popup")!.GetValue(repeat)!;
            var frame=(DependencyObject)popup.GetType().GetField("_frame",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(popup)!;
            Click(frame,button=>Name(button)==AgendaText.Repeat(AgendaRepeat.Daily,DateOnly.FromDateTime(tomorrow)));await Idle();
            var remind=Walk(editor).OfType<FrameworkElement>().Single(element=>element.GetType().Name=="AgendaRemindField");
            Click(remind,button=>Name(button)==Loc.T("提醒","Reminder"));await Idle();
            popup=remind.GetType().GetProperty("Popup")!.GetValue(remind)!;
            frame=(DependencyObject)popup.GetType().GetField("_frame",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(popup)!;
            Click(frame,button=>Name(button)==AgendaReminders.Text(30,false));await Idle();
            Click(editor,button=>Name(button)==Loc.T("保存","Save")&&button.IsVisible);await Idle();
            item=data.Book.Events.Single();
            Check(!addon.EditorOpen&&item.Title=="Edited fixture event"&&item.Repeat==AgendaRepeat.Daily&&item.Remind==30&&item.Source?.NoticeId==notice.Id,"the original repeat and reminder popups save through the real event editor");
            strip=addon.Strip(notice)!;Click(strip,button=>Name(button)==Loc.T("修改日程","Change the event"));await Idle();
            editor=(ScrollViewer)addon.Editor(notice,360)!;window.Content=editor;window.UpdateLayout();
            Check(((FrameworkElement)editor.Content).Margin.Top==10,"a taller original editor retains its ten-DIP gap below the hero");
            Click(editor,button=>Name(button)==Loc.T("待办","To-do")&&button.IsVisible);await Idle();window.UpdateLayout();
            var words=Walk(editor).OfType<TextBox>().Single(box=>Name(box)==Loc.T("待办内容","To-do"));words.Text="Converted fixture todo";
            Click(editor,button=>Name(button)==Loc.T("保存","Save")&&button.IsVisible);await Idle();
            Check(data.Book.Events.Count==0&&data.Book.Todos.Single() is {Text:"Converted fixture todo",Source.NoticeId:"notice-agenda-fixture"},"the original kind switch converts an event to a source-linked to-do");
            strip=addon.Strip(notice)!;var todo=data.Book.Todos.Single();Click(strip,button=>Name(button)==Loc.T("修改待办","Change the to-do"));await Idle();
            editor=(ScrollViewer)addon.Editor(notice,360)!;window.Content=editor;window.UpdateLayout();
            Click(editor,button=>Name(button)==Loc.T("日程","Event")&&button.IsVisible);await Idle();
            Click(editor,button=>Name(button)==Loc.T("保存","Save")&&button.IsVisible);await Idle();
            Check(data.Book.Todos.Count==0&&data.Book.Events.Single().Source?.NoticeId==notice.Id,"the same original form converts a linked to-do back into an event");
            strip=addon.Strip(notice)!;Click(strip,button=>Name(button)==Loc.T("撤销加入日程","Remove the added event"));await Idle();
            Check(data.Book.Events.Count==0&&addon.Strip(notice) is not null,"undo removes only what this notice added and restores its time offer");
            strip=addon.Strip(notice)!;Click(strip,button=>Name(button)==Loc.T("修改日期和时间","Change the date and time"));await Idle();
            editor=(ScrollViewer)addon.Editor(notice,360)!;window.Content=editor;window.UpdateLayout();
            var start=Walk(editor).OfType<FrameworkElement>().First(element=>element.GetType().Name=="AgendaDateField");Click(start,_=>true);await Idle();
            Check(addon.Escape()&&addon.EditorOpen,"Escape closes the original month popup before closing its editor");
            Check(addon.Escape()&&!addon.EditorOpen&&data.Book.Events.Count==0,"a second Escape cancels the original form without creating an event");
            strip=addon.Strip(notice)!;Click(strip,button=>Name(button)==Loc.T("修改日期和时间","Change the date and time"));await Idle();
            editor=(ScrollViewer)addon.Editor(notice,360)!;window.Content=editor;window.UpdateLayout();
            var staleSave=Buttons(editor).Single(button=>Name(button)==Loc.T("加入日程","Add event")&&button.IsVisible);
            addon.FocusChanged(new Notice{Id="other"});staleSave.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(!addon.EditorOpen&&data.Book.Events.Count==0,"moving to another notice closes the editor and rejects stale submit callbacks");
            addon.FocusChanged(notice);strip=addon.Strip(notice)!;Click(strip,button=>Name(button)==Loc.T("关闭","Close"));
            Check(dismissed==1&&notice.AgendaDismissed&&addon.Strip(notice) is null,"the original strip close persists its dismissal through the notice owner");
            notice.AgendaDismissed=false;notice.Code="123456";
            Check(addon.Strip(notice) is null&&addon.Actions(notice).Count==0,"verification codes remain owned by the notices package and never become planner to-dos");
            Check(!typeof(AgendaPlugin).Assembly.GetReferencedAssemblies().Any(assembly=>assembly.Name is "BrimDeck.Notices.Engine" or "BrimDeck"),"the complete notice editor has no strong reference to the notices package or desktop host");
        }
        finally{addon.Closed();window.Close();stop.Cancel();}
    }
    private static string Name(DependencyObject value)=>AutomationProperties.GetName(value);
    private static IEnumerable<Button> Buttons(DependencyObject root)=>Walk(root).OfType<Button>();
    private static void Click(DependencyObject root,Func<Button,bool> choose)=>Buttons(root).Single(choose).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static IEnumerable<DependencyObject> Walk(DependencyObject root){yield return root;foreach(var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())foreach(var nested in Walk(child))yield return nested;}
    private static async Task Idle(){await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);await Task.Delay(10);}
    private static void Check(bool condition,string text){if(!condition)throw new InvalidOperationException(text);Console.WriteLine("PASS "+text);}
    private sealed class Context(CancellationToken stop):IPluginContext
    {public string PluginId=>"brimdeck.agenda";public CancellationToken Lifetime=>stop;public void Register(PluginContribution value){}public void Own(IDisposable value){}public void Publish(string id,JsonNode? value){}public byte[] ReadResource(string path)=>throw new NotSupportedException();public JsonNode? ReadSettings(string? profile)=>null;public void WriteSettings(string? profile,JsonNode? value){}}
    private sealed class Palette(PanelPalette palette):IPanelPalette
    {public int Generation=>1;public string Hex(string key)=>palette[key].ToString();public double Corner(double radius)=>radius;public Color ColorOf(string key)=>(Color)ColorConverter.ConvertFromString(Hex(key));public Color? MarqueeBackdrop=>null;public bool InkFade=>false;}
}
public class NoticeAgendaPlatform:DispatchProxy
{
    internal DeckSettings Settings=null!;internal string Directory="";internal PanelPalette Palette=null!;internal IPanelPalette Look=null!;internal IPanelControls Controls=null!;internal IPanelPresentation Presentation=null!;internal INoticesDesktop Notices=null!;internal NoticeAgendaInbox Inbox=new();
    protected override object? Invoke(MethodInfo? method,object?[]? args)=>method!.Name switch
    {"get_Settings" or "Profile"=>Settings,"get_DataDirectory"=>Directory,"get_Dispatcher"=>Dispatcher.CurrentDispatcher,"get_Presentation"=>Presentation,"get_Exiting"=>false,"get_Offline"=>true,"Provider"=>method.GetGenericArguments()[0]==typeof(INoticesDesktop)?Notices:null,"Palette"=>Look,"Controls"=>Controls,"ConfigureTextInput" or "Save" or "SaveProfile" or "ApplyProfile" or "Reveal"=>null,"Log"=>throw (Exception)args![0]!,_=>throw new NotSupportedException(method.Name)};
}
public sealed class NoticeAgendaInbox:INoticeInbox
{internal List<Notice> Items=[];public IReadOnlyList<Notice> Notices=>Items;public Notice? Find(string id)=>Items.FirstOrDefault(item=>item.Id==id);public Notice? FindInstance(string key)=>Items.FirstOrDefault(item=>item.InstanceKey==key);public void MarkViewed(string id){}}
public class NoticeAgendaNotices:DispatchProxy
{internal INoticeInbox Inbox=null!;protected override object? Invoke(MethodInfo? method,object?[]? args)=>method!.Name switch{"get_Hub"=>Inbox,"get_Enabled"=>true,"Delete"=>null,_=>throw new NotSupportedException(method.Name)};}
public class NoticeAgendaControls:DispatchProxy
{
    internal PanelPalette Palette=null!;
    protected override object? Invoke(MethodInfo? method,object?[]? args)=>method!.Name switch
    {"get_Current"=>Palette,"get_PanelFont"=>new FontFamily(UiFonts.PanelChain),"get_Primary"=>Palette["textPrimary"].ToString(),"get_Secondary"=>Palette["textSecondary"].ToString(),"get_Tertiary"=>Palette["textTertiary"].ToString(),"get_Accent"=>Palette["accent"].ToString(),"get_Fill"=>Palette["fill"].ToString(),"get_FillSelected"=>Palette["fillSelected"].ToString(),"Hex"=>Palette[(string)args![0]!].ToString(),"Corner"=>args![0],"Brush"=>new SolidColorBrush((Color)ColorConverter.ConvertFromString((string)args![0]!)),"PrepareMenu" or "ShowMenu"=>null,_=>throw new NotSupportedException(method.Name)};
}
public class NoticeAgendaPresentation:DispatchProxy
{
    protected override object? Invoke(MethodInfo? method,object?[]? args)
    {
        switch(method!.Name)
        {case "get_PanelFont":return new FontFamily(UiFonts.PanelChain);case "get_InkRise":return .35;case "Brush":return new SolidColorBrush((Color)ColorConverter.ConvertFromString((string)args![0]!));case "PixelsPerDip":return 1d;
         case "OwnHover":case "PopupText":case "Scroll":case "Enter":case "Glide":case "PlaceCompact":return null;case "Animates":return false;case "Leave":((Action)args![1]!).Invoke();return null;case "CompactMiddle":return (double)args![0]!/2;case "CompactAbove":return (double)args![0]!-(double)args[1]!/2;default:throw new NotSupportedException(method.Name);}
    }
}
