using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.Core.Agenda;
using BrimDeck.DesktopContracts;
namespace BrimDeck.Agenda;
public sealed partial class AgendaPlugin
{
 // MainWindow.CompactAgenda fitting and scheduling, owned by the planner package.
 private sealed class AgendaCompactPanel:Border,IDesktopCompactView
 {
  private readonly AgendaPlugin _owner;private readonly IAgendaViewHost _host;private readonly DesktopViewRequest _request;
  private readonly DispatcherTimer _clock=new(DispatcherPriority.Background);
  private readonly AgendaStripVisual?[] _levels=new AgendaStripVisual?[AgendaStripView.Levels];
  private AgendaStripContent? _content;private IReadOnlyList<AgendaStripKind> _shown=[];private DateTime _now;
  private AgendaStripVisual? _selected;private double _room=double.PositiveInfinity;private bool _column,_watching;private string? _rested;
  private AgendaStripVisual? _scroll;private double _scrollRoom=double.NaN;
  internal AgendaCompactPanel(AgendaPlugin owner,IAgendaViewHost host,DesktopViewRequest request)
  {
   _owner=owner;_host=host;_request=request;UseLayoutRounding=false;
   _clock.Tick+=(_,_)=>Refresh();
   Loaded+=(_,_)=>{if(!_watching){_host.AgendaData.Changed+=Refresh;_watching=true;}Refresh();};
   Unloaded+=(_,_)=>{if(_watching)_host.AgendaData.Changed-=Refresh;_watching=false;_clock.Stop();};
   IsVisibleChanged+=(_,_)=>Schedule();Refresh();
  }
  public bool ReflowsCompactRow=>true;
  public int CompactRowFitPriority=>0;
  public double FitCompactRow(double width){ArrangeCompactRow(width);return _selected?.Element.Width??0;}
  public DesktopCompactMetrics CompactMetrics=>new(_levels[0]?.Element.Width??0,_levels[^1]?.Element.Width??0,
   AgendaStripView.Height(_request.Scale),ColumnPreferredWidth:36*_request.Scale,CenteredInk:true);
  public event EventHandler? CompactMetricsChanged;
  public void ArrangeCompactRow(double width)
  {
   if(!_column&&_selected is not null&&(Math.Abs(_room-width)<.01||Math.Abs(_selected.Element.Width-width)<.01))return;
   _column=false;_room=width;SelectRow();
  }
  public void ArrangeCompactColumn(double width,Func<FrameworkElement,DesktopCompactMetrics,FrameworkElement> viewport)
  {
   if(_column&&Math.Abs(_room-width)<.01)return;
   _column=true;_room=width;_rested=null;SelectColumn();
  }
  protected override void OnDpiChanged(DpiScale oldDpi,DpiScale newDpi){base.OnDpiChanged(oldDpi,newDpi);Refresh();}
  private AgendaStripVisual Build(int level,double slot=0)
  {
   var settings=_host.PanelSettings;
   var visual=_owner.Row(_content!,_shown,_now,settings.AgendaStripEventForm,settings.AgendaStripTodoForm,
    level,slot,_request.Scale,Presentation.PixelsPerDip(this),_host.Look,_rested);
   if(visual.Marquee is {} marquee)
   {
    if(_rested!=marquee.Text)_rested=null;
    marquee.Finished+=()=>{if(ReferenceEquals(_selected,visual))_rested=marquee.Text;};
   }
   return visual;
  }
  private void Refresh()
  {
   _clock.Stop();if(_owner._context is not {Lifetime.IsCancellationRequested:false})return;
   var before=CompactMetrics;var data=_host.AgendaData;_now=data.Clock();var settings=_host.PanelSettings;var book=data.Book;
   _content=AgendaStrip.Content(book.Events,book.Todos,book.Notes,_now);
   _shown=AgendaStrip.Shown(_content,settings.AgendaStripMode,settings.AgendaStripEvents,settings.AgendaStripTodos,settings.AgendaStripNote);
   _scroll=null;_scrollRoom=double.NaN;_selected=null;
   for(int level=0;level<_levels.Length;level++)_levels[level]=_shown.Count==0?null:Build(level);
   if(_column)SelectColumn();else SelectRow();Schedule();
   var after=CompactMetrics;
   if(before.PreferredWidth!=after.PreferredWidth||before.MinimumWidth!=after.MinimumWidth||before.Height!=after.Height)CompactMetricsChanged?.Invoke(this,EventArgs.Empty);
  }
  private void SelectRow()
  {
   // Exact original level order. The gliding level first measures its non-text marks,
   // then gives the remaining room (after the 5-DIP gap) to the one surviving text.
   AgendaStripVisual? part=_levels[0];
   if(part is not null&&part.Element.Width>_room+.5)
    for(int level=1;level<AgendaStripView.Levels;level++)
    {
     if(level==AgendaStripView.ScrollLevel)
     {
      double rest=_levels[level]?.Element.Width??0;
      double slot=_room-rest-CompactGeometry.Whole(5*CompactGeometry.SafeScale(_request.Scale));
      if(slot<AgendaStripView.MinimumSlot(_request.Scale))continue;
      if(_scroll is null||Math.Abs(_scrollRoom-slot)>.01){_scroll=Build(level,slot);_scrollRoom=slot;}
      part=_scroll;
     }
     else part=_levels[level];
     if(part is null||part.Element.Width<=_room+.5)break;
    }
   Show(part);
  }
  private void SelectColumn()=>Show(_content is null||_shown.Count==0?null:_owner.Column(_content,_shown,_now,
   double.IsFinite(_room)?_room:36*_request.Scale,_request.Scale,Presentation.PixelsPerDip(this),_host.Look));
  private void Show(AgendaStripVisual? part)
  {
   if(ReferenceEquals(_selected,part))return;
   _selected=part;Child=part?.Element;
   string tip=_content is null?"":AgendaStrip.Describe(_content,_shown,_now);
   ToolTip=tip;AutomationProperties.SetName(this,tip.Replace("\n",Loc.T("；","; ")));
  }
  private void Schedule()
  {
   _clock.Stop();var data=_host.AgendaData;var book=data.Book;var settings=_host.PanelSettings;
   if(!IsLoaded||!IsVisible||!_watching||book.Events.Count==0&&book.Todos.Count==0&&book.Notes.Count==0)return;
   var wait=AgendaStrip.NextChange(settings.AgendaStripEvents?book.Events:[],data.Clock())-data.Clock();
   _clock.Interval=(wait<TimeSpan.Zero?TimeSpan.Zero:wait)+TimeSpan.FromMilliseconds(200);_clock.Start();
  }
 }
}
