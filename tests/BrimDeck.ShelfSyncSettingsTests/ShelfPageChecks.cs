using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;
using BrimDeck.Transfer;
internal static class ShelfPageChecks
{
 const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;
 static object? Field(object owner,string name)=>owner.GetType().GetField(name,Hidden)!.GetValue(owner);
 static object? Call(object owner,string name,params object[] args){var method=owner.GetType().GetMethod(name,Hidden)!;return method.Invoke(owner,method.GetParameters().Select((p,i)=>i<args.Length?args[i]:p.DefaultValue).ToArray());}
 static void Pump(){var frame=new DispatcherFrame();Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ContextIdle,()=>frame.Continue=false);Dispatcher.PushFrame(frame);}
 internal static void Run(Action<string,bool> check,ShelfPlugin plugin,IShelfWorkspace workspace,Func<DesktopViewRequest> request,Action<Action<DeckSettings>> change,string output,FileShareFixture share)
 {
  var root=Directory.CreateTempSubdirectory("BrimDeckShelfPage-");
  var badge=(ShelfCompactBadge)plugin.CreateView("brimdeck.shelf.compact",request())!;
  check("Shelf compact omits its original tray and count at zero",badge.CompactMetrics.PreferredWidth==0&&badge.CompactMetrics.Height==0);
  badge.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
  foreach(double scale in new[]{1d,1.15,1.5})foreach(double dpi in new[]{1d,1.25,1.5,2d,3d})foreach(int count in new[]{1,10,9999})
  {
   var tray=(Grid)Call(badge,"Tray",count,scale,dpi)!;tray.Measure(new(tray.Width,tray.Height));tray.Arrange(new(0,0,tray.Width,tray.Height));tray.UpdateLayout();var number=tray.Children.OfType<TextBlock>().Single();
   bool Whole(double value)=>Math.Abs(value*dpi-Math.Round(value*dpi))<.0001;
   check($"Shelf compact {count} scale {scale} DPI {dpi} keeps tray/figure pixel boundaries and all digits",tray.Children.OfType<System.Windows.Shapes.Path>().Count()==1&&number.Text==count.ToString(System.Globalization.CultureInfo.InvariantCulture)&&number.TextWrapping==TextWrapping.NoWrap&&Whole(tray.Width)&&Whole(number.Margin.Left)&&number.ActualWidth+number.Margin.Left+number.Margin.Right+.001>=number.DesiredSize.Width);
  }
  for(int i=0;i<50;i++)workspace.Data.Clips.Add(new(){Text=$"Original row fixture {i}",Copied=DateTimeOffset.Now.AddMinutes(-i),Kind=ClipKind.Text});
  string file=Path.Combine(root.FullName,"fixture.txt");File.WriteAllText(file,"source");workspace.AddFiles([file],null);
  check("Shelf compact reacts to the actual workspace without recreating the root",badge.CompactMetrics.PreferredWidth>0&&badge.Children.Count==1);
  foreach(var key in new[]{"PanelGlyphButton","PanelIconButton","PanelTextButton"})Application.Current.Resources[key]=new Style(typeof(Button));
  foreach(var key in new[]{"PanelSearchBox","ShelfEditBox"})Application.Current.Resources[key]=new Style(typeof(TextBox));
  Application.Current.Resources["PanelKeyboardFocus"]=new Style();
  change(s=>{s.ClipboardPage=true;s.ShelfArrangement=ShelfArrangement.Split;s.ShelfShown=ShelfShown.Both;s.ShelfClipView=ClipView.Single;s.ShelfFileView=FileView.Two;});
  int collapsed=0;var capsule=new Rect(100,200,180,32);
  var page=(ShelfPage)plugin.CreateView("brimdeck.shelf.page",request() with{PageInputEnabled=_=>false,ClosePanel=_=>collapsed++,CollapsedScreenBounds=_=>capsule})!;
  var window=new Window{Width=620,Height=290,Content=Body(page),ShowActivated=false,WindowStyle=WindowStyle.None,Background=Brushes.Transparent,ShowInTaskbar=false};
  window.Show();page.ArrangePage(620,290,36);Pump();page.UpdateLayout();
  var inbox=Walk(page.OverlayToolbar).OfType<Button>().Single(button=>System.Windows.Automation.AutomationProperties.GetName(button)==share.ReceiveLabel);
  inbox.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
  check("Shelf original receive-inbox button delegates to the live file-transfer capability",share.Inboxes==1);
  check("Elevated drop capability follows actual page and column preferences without probing fake paths",plugin.AcceptsExternalFiles("brimdeck.shelf.page",new())&&!plugin.AcceptsExternalFiles("brimdeck.shelf.page",new(){ShelfShown=ShelfShown.Clipboard})&&!plugin.AcceptsExternalFiles("brimdeck.shelf.page",new(){ClipboardPage=false}));
  Call(page,"ShowShelfNotice","Visible source status");
  var notice=(Border)Field(page,"_shelfNotice")!;
  check("Shelf source status toast is attached to the actual visible page overlay",page.IsAncestorOf(notice)&&notice.IsVisible);
  var pending=workspace.Data.Files.Single(item=>item.Path==file);
  Call(page,"WaitForSecondClick",pending);Call(page,"WatchMoved",new List<TransferFile>{pending});
  ((IDesktopPageInteraction)page).Closed();
  check("Collapsing Shelf preserves delayed single-click paste and moved-file monitoring",((DispatcherTimer)Field(page,"_fileClickWait")!).IsEnabled&&((DispatcherTimer)Field(page,"_movingTimer")!).IsEnabled);
  check("Collapsing Shelf releases its visible status toast",Field(page,"_shelfNotice") is null||((Border)Field(page,"_shelfNotice")!).Visibility!=Visibility.Visible);
  ((DispatcherTimer)Field(page,"_fileClickWait")!).Stop();((DispatcherTimer)Field(page,"_movingTimer")!).Stop();
  System.IO.File.Delete(file);((IDesktopPageInteraction)page).Opened(false);
  check("Reopening Shelf refreshes external file changes before reusing its rows",(bool)Call(page,"ShelfRowsCurrent",true)!);
  System.IO.File.WriteAllText(file,"source");Call(page,"RenderShelf",false);Pump();page.UpdateLayout();
  check("Shelf Windows share receives its real owner capsule avoidance bounds",(Rect?)Call(page,"CapsuleScreenRect")==capsule);
  var shareTarget=((System.Collections.IEnumerable)Call(page,"FileShareTargets",new List<TransferFile>{pending})!).Cast<object>().First();
  var startShare=(Action)shareTarget.GetType().GetProperty("Open")!.GetValue(shareTarget)!;
  int prior=collapsed;startShare();check("Starting the original file transfer closes the owner island",share.Calls==1&&collapsed==prior+1);
  share.HasOpenShare=true;startShare();check("An existing file transfer is reactivated with the original visible status without closing again",share.Calls==2&&collapsed==prior+1&&page.IsAncestorOf((Border)Field(page,"_shelfNotice")!));share.HasOpenShare=false;

  ((IDesktopPageInteraction)page).Closed();
  change(settings=>{settings.MemoryMode=MemoryMode.Smooth;settings.Animations=false;});page.ArrangePage(620,290,36);
  check("Shelf uses actual owner animation policy rather than opaque-option defaults",!(bool)page.GetType().GetProperty("Animates",Hidden)!.GetValue(page)!);
  var projected=plugin.CreateView("brimdeck.shelf.page",request() with{Options=new System.Text.Json.Nodes.JsonObject{[nameof(DeckSettings.ShelfFileShare)]=60},PageInputEnabled=_=>false})!;
  var prepared=(DeckSettings)Field(projected,"_settings")!;
  check("Shelf opaque preview overlays only its own options on actual general settings",prepared.ShelfFileShare==60&&prepared.MemoryMode==MemoryMode.Smooth&&!prepared.Animations);
  window.Hide();workspace.Edited();
  var prebuild=Field(page,"_shelfPrebuild") as DispatcherTimer;
  check("Smooth hidden Shelf schedules the original 1.5 second idle prebuild",prebuild is {IsEnabled:true}&&prebuild.Interval==TimeSpan.FromSeconds(1.5));
  Wait(()=>!(bool)Field(page,"_shelfStale")!);
  check("Smooth idle prebuild refreshes hidden rows and then stops",!prebuild!.IsEnabled&&!(bool)Field(page,"_shelfStale")!);
  window.Show();change(settings=>{settings.MemoryMode=MemoryMode.Balanced;settings.Animations=true;});page.ArrangePage(620,290,36);Pump();page.UpdateLayout();
  check("Shelf page publishes its requested profile font before constructing the source resources",((FontFamily)page.Resources["FontPanel"]).Source==((DesktopViewRequest)Field(page,"_request")!).PanelFont.Source);
  check("Shelf page uses original virtualized rows instead of generic ListBoxes",!Walk(page).OfType<ListBox>().Any()&&Walk(page).OfType<ShelfRowList>().Count()==2);
  var body=(Grid)Field(page,"ShelfContent")!;var columns=(Grid)body.Children[0];
  check("Shelf original split layout keeps file width, gap and content insets",columns.ColumnDefinitions.Count==3&&columns.ColumnDefinitions[1].Width.Value==40&&body.Margin.Left==24&&body.Margin.Bottom==12);
  var rows=(System.Collections.IDictionary)Field(page,"_shelfRows")!;check("Shelf original list realizes only viewport rows",rows.Count>0&&rows.Count<workspace.Data.Clips.Count);
  Save(page,Path.Combine(output,"page-split.png"));
  Guid id=workspace.Data.Clips[0].Id;Call(page,"OpenDetail",ShelfSide.Clipboard,id);Pump();
  check("Shelf original details replace navigation and reserve clock",page.ReplacementToolbar.Visibility==Visibility.Visible&&page.HideClock&&Field(page,"_shelfDetail") is not null);
  Save(page,Path.Combine(output,"page-detail.png"));check("Shelf Escape returns from details before closing panel",page.Escape()&&Field(page,"_shelfDetail") is null);
  Call(page,"BeginEdit",id);Pump();var editor=(TextBox)Field(page,"_editBox")!;editor.Text="Edited through original page";Call(page,"CommitText");
  check("Shelf original in-place editor updates shared storage",workspace.Data.Clips.First(c=>c.Id==id).Text=="Edited through original page"&&Field(page,"_shelfEdit") is null);
  Call(page,"ShelfSearch_Click",page,new RoutedEventArgs());Pump();
  var search=(TextBox)Field(page,"_searchBox")!;search.Text="Original row fixture 49";Pump();
  check("Shelf original search filters across shared entries",((System.Collections.IList)Call(page,"VisibleClips")!).Count==1&&page.OverlayToolbar.Visibility==Visibility.Visible);
  Save(page,Path.Combine(output,"page-search.png"));check("Shelf Escape closes search before shell",page.Escape()&&!((bool)Field(page,"_shelfSearching")!));
  var data=new DataObject(DataFormats.FileDrop,new[]{file});check("Shelf drop capability accepts files only when transfer is shown",plugin.AcceptsDrop("brimdeck.shelf.page",data,new())&&!plugin.AcceptsDrop("brimdeck.shelf.page",data,new(){ShelfShown=ShelfShown.Clipboard}));
  page.EnterDrop(false);check("Shelf native drag keeps panel open while arrival is active",page.Holds(false));page.CompleteDrop(data,null);check("Shelf native drop clears arrival hold and preserves actual file storage",!((bool)Field(page,"_dropping")!)&&workspace.Data.Files.Any(f=>f.Path==file));
  window.Content=null;window.Close();Pump();
  check("Unloading Shelf releases delayed click, moving watch and status timers",!((DispatcherTimer)Field(page,"_fileClickWait")!).IsEnabled&&!((DispatcherTimer)Field(page,"_movingTimer")!).IsEnabled&&Field(page,"_shelfNoticeTimer") is null);

  change(s=>s.ShelfArrangement=ShelfArrangement.Stacked);
  var stacked=(ShelfPage)plugin.CreateView("brimdeck.shelf.page",request() with{PageInputEnabled=_=>false})!;window=new(){Width=620,Height=290,Content=Body(stacked),ShowActivated=false,WindowStyle=WindowStyle.None,ShowInTaskbar=false};window.Show();stacked.ArrangePage(620,290,36);Pump();
  check("Shelf stacked layout uses original transparent sidebar deck",Field(stacked,"_deck") is not null);
  string before=stacked.NavigationName;check("Shelf same-page navigation switches original front column",stacked.PressNavigation()&&stacked.NavigationName!=before);
  check("Shelf navigation icons are independent visuals",!ReferenceEquals(stacked.NavigationIcon,stacked.NavigationIcon));
  Save(stacked,Path.Combine(output,"page-stacked.png"));
  Call(stacked,"ShelfSearch_Click",stacked,new RoutedEventArgs());Pump();
  var retainedSearch=(TextBox)Field(stacked,"_searchBox")!;retainedSearch.Text="Original row fixture";retainedSearch.Select(3,5);
  Call(stacked,"BeginEdit",id);Pump();var retainedEditor=(TextBox)Field(stacked,"_editBox")!;retainedEditor.Text="Unsaved migration draft";retainedEditor.Select(4,7);
  var oldHost=(Panel)stacked.Parent;oldHost.Children.Remove(stacked);Pump();
  check("Changing page keeps Shelf search and edit state while the owning window remains open",(bool)Field(stacked,"_shelfSearching")!&&Field(stacked,"_shelfEdit") is not null&&retainedEditor.Text=="Unsaved migration draft");
  oldHost.Children.Add(stacked);Pump();
  Call(stacked,"ShowShelfNotice","Migration status");Call(stacked,"WatchMoved",new List<TransferFile>{pending});
  var transfer=stacked as IDesktopViewState;check("Shelf provides an opaque semantic state carrier",transfer is not null);
  if(transfer is null)throw new InvalidOperationException("Missing Shelf state carrier");
  object? state=transfer.CaptureViewState();
  check("Capturing Shelf retires old timers before replacing the view",!((DispatcherTimer)Field(stacked,"_movingTimer")!).IsEnabled&&!((DispatcherTimer)Field(stacked,"_shelfNoticeTimer")!).IsEnabled);
  window.Content=null;Pump();change(s=>s.ShelfFileShare=63);
  var replacement=(ShelfPage)plugin.CreateView("brimdeck.shelf.page",request() with{PageInputEnabled=_=>false})!;
  ((IDesktopViewState)replacement).RestoreViewState(state);window.Content=Body(replacement);replacement.ArrangePage(620,290,36);Pump();
  var migratedEditor=(TextBox)Field(replacement,"_editBox")!;var migratedSearch=(TextBox)Field(replacement,"_searchBox")!;
  check("Shelf replacement restores unsaved text and selection with new owner controls",!ReferenceEquals(retainedEditor,migratedEditor)&&migratedEditor.Text=="Unsaved migration draft"&&migratedEditor.SelectionStart==4&&migratedEditor.SelectionLength==7);
  check("Shelf replacement preserves search, front and source settings commit",migratedSearch.Text=="Original row fixture"&&migratedSearch.SelectionStart==3&&migratedSearch.SelectionLength==5&&Equals(Field(replacement,"_shelfFront"),Field(stacked,"_shelfFront"))&&((DeckSettings)Field(replacement,"_settings")!).ShelfFileShare==63);
  check("Shelf replacement resumes moving watch and actual toast without resetting deadline",((DispatcherTimer)Field(replacement,"_movingTimer")!).IsEnabled&&replacement.IsAncestorOf((Border)Field(replacement,"_shelfNotice")!)&&((DispatcherTimer)Field(replacement,"_shelfNoticeTimer")!).Interval<=TimeSpan.FromSeconds(3));
  var alien=(ShelfPage)plugin.CreateView("brimdeck.shelf.page",request() with{ProfileId="different-profile",PageInputEnabled=_=>false})!;((IDesktopViewState)alien).RestoreViewState(state);
  check("Shelf state refuses transfer to another profile",Field(alien,"_shelfEdit") is null&&Field(alien,"_searchBox") is null);
  Call(replacement,"CommitText");check("Migrated editor commits through the new owner exactly once",workspace.Data.Clips.First(c=>c.Id==id).Text=="Unsaved migration draft");
  window.Close();
  foreach(var clip in workspace.Data.Clips.Where(c=>c.Text.StartsWith("Original row fixture")||c.Id==id).ToArray())workspace.Data.Clips.Remove(clip);workspace.RemoveFiles(workspace.Data.Files.Where(f=>f.Path==file).ToArray());check("Shelf compact clears its metrics after the last file is removed",badge.CompactMetrics.PreferredWidth==0);badge.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));root.Delete(true);
 }
 static void Wait(Func<bool> condition){long deadline=Environment.TickCount64+4000;var frame=new DispatcherFrame();var poll=new DispatcherTimer(DispatcherPriority.Background){Interval=TimeSpan.FromMilliseconds(20)};poll.Tick+=(_,_)=>{if(condition()||Environment.TickCount64>deadline){poll.Stop();frame.Continue=false;}};poll.Start();Dispatcher.PushFrame(frame);if(!condition())throw new InvalidOperationException("Source idle prebuild did not settle");}
 static FrameworkElement Body(FrameworkElement page){var grid=new Grid();grid.RowDefinitions.Add(new(){Height=new GridLength(36)});grid.RowDefinitions.Add(new());Grid.SetRow(page,1);grid.Children.Add(page);return grid;}
 static IEnumerable<DependencyObject> Walk(DependencyObject root){yield return root;for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)foreach(var item in Walk(VisualTreeHelper.GetChild(root,i)))yield return item;}
 static void Save(FrameworkElement view,string path){view.UpdateLayout();var rtb=new RenderTargetBitmap(620,290,96,96,PixelFormats.Pbgra32);rtb.Render(view);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(rtb));using var file=File.Create(path);encoder.Save(file);}
}
