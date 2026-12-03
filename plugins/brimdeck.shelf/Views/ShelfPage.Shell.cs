using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Interop;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;
using BrimDeck.PluginContracts;
namespace BrimDeck.Transfer;
internal sealed partial class ShelfPage:Grid,IDesktopPageLayout,IDesktopPageInteraction,IDesktopNativeWheel,IDesktopToolbarState,IDesktopPageNavigation,IDesktopPageDrop
{
 private string? _toolbarState;
 private Grid Toolbar=>ShelfToolbar;
 private void UpdateMoreButton(){string state=$"{ShelfHidesSwitch}/{HideClock}/{NavigationName}/{ShelfFront}";if(state==_toolbarState)return;_toolbarState=state;_request.RefreshToolbar?.Invoke(this);}
 private bool VerticalWheel(int delta){_shelfSwipe.Vertical(DateTimeOffset.UtcNow);return false;}
 private readonly DesktopViewRequest _request;private readonly ShelfService _shelf;private readonly ShelfEnvironment _environment;private readonly IPluginContext _context;private readonly Action _openSettings;private readonly Func<DeckSettings> _ownerSettings;private Window? _owner;
 private CancellationTokenRegistration _viewRetirement;
 private readonly ShelfLook Look;private DeckSettings _settings=new();private DeckSettings Settings=>_settings;
 private readonly Grid _body=new();private readonly Grid ContentCanvas=new(){Width=520,Height=290},ShelfContent=new();
 internal readonly Grid ShelfToolbar=new(){Visibility=Visibility.Collapsed},ReplacementToolbar=new(){Visibility=Visibility.Collapsed},RightToolbar=new(),OverlayToolbar=new();
 public FrameworkElement NavigationIcon
 {
  get {var path=new System.Windows.Shapes.Path{Data=Settings.ShelfShown==ShelfShown.Files||Settings.ShelfStacked()&&ShelfFront==ShelfSide.Files?TrayPageIcon:ClipboardPageIcon,StrokeThickness=1.65,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,StrokeLineJoin=PenLineJoin.Round};
   path.SetBinding(System.Windows.Shapes.Shape.StrokeProperty,new System.Windows.Data.Binding(nameof(Button.Foreground)){RelativeSource=new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor,typeof(Control),1)});
   return new Viewbox{Width=16,Height=16,Child=new Canvas{Width=24,Height=24,Children={path}}};}
 }
 public string NavigationName=>Settings.ShelfStacked()&&!ShelfHidesSwitch?(ShelfFront==ShelfSide.Files?Loc.T("切换到剪贴板","Switch to clipboard"):Loc.T("切换到文件中转","Switch to file transfer")):Settings.ShelfShown switch{ShelfShown.Clipboard=>Loc.T("剪贴板","Clipboard"),ShelfShown.Files=>Loc.T("文件中转","File transfer"),_=>Loc.T("剪贴板与文件中转","Clipboard and transfer")};
 public bool PressNavigation(){if(!CanQuickSwitchShelf)return false;BringForward(ShelfFront==ShelfSide.Clipboard?ShelfSide.Files:ShelfSide.Clipboard);return true;}
 public void EnterDrop(bool opened){if(_draggingOut)return;_dropLeave?.Stop();if(!_dropping)BeginDrop(opened);}
 public void LeaveDrop(){if(_dropping)StartDropLeave(120);}
 public void CompleteDrop(IDataObject data,DependencyObject? source){_dropLeave?.Stop();if(_draggingOut||!_dropping)return;var category=source is null?null:_shelfTabs.Where(tab=>tab.Side==ShelfSide.Files&&(ReferenceEquals(tab.Tab,source)||tab.Tab.IsAncestorOf(source))).Select(tab=>tab.Id).FirstOrDefault();EndDrop(true);AddDropped(DroppedFiles.Paths(data),category);}
 public bool HideClock=>ClockLabel.Visibility!=Visibility.Visible;
 private readonly TextBlock ClockLabel=new();private readonly Button ShelfSearchButton=new(){Width=28};
 private Grid ExpandedContent=>this;private FrameworkElement HoverZone=>this;private FrameworkElement Island=>this;
 private bool IsShelfPage=>true;private bool _expanded=>IsVisible;private bool _preview=>_request.PreviewTime is not null;private bool IsActive=>Window.GetWindow(this)?.IsActive==true;
 private bool Animates=>Soft.For(_ownerSettings());private double _scale;private PanelHeader _header=PanelHeader.ForPanel(290);private object? Profile=>_request.ProfileId;
 private bool _pointerInside=>_request.PointerInsidePanel?.Invoke(this)??IsMouseOver;private bool _islandPressed=>IsMouseCaptured;private CompactStyle EffectiveStyle=>Settings.Style;
 private nint MonitorHandle=>Native.WindowsHost.MonitorFor(Window.GetWindow(this));
 private void Activate()=>Window.GetWindow(this)?.Activate();
 private void SetExpanded(bool value){if(!value)_request.ClosePanel?.Invoke(this);}
 private void ApplyPageHeader(PanelHeader header){_header=header;}
 private void RenderPageSwitch(){
  var target=ShelfHidesSwitch?ReplacementToolbar:OverlayToolbar;
  if(!ReferenceEquals(ShelfToolbar.Parent,target)){(ShelfToolbar.Parent as Panel)?.Children.Remove(ShelfToolbar);target.Children.Add(ShelfToolbar);}
  ReplacementToolbar.Visibility=ShelfHidesSwitch?Visibility.Visible:Visibility.Collapsed;
  OverlayToolbar.Visibility=ShelfHidesSwitch?Visibility.Collapsed:Visibility.Visible;
  UpdateShelfPageButton();UpdateMoreButton();
 }
 private void PointerChanged(bool inside)=>_request.InteractionChanged?.Invoke(this);
 private static uint GetDoubleClickTime()=>DoubleClickTime();
 [System.Runtime.InteropServices.DllImport("user32",EntryPoint="GetDoubleClickTime")]private static extern uint DoubleClickTime();
 private Rect ScreenBounds(FrameworkElement view)=>new(view.PointToScreen(new()),view.PointToScreen(new Point(view.ActualWidth,view.ActualHeight)));
 private bool KeyboardHeld=>_request.KeyboardHeld?.Invoke(this)==true;
 internal ShelfPage(DesktopViewRequest request,ShelfService shelf,ShelfEnvironment environment,IPluginContext context,Action openSettings,Func<DeckSettings> ownerSettings)
 {
  _request=request;_shelf=shelf;_environment=environment;_context=context;_openSettings=openSettings;_ownerSettings=ownerSettings;_scale=request.Scale;_settings=PrepareSettings(ownerSettings(),request.Options);Motion.Enabled=Soft.For(_settings);
  ShelfFonts.Panel=request.PanelFont;ShelfFonts.Text=request.PanelFont;ShelfFonts.Display=request.PanelFont;
  Look=new(){Current=request.Palette,HighContrast=request.HighContrast};ShelfLook.Set(this,Look);ShelfTheme.Main=Look;Look.PublishTo(Resources);Soft.SetPanelSettings(this,Settings);ShelfUI.SetScale(this,_scale);
  Resources.MergedDictionaries.Add(new(){Source=new Uri("/"+typeof(ShelfPage).Assembly.GetName().Name+";component/Views/ShelfResources.xaml",UriKind.Relative)});
  Children.Add(_body);_body.Children.Add(ShelfContent);OverlayToolbar.Children.Add(ShelfToolbar);RightToolbar.Children.Add(ShelfSearchButton);
  ShelfSearchButton.SetResourceReference(StyleProperty,"PanelGlyphButton");ShelfSearchButton.Margin=new Thickness(0,0,4,0);ShelfSearchButton.VerticalAlignment=VerticalAlignment.Center;
  var searchGlyph=new System.Windows.Shapes.Path{Data=Geometry.Parse("M 10.5,3.5 A 7,7 0 1 1 10.5,17.5 A 7,7 0 1 1 10.5,3.5 Z M 15.6,15.6 L 21,21"),StrokeThickness=2,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round};
  searchGlyph.SetBinding(System.Windows.Shapes.Shape.StrokeProperty,new System.Windows.Data.Binding(nameof(Button.Foreground)){Source=ShelfSearchButton});
  ShelfSearchButton.Content=new Viewbox{Width=15,Height=15,Child=new Canvas{Width=24,Height=24,Children={searchGlyph}}};ShelfSearchButton.Click+=ShelfSearch_Click;
  AllowDrop=true;PreviewDragEnter+=ShelfDragEnter;PreviewDragOver+=ShelfDragOver;PreviewDragLeave+=ShelfDragLeave;PreviewDrop+=ShelfDrop;
  PreviewMouseDown+=ShelfPreviewMouseDown;PreviewMouseUp+=ShelfPreviewMouseUp;
  Loaded+=(_,_)=>{_owner=Window.GetWindow(this);if(_owner is not null)_owner.Deactivated+=OwnerDeactivated;_shelf.Changed+=ShelfChanged;_shelf.TabChanged+=ShelfChanged;ShelfFiles.Changed+=FolderFiguresChanged;RenderShelf();ResumeViewState();};
  Unloaded+=(_,_)=>{bool keep=_owner?.IsVisible==true&&!_context.Lifetime.IsCancellationRequested&&!_stateRetired;if(_owner is not null)_owner.Deactivated-=OwnerDeactivated;_owner=null;_shelf.Changed-=ShelfChanged;_shelf.TabChanged-=ShelfChanged;ShelfFiles.Changed-=FolderFiguresChanged;ReleaseView(keep);};
  _viewRetirement=context.Lifetime.Register(()=>{Dispatcher.InvokeAsync(()=>ReleaseView());});
 }
 public void ArrangePage(double width,double height,double bodyTop){ApplyOwnerPolicy();bool changed=ContentCanvas.Width!=width||ContentCanvas.Height!=height;ContentCanvas.Width=width;ContentCanvas.Height=height;if(changed&&ShelfContent.Children.Count>0)StretchShelf();else RenderShelf(lazy:true);}
 private void OwnerDeactivated(object? sender,EventArgs e){if(!_stateRetired&&_shelfEdit is not null&&!_editCommitting){_shelfEdit=null;RenderShelf();}}
 public void Opened(bool fromCompact)
 {
  bool changed=_shelfStale||ShelfContent.Children.Count==0||_shelfDetail is null&&!ShelfRowsCurrent(files:true);
  if(fromCompact){changed|=Settings.ShelfStacked()&&_shelfFront!=ShelfSide.Files;_shelfFront=ShelfSide.Files;}
  if(changed)RenderShelf();
 }
 public bool ManagesKeyboard=>true;
 public bool Holds(bool active)=>ShelfHolds;
 public bool Escape()=>ShelfEscape();
 public void PressedAt(object? source){if(_searchBox is not {IsKeyboardFocusWithin:true} box||box.Parent is not Visual host)return;if(source is Visual pressed&&(host==pressed||host.IsAncestorOf(pressed)))return;EndTyping();Keyboard.ClearFocus();}public void Released(){}public void Flush()=>ShelfContent.ReleaseMouseCapture();
 public void Closed()
 {
  if(!_stateRetired)ResetShelf();CloseMenu();_shelfNoticeTimer?.Stop();
  if(_shelfNotice is not null){Children.Remove(_shelfNotice);_shelfNotice=null;}_shelfNoticeTimer=null;
 }
 private void ReleaseView(bool keepPending=false)
 {
  if(keepPending){CloseMenu();_dropLeave?.Stop();_shareSettle?.Stop();_shelfPrebuild?.Stop();return;}
  _viewRetirement.Dispose();
  Closed();_dropLeave?.Stop();_movingTimer?.Stop();_flashTimer?.Stop();_fileClickWait?.Stop();_shareSettle?.Stop();_shelfPrebuild?.Stop();
 }
 public bool Wheel(int delta,bool horizontal)=>horizontal?ShelfSideWheel(delta):VerticalWheel(delta);
 private void ApplyOwnerPolicy()
 {
  var actual=_ownerSettings();_settings.Animations=actual.Animations;_settings.AnimationDuration=actual.AnimationDuration;_settings.MemoryMode=actual.MemoryMode;
  Soft.SetPanelSettings(this,_settings);Motion.Enabled=Soft.For(actual);
 }
 private static DeckSettings PrepareSettings(DeckSettings actual,JsonObject options)
 {
  const string id="brimdeck.shelf";var result=actual.Copy();
  var values=(result.PluginValues[id] as JsonObject)?.DeepClone().AsObject()??new();
  var globals=(result.PluginGlobals[id] as JsonObject)?.DeepClone().AsObject()??new();
  if(options.ContainsKey(nameof(DeckSettings.PluginValues))||options.ContainsKey(nameof(DeckSettings.PluginGlobals)))
  {
   var parsed=options.Deserialize<DeckSettings>()??new();
   if(parsed.PluginValues[id] is JsonObject scope)foreach(var pair in scope)values[pair.Key]=pair.Value?.DeepClone();
   if(parsed.PluginGlobals[id] is JsonObject scopeGlobal)foreach(var pair in scopeGlobal)globals[pair.Key]=pair.Value?.DeepClone();
  }
  else foreach(var pair in options)
  {
   var target=Profiles.GlobalKeys.Contains(pair.Key)||globals.ContainsKey(pair.Key)&&!values.ContainsKey(pair.Key)?globals:values;
   target[pair.Key]=pair.Value?.DeepClone();
  }
  result.PluginValues[id]=values;result.PluginGlobals[id]=globals;return result;
 }
 private void SaveSettings(DeckSettings next)
 {
  if(_context.Lifetime.IsCancellationRequested)return;
  foreach(bool global in new[]{false,true}){
   bool changed=false;var before=(global?Settings.PluginGlobals:Settings.PluginValues)["brimdeck.shelf"] as JsonObject??new();var after=(global?next.PluginGlobals:next.PluginValues)["brimdeck.shelf"] as JsonObject??new();
   var values=_context.ReadSettings(global?null:_request.ProfileId) as JsonObject??new();
   foreach(var pair in after)if(!JsonNode.DeepEquals(before[pair.Key],pair.Value)){values[pair.Key]=pair.Value?.DeepClone();changed=true;}
   if(changed)_context.WriteSettings(global?null:_request.ProfileId,values);
  }
  _settings=next;_shelf.Apply(next);
 }
}

internal static class ShelfPageChevron
{
 internal static readonly Thickness ChevronDrop=new(0,1,0,-1);
 internal static TextBlock Chevron()=>new(){Text="",FontFamily=new FontFamily(UiFonts.IconChain),FontSize=12,Margin=ChevronDrop,RenderTransformOrigin=new Point(.5,.4688),VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center};
}
