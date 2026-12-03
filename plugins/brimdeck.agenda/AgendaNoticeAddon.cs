using System.Globalization;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Core.Agenda;
using BrimDeck.Core.Notices;
using BrimDeck.DesktopContracts;
namespace BrimDeck.Agenda;

public sealed partial class AgendaPlugin:IDesktopNoticePageAddons
{
    internal CancellationToken ContextLifetime=>_context?.Lifetime??new CancellationToken(true);
    public IDesktopNoticePageAddon? CreateNoticePageAddon(DesktopNoticePageAddonRequest request)
        =>_desktop is not null&&_center is not null?new AgendaNoticeAddon(this,_desktop,_center,request):null;
}

internal sealed partial class AgendaNoticeAddon:IDesktopNoticePageAddon
{
    public bool OwnsNotice(Notice notice)=>AgendaReminders.Owns(notice);
    private readonly AgendaPlugin _owner;
    private readonly IDesktopPlatform _desktop;
    private readonly IAgendaData _data;
    private readonly DesktopNoticePageAddonRequest request;
    private readonly IPanelPalette Look;
    private readonly NoticeAgendaUi UI;
    private CancellationTokenRegistration _lifetime;
    private ContextMenu? _menu;
    private bool _closed;
    private Notice? _focused;
    private DeckSettings Settings=>_desktop.Profile(request.View.ProfileId);
    private System.Windows.Threading.Dispatcher Dispatcher=>_desktop.Dispatcher;
    private string CallColor=>request.Controls.Hex("success");
    internal AgendaNoticeAddon(AgendaPlugin owner,IDesktopPlatform desktop,IAgendaData data,DesktopNoticePageAddonRequest request)
    {
        _owner=owner;_desktop=desktop;_data=data;this.request=request;Look=desktop.Palette(request.View.ProfileId);UI=new(request.Controls);
        SubscribeAgenda();
        _lifetime=owner.ContextLifetime.Register(()=>
        {
            if(!Dispatcher.HasShutdownStarted)Dispatcher.InvokeAsync(()=>{Closed();request.Changed();});
        });
    }
    public bool EditorOpen=>_noticeForm is not null;
    public void FocusChanged(Notice? focus)
    {_focused=focus;if(!Shown())CloseNoticeForm();else KeepNoticeForm(focus);}
    public FrameworkElement? Strip(Notice notice)=>_closed||NoticeFormOpen(notice)?null:NoticeAgendaStrip(notice);
    public FrameworkElement? Editor(Notice notice,double panelHeight)=>_closed?null:NoticeFormFor(notice,panelHeight);
    public IReadOnlyList<FrameworkElement> Actions(Notice notice)=>_closed?[]:NoticeAddButtons(notice);
    public DesktopNoticePageRowMark? RowMark(Notice notice)
        =>!_closed&&NoticeAgendaMark(notice,DateTime.Now) is{} mark?new(mark.Mark,mark.Color,mark.Then):null;
    public bool Holds(bool active)=>!_closed&&NoticeFormHolds(active);
    public bool Escape()=>!_closed&&NoticeFormEscape();
    public void PressedAt(object? source){if(!_closed)NoticeFormPressedAt(source);}
    public void Closed()
    {
        if(_closed)return;_closed=true;CloseNoticeForm();UnsubscribeAgenda();_menu?.SetCurrentValue(ContextMenu.IsOpenProperty,false);_menu=null;_lifetime.Dispose();_lifetime=default;
    }
    private bool Shown()
    {
        var settings=Settings;var own=(settings.ContributionLayout["Views"] as JsonObject)?["brimdeck.agenda.page"] as JsonObject;
        return own?["visible"] is System.Text.Json.Nodes.JsonValue choice&&choice.TryGetValue<bool>(out var visible)?visible:settings.AgendaPage;
    }
    private void Changed(){if(!_closed)request.Changed();}
    private void AgendaKeyboard(TextBox box)=>_desktop.ConfigureTextInput(box);
    private void AgendaBeginTyping(Control box){if(box is TextBox text)request.FocusEditor(text);}
    private void AgendaEndTyping()=>request.EndEditing();
    private static TextBlock Directed(TextBlock text)=>text;
    private static Style? FocusStyle(string name)=>Application.Current?.TryFindResource(name) as Style;
    private static void Feel(Button button,Action<bool,bool> paint)
    {
        Feedback.SetOwnHover(button,true);bool over=false,down=false;
        button.MouseEnter+=(_,_)=>paint(over=true,down);button.MouseLeave+=(_,_)=>paint(over=false,down=false);
        button.PreviewMouseLeftButtonDown+=(_,_)=>paint(over,down=true);button.PreviewMouseLeftButtonUp+=(_,_)=>paint(over,down=false);
    }
    private ContextMenu NewMenu()
    {var menu=new ContextMenu();request.Controls.PrepareMenu(menu);return menu;}
    private MenuItem Item(string title,Action action,bool? check=null)
    {var item=new MenuItem{Header=title,IsCheckable=check.HasValue,IsChecked=check==true};item.Click+=(_,_)=>{if(!_closed)action();};return item;}
    private void OpenMenu(ContextMenu menu,Button anchor)
    {_menu?.SetCurrentValue(ContextMenu.IsOpenProperty,false);_menu=menu;menu.Closed+=(_,_)=>{if(ReferenceEquals(_menu,menu))_menu=null;};request.Controls.ShowMenu(anchor,menu);}
    private Button PillButton(string text,string name,Action action)
    {
        var face=new Border{CornerRadius=new(request.Controls.Corner(16)),Background=UI.Brush(UI.Fill),Padding=new(16,0,16,0),Height=32};
        var label=AgendaDraw.Label(text,12.5,UI.Primary,FontWeights.SemiBold);label.HorizontalAlignment=HorizontalAlignment.Center;face.Child=label;label.FitHeight(face,32);
        var button=new Button{Content=face,Cursor=Cursors.Hand,Margin=new(0,0,8,0),FocusVisualStyle=FocusStyle("PanelPillKeyboardFocus"),Template=new(typeof(Button)){VisualTree=new(typeof(ContentPresenter))}};
        Feel(button,(over,down)=>face.Background=UI.Brush(down?request.Controls.Hex("pressed"):over?UI.FillSelected:UI.Fill));button.Click+=(_,_)=>{if(!_closed)action();};AutomationProperties.SetName(button,name);return button;
    }
}
internal sealed class NoticeAgendaUi(IPanelControls controls)
{
    internal FontFamily PanelFont=>controls.PanelFont;
    internal string Primary=>controls.Primary;internal string Secondary=>controls.Secondary;internal string Tertiary=>controls.Tertiary;
    internal string Accent=>controls.Accent;internal string Fill=>controls.Fill;internal string FillSelected=>controls.FillSelected;
    internal Brush Brush(string color)=>controls.Brush(color);
    internal TextBlock Fixed(string text,double size,double height,string color,FontWeight? weight=null)
        =>new(){Text=text,FontFamily=PanelFont,FontSize=size,Foreground=Brush(color),FontWeight=weight??FontWeights.Normal,TextWrapping=TextWrapping.NoWrap,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center,LineHeight=height,LineStackingStrategy=LineStackingStrategy.BlockLineHeight,Height=height};
    internal TextBlock InkCentered(string text,double size,double height,string color,FontWeight? weight=null)
    {
        var block=Fixed(text,size,height,color,weight);block.ClearValue(FrameworkElement.HeightProperty);block.ClearValue(TextBlock.LineHeightProperty);block.ClearValue(TextBlock.LineStackingStrategyProperty);block.VerticalAlignment=VerticalAlignment.Top;
        var ink=new FormattedText(text,CultureInfo.CurrentUICulture,FlowDirection.LeftToRight,new Typeface(PanelFont,FontStyles.Normal,weight??FontWeights.Normal,FontStretches.Normal),size,Brushes.Black,1).BuildGeometry(new Point()).Bounds;
        block.Margin=new(0,ink.IsEmpty?0:(height-ink.Height)/2-ink.Top,0,0);return block;
    }
}
