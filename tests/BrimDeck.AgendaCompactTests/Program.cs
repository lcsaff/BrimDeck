using System.Reflection;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using BrimDeck.Agenda;
using BrimDeck.Core;
using BrimDeck.Core.Agenda;
using BrimDeck.DesktopContracts;
using BrimDeck.PluginContracts;
class Program
{
 static int passed;static void Check(string name,bool value){if(!value)throw new Exception(name);Console.WriteLine("PASS "+name);passed++;}
 [STAThread]static int Main(){var app=new Application();int result=0;app.Dispatcher.InvokeAsync(async()=>{try{await Run();Console.WriteLine($"{passed} planner compact checks passed.");}catch(Exception error){Console.Error.WriteLine(error);result=1;}finally{app.Shutdown();}});app.Run();return result;}
 static async Task Run()
 {
  string folder=System.IO.Directory.CreateTempSubdirectory("BrimDeckAgendaCompact-").FullName;
  var settings=new DeckSettings{AgendaStripMode=AgendaStripMode.All,AgendaStripEventForm=AgendaStripEventForm.Title,AgendaStripTodoForm=AgendaStripTodoForm.Text};
  using var owner=new AgendaPlugin();owner.Activate(new Context());var look=new Look();IAgendaData? data=null;
  var painter=DispatchProxy.Create<IPanelPresentation,Paint>();var host=new Host(settings,()=>data!,look);
  data=owner.Bind(new(folder,Dispatcher.CurrentDispatcher,()=>settings,()=>false,_=>{},_=>{}){Presentation=painter,ViewHost=_=>host});
  while(!data.ReadState.HasValue)await Task.Delay(10);
  var now=new DateTime(2026,12,3,9,0,0);data.Clock=()=>now;var day=DateOnly.FromDateTime(now);
  data.Book.AddEvent("A long original event title",now.AddMinutes(10),null,false,now);
  data.Book.AddTodo("A long original todo description",day,now);
  data.Book.SetNote(day,"A long original note for measuring the retained scrolling slot");
  var request=new DesktopViewRequest(new(),1,look.Palette,false,null,(color,_)=>color,new(UiFonts.PanelChain),_=>new(UiFonts.PanelChain));
  var view=owner.CreateView("brimdeck.agenda.compact",request)!;var fitting=(IDesktopCompactView)view;var border=(Border)view;
  Check("planner compact declares the original first fitting priority",fitting.ReflowsCompactRow&&fitting.CompactRowFitPriority==0);
  double full=fitting.CompactMetrics.PreferredWidth,min=fitting.CompactMetrics.MinimumWidth;
  Check("planner natural metrics retain full content and final marks",full>min&&min>0&&fitting.FitCompactRow(double.PositiveInfinity)==full);
  var levels=(Array)view.GetType().GetField("_levels",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(view)!;
  var level2=(AgendaStripVisual)levels.GetValue(2)!;var rest=(AgendaStripVisual)levels.GetValue(3)!;
  double room=Math.Min(level2.Element.Width-1,rest.Element.Width+5+36+20);
  double width=fitting.FitCompactRow(room);
  var selected=(AgendaStripVisual)view.GetType().GetField("_selected",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(view)!;
  Check("planner fitting retains a genuine scrolling text before giving up all words",selected.Marquee is not null&&width<=room+.5&&width<full);
  var marquee=(Mark)selected.Marquee!;
  Check("planner scroll slot receives the residual width after fixed marks and five-DIP gap",Math.Abs(marquee.Options.Width-(room-rest.Element.Width-5))<1.01&&marquee.Options.Scroll);
  marquee.Finish();Check("planner records completion for a retained marquee line",(string?)view.GetType().GetField("_rested",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(view)==marquee.Text);
  Check("planner marks remain whole even when the requested room is too narrow",fitting.FitCompactRow(1)==min&&border.Child is Grid glyphs&&glyphs.Width==min);
  Check("planner expands back to its original full wording",fitting.FitCompactRow(full)==full);
  fitting.ArrangeCompactColumn(44,(element,metrics)=>element);border.Measure(new(44,double.PositiveInfinity));
  Check("planner side-edge column uses the original separate-kind layout",border.Child is Grid column&&column.Width==44&&column.Height>AgendaStripHeight());
  Check("planner can return from the upright column to its full row",fitting.FitCompactRow(full)==full&&border.Child is Grid row&&row.Width==full);
  int changed=0;fitting.CompactMetricsChanged+=(_,_)=>changed++;view.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));data.Book.SetNote(day,"");
  Check("planner listens to its own shared book and updates compact metrics",changed>0&&fitting.CompactMetrics.PreferredWidth<full);
  view.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));double stopped=fitting.CompactMetrics.PreferredWidth;data.Book.SetNote(day,"Detached updates do not rebuild a page");
  Check("planner compact releases book subscriptions when detached",fitting.CompactMetrics.PreferredWidth==stopped);
  owner.Dispose();System.IO.Directory.Delete(folder,true);
 }
 static double AgendaStripHeight()=>18;
 sealed class Context:IPluginContext
 {
  public string PluginId=>"brimdeck.agenda";public CancellationToken Lifetime=>CancellationToken.None;public void Register(PluginContribution contribution){}public void Own(IDisposable value){}public void Publish(string id,JsonNode? state){}public byte[] ReadResource(string path)=>throw new NotSupportedException();public JsonNode? ReadSettings(string? profile)=>new JsonObject();public void WriteSettings(string? profile,JsonNode? value){}
 }
 sealed class Host(DeckSettings settings,Func<IAgendaData> data,IPanelPalette look):IAgendaViewHost
 {
  public DeckSettings PanelSettings=>settings;public IAgendaData AgendaData=>data();public IPanelPalette Look=>look;public void AgendaKeyboard(TextBox box){}public void AgendaBeginTyping(Control box){}public void AgendaEndTyping(){}public void AgendaSettingsEdited(){}public bool AgendaNoticeKept(string id)=>false;public void AgendaOpenNotice(string id){}public FrameworkElement AgendaSourceIcon(AgendaSource source,double size)=>new Border();
 }
 sealed class Look:IPanelPalette
 {
  public PanelPalette Palette=PanelThemes.Resolve(PanelThemes.BuiltIn(PanelThemes.Dark)!);public int Generation=>1;public string Hex(string key)=>Palette[key].ToString();public Color ColorOf(string key)=>(Color)ColorConverter.ConvertFromString(Hex(key));public double Corner(double value)=>value;public Color? MarqueeBackdrop=>null;public bool InkFade=>false;
 }
}
public class Paint:DispatchProxy
{
 protected override object? Invoke(MethodInfo? method,object?[]? args)=>method!.Name switch
 {
  "get_PanelFont"=>new FontFamily(UiFonts.PanelChain),"get_InkRise"=>.35,
  "PixelsPerDip"=>VisualTreeHelper.GetDpi((Visual)args![0]!).PixelsPerDip,
  "CompactMiddle"=>Math.Round((double)args![0]!/2*(double)args[1]!)/(double)args[1]!,
  "CompactAbove"=>(double)args![0]!+.35*(double)args[1]!,
  "PlaceCompact"=>null,"OwnHover"=>null,"Animates"=>false,
  "Brush"=>new SolidColorBrush((Color)ColorConverter.ConvertFromString((string)args![0]!)),
  "Marquee"=>new Mark((PanelMarqueeOptions)args![0]!),_=>throw new NotSupportedException(method.Name)
 };
}
public sealed class Mark(PanelMarqueeOptions options):IPanelMarquee
{
 public PanelMarqueeOptions Options=>options;public string Text=>options.Text;public FrameworkElement Element{get;}=new Border{Width=options.Width,Height=options.Height};public event Action? Finished;public void Finish()=>Finished?.Invoke();
}
