using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.Native;
namespace BrimDeck;
internal sealed partial class RegisteredPanelWindow
{
    private ContextMenu? _activeToolbarMenu;
    private FrameworkElement? _activeToolbarAnchor;
    private DispatcherTimer? _toolbarMenuWatch;
    private PointerPressObserver? _toolbarMenuPress;
    private DateTimeOffset? _toolbarMenuOutside;
    private Rect _toolbarMenuBounds=Rect.Empty;
    private void InitializeToolbarMenus()
    {
        _toolbarMenuWatch=new DispatcherTimer(DispatcherPriority.Input,Dispatcher){Interval=TimeSpan.FromMilliseconds(40)};
        _toolbarMenuWatch.Tick+=(_,_)=>CheckToolbarMenuPointer(WindowsHost.Cursor(),false);
        Closed+=(_,_)=>CloseRegisteredToolbarMenu();
    }
    internal void ShowNaturalToolbarMenu(Button anchor,ContextMenu menu)
    {
        ShowRegisteredToolbarMenu(anchor,menu,()=>
        {
            double scale=PanelScales.Factor(Settings);
            double below=anchor.TranslatePoint(new Point(0,anchor.ActualHeight),_shell.ExpandedHost).Y/scale;
            menu.MaxHeight=Math.Max(60,_pageSize.Height/scale-below-menu.VerticalOffset-8);
            menu.HorizontalOffset=0;
        });
    }
    internal void ShowRegisteredToolbarMenu(FrameworkElement anchor,ContextMenu menu,Action? fit,bool atPointer=false)
    {
        if(_activeToolbarMenu is {} previous && previous!=menu) { _activeToolbarMenu=null;previous.IsOpen=false; }
        _activeToolbarMenu=menu;_activeToolbarAnchor=anchor;_toolbarMenuBounds=Rect.Empty;
        menu.PlacementTarget=anchor;menu.Placement=atPointer?PlacementMode.MousePoint:PlacementMode.Bottom;menu.VerticalOffset=atPointer?0:6;
        PanelTheme.Text(menu,anchor);
        UI.Scale(menu,PanelScales.Factor(Settings));
        PopupMotion.Attach(menu,()=>menu.Template?.FindName("Chrome",menu) as UIElement);
        SizeChangedEventHandler resize=(_,_)=>{if(menu.IsOpen)fit?.Invoke();};
        RoutedEventHandler unloaded=(_,_)=>{if(ReferenceEquals(_activeToolbarMenu,menu))CloseRegisteredToolbarMenu();};
        menu.Opened+=(_,_)=>
        {
            _toolbarMenuOutside=null;fit?.Invoke();menu.UpdateLayout();_toolbarMenuBounds=ToolbarBounds(menu);
            SizeChanged+=resize;anchor.Unloaded+=unloaded;
            _toolbarMenuPress?.Dispose();_toolbarMenuPress=new PointerPressObserver(Dispatcher,point=>CheckToolbarMenuPointer(point,true));
            _toolbarMenuWatch!.Start();
        };
        menu.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape){CloseRegisteredToolbarMenu();SetExpanded(false);e.Handled=true;}};
        menu.AddHandler(Mouse.PreviewMouseDownOutsideCapturedElementEvent,new MouseButtonEventHandler((_,_)=>CheckToolbarMenuPointer(WindowsHost.Cursor(),true)),true);
        menu.Closed+=(_,_)=>
        {
            SizeChanged-=resize;anchor.Unloaded-=unloaded;
            if(!ReferenceEquals(_activeToolbarMenu,menu))return;
            StopToolbarMenuWatch();
            if(Expanded && !_settingsPreview) _pageSwitchUntil=Environment.TickCount64+Math.Max(250,Settings.CloseDelay);
        };
        anchor.ContextMenu=menu;fit?.Invoke();menu.IsOpen=true;
    }
    private static Rect ToolbarBounds(FrameworkElement element)
        =>element.IsVisible&&element.ActualWidth>0&&element.ActualHeight>0&&PresentationSource.FromVisual(element) is not null
            ?new Rect(element.PointToScreen(new Point()),element.PointToScreen(new Point(element.ActualWidth,element.ActualHeight))):Rect.Empty;
    private void CheckToolbarMenuPointer(Point screen,bool pressed)
    {
        if(_activeToolbarMenu is not {IsOpen:true} menu || _activeToolbarAnchor is not {} anchor)return;
        if(!Expanded||!IsVisible||!anchor.IsVisible){CloseRegisteredToolbarMenu();return;}
        var bounds=ToolbarBounds(menu);if(!bounds.IsEmpty)_toolbarMenuBounds=bounds;
        var at=ToolbarBounds(anchor);bool inPanel=ScreenArea()?.Contains(screen)==true;
        bool inMenu=_toolbarMenuBounds.Contains(screen),inAnchor=at.Contains(screen);
        if(pressed){if(!inMenu&&!inAnchor){CloseRegisteredToolbarMenu();if(!inPanel&&!_settingsPreview)SetExpanded(false);}return;}
        Rect bridge=Rect.Empty;
        if(!at.IsEmpty&&!_toolbarMenuBounds.IsEmpty)
        {
            double top=Math.Min(at.Bottom,_toolbarMenuBounds.Top),bottom=Math.Max(at.Bottom,_toolbarMenuBounds.Top);
            if(_toolbarMenuBounds.Bottom<=at.Top){top=_toolbarMenuBounds.Bottom;bottom=at.Top;}
            bridge=new Rect(new Point(Math.Min(at.Left,_toolbarMenuBounds.Left),top),new Point(Math.Max(at.Right,_toolbarMenuBounds.Right),bottom));bridge.Inflate(4,4);
        }
        if(inMenu||inAnchor||bridge.Contains(screen)){_toolbarMenuOutside=null;return;}
        _toolbarMenuOutside??=DateTimeOffset.UtcNow;
        if((DateTimeOffset.UtcNow-_toolbarMenuOutside.Value).TotalMilliseconds<Math.Max(250,Settings.CloseDelay))return;
        CloseRegisteredToolbarMenu();if(!inPanel&&!_settingsPreview)SetExpanded(false);
    }
    private void StopToolbarMenuWatch(){_activeToolbarMenu=null;_activeToolbarAnchor=null;_toolbarMenuWatch?.Stop();_toolbarMenuPress?.Dispose();_toolbarMenuPress=null;_toolbarMenuOutside=null;}
    private void CloseRegisteredToolbarMenu(){if(_activeToolbarMenu is {} menu)menu.IsOpen=false;StopToolbarMenuWatch();}
}
