using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;
namespace BrimDeck.Usage;
internal sealed partial class UsagePage : Grid,IDesktopPageLayout,IDesktopPageInteraction
{
    private readonly Grid ContentCanvas=new() { Width=760,Height=240 };
    private readonly Grid UsageContent=new();
    private readonly Grid _leaving=new() {IsHitTestVisible=false};
    private readonly PageHandover _handover;
    internal readonly Grid ModelToolbar=new() {Margin=new Thickness(10,0,132,0),VerticalAlignment=VerticalAlignment.Center};
    internal readonly StackPanel ApplicationPages=new() {Orientation=Orientation.Horizontal};
    internal readonly Grid ReplacementToolbar=new() {Visibility=Visibility.Collapsed};
    internal readonly StackPanel RightToolbar=new() {Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
    private readonly TextBlock ClockLabel=new();
    private readonly Button ModelChartButton=new();
    private readonly Func<DeckSettings> _settingsReader;
    private readonly Func<IReadOnlyList<ProviderSnapshot>> _snapshotsReader;
    private readonly Func<DateTime?,Task> _refresh;
    private readonly Func<bool> _reading,_completed;
    private readonly Action _collapse;
    private bool _details;
    private bool _refreshing=>_reading();
    private bool _firstReadEnded=>_completed();
    private int _days=1,_applicationPage;
    private double _scale,_bodyTop=36;
    private readonly Dictionary<Guid,int> _quotaPages=[];
    private DeckSettings Settings=>_settingsReader();
    private IReadOnlyList<ProviderSnapshot> Snapshots=>_snapshotsReader();
    private readonly PanelLook Look;
    private PanelHeader _header=PanelHeader.ForPanel(240);
    private readonly UsageServices _app;
    private Rect? _popupReturnArea;
    private bool Refreshing=>_refreshing;
    private IntPtr MonitorHandle=>Native.WindowsHost.MonitorFor(Window.GetWindow(this));
    private Task RefreshAsync()=>_refresh(_historyStart);
    private bool Animates=>Soft.For(Settings);
    private void ApplyPageHeader(PanelHeader header)=>_header=header;
    public void RenderUsage()
    {
        RenderSyncButton();
        if(_detailPopup is not null){_flippedColumn=null;return;}
        var build=ColumnsBuild();
        if(build is not null && build==_usageBuilt && _usageHandover==Handover.None && UsageContent.Children.Count>0)return;
        var motion=_usageHandover;_usageHandover=Handover.None;
        string form=_usageForm;
        _handover.Hold(UsageContent);RenderUsagePage();_usageBuilt=build;_usageHeaderBuilt=_header;
        if(motion==Handover.None && form.Length>0 && form!=_usageForm)motion=Handover.Morph;
        if(!IsVisible)motion=Handover.None;
        _handover.Release(UsageContent,motion);
        if(_flippedColumn is {} flipped && IsVisible && motion==Handover.None)
            foreach(var column in UsageContent.Children.OfType<Panel>().SelectMany(panel=>panel.Children.OfType<Border>()).Where(border=>Equals(border.Tag,flipped)))PageHandover.Brighten(column);
        _flippedColumn=null;
        ReplacementToolbar.Visibility=_details?Visibility.Visible:Visibility.Collapsed;
        ApplicationPages.Visibility=!_details&&ApplicationPages.Children.Count>0?Visibility.Visible:Visibility.Collapsed;
        ModelChartButton.Visibility=_details?Visibility.Visible:Visibility.Collapsed;
        PageHandover.Arrive(ModelToolbar,motion);
    }
    private async void SyncNow(){try{await RefreshAsync();}catch(OperationCanceledException){} }
    private void SetExpanded(bool open,bool keyboard=false){if(!open)_collapse();}
    public void ArrangePage(double width,double height,double bodyTop)
    {
        bool changed=ContentCanvas.Width!=width||ContentCanvas.Height!=height||_bodyTop!=bodyTop;
        ContentCanvas.Width=width;ContentCanvas.Height=height;_bodyTop=bodyTop;
        if(changed) { _usageBuilt=null;RenderUsage(); }
    }
    public bool Holds(bool active)
    {
        if(_detailPopup is {IsVisible:true})return true;
        return !active && _popupReturnArea is {} area && Native.WindowsHost.CursorIn(area);
    }
    public bool Escape(){if(_detailPopup is {} popup){popup.Close();return true;}if(_details){ShowModelDetails(false);return true;}return false;}
    public void PressedAt(object? source){_popupReturnArea=null;if(source is not DependencyObject target||!IsAncestorOf(target))_detailPopup?.Close();}
    public void Released() { }
    public void Flush() { }
    public void Closed(){_detailPopup?.Close();_popupReturnArea=null;_syncRingTimer?.Stop();}
    internal UsagePage(DesktopViewRequest request,Func<DeckSettings> settings,Func<IReadOnlyList<ProviderSnapshot>> snapshots,
        Pricing prices,Func<DateTime?,Task> refresh,Func<bool> reading,Func<bool> completed,Func<bool> exiting,Action openSettings,Action collapse,
        Func<bool> automatic,Func<DateTime> cycleStarted,Func<bool> asked,Action<bool> setAutomatic)
    {
        _settingsReader=settings;_snapshotsReader=snapshots;_refresh=refresh;_reading=reading;_completed=completed;_collapse=collapse;_scale=request.Scale;
        _automatic=automatic;_cycleStarted=cycleStarted;_asked=asked;_setAutomatic=setAutomatic;
        _app=new UsageServices(prices,exiting,openSettings);Look=new PanelLook {Current=request.Palette,HighContrast=request.HighContrast};
        Fonts.Panel=request.PanelFont;Fonts.Text=new(UiFonts.Chain(UiFontRole.Text,Settings.UiFont));Fonts.Display=new(UiFonts.Chain(UiFontRole.Display,Settings.UiFont));
        PanelLook.Set(this,Look);PanelTheme.Main=Look;Look.PublishTo(Resources);Soft.SetPanelSettings(this,Settings);UI.SetScale(this,_scale);
        Resources.MergedDictionaries.Add(new ResourceDictionary {Source=new Uri("/"+typeof(UsagePage).Assembly.GetName().Name+";component/Views/ModelDetailsResources.xaml",UriKind.Relative)});
        _handover=new PageHandover(_leaving);Children.Add(UsageContent);Children.Add(_leaving);
        ReplacementToolbar.Children.Add(ModelToolbar);
        var chart=new System.Windows.Shapes.Path {Data=Geometry.Parse("M 3,13 H 5 V 21 H 3 Z M 10,3 H 14 V 21 H 10 Z M 18,8 H 22 V 21 H 18 Z"),Stroke=UI.Brush(Look.Secondary),StrokeThickness=1.65};
        ModelChartButton.Content=new Viewbox{Width=18,Height=18,Child=new Canvas{Width=24,Height=24,Children={chart}}};
        ModelChartButton.SetResourceReference(StyleProperty,"PanelGlyphButton");ModelChartButton.Click+=ModelChart_Click;
        BuildSyncButton();RightToolbar.Children.Add(ModelChartButton);RightToolbar.Children.Add(SyncButton);
        Loaded+=(_,_)=>RenderUsage();Unloaded+=(_,_)=>Closed();
    }
}
internal sealed record UsageServices(Pricing Prices,Func<bool> IsExiting,Action ShowSettings)
{
    public bool Exiting=>IsExiting();
    public void OpenSettings()=>ShowSettings();
}
