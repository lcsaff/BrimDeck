using System.Collections;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;
internal static class ShelfHostChecks
{
 const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
 static object? Field(object owner,string name)=>owner.GetType().GetField(name,Hidden)!.GetValue(owner);
 static object? Call(object owner,string name,params object[] args){var method=owner.GetType().GetMethod(name,Hidden)!;return method.Invoke(owner,method.GetParameters().Select((p,i)=>i<args.Length?args[i]:p.DefaultValue).ToArray());}
 static Task Layout()=>Dispatcher.CurrentDispatcher.InvokeAsync(()=>{},DispatcherPriority.ContextIdle).Task;
 static async Task Until(Func<bool> condition){long limit=Environment.TickCount64+2200;while(!condition()&&Environment.TickCount64<limit)await Task.Delay(10);if(!condition())throw new InvalidOperationException("Native drop route did not settle");}
 static IEnumerable<DependencyObject> Walk(DependencyObject item){yield return item;foreach(var child in LogicalTreeHelper.GetChildren(item).OfType<DependencyObject>())foreach(var next in Walk(child))yield return next;}
 static DragEventArgs Drag(IDataObject data,DependencyObject source,RoutedEvent routedEvent)
 {
  var ctor=typeof(DragEventArgs).GetConstructors(Hidden).Single(constructor=>constructor.GetParameters().Any(parameter=>parameter.ParameterType==typeof(IDataObject)));
  var args=(DragEventArgs)ctor.Invoke(ctor.GetParameters().Select(parameter=>parameter.ParameterType==typeof(IDataObject)?data:parameter.ParameterType==typeof(DragDropKeyStates)?DragDropKeyStates.LeftMouseButton:parameter.ParameterType==typeof(DragDropEffects)?DragDropEffects.Copy:parameter.ParameterType==typeof(DependencyObject)?source:parameter.ParameterType==typeof(Point)?new Point(10,10):Activator.CreateInstance(parameter.ParameterType)).ToArray());args.RoutedEvent=routedEvent;return args;
 }
 internal static async Task Run(RegisteredPanelWindow panel,App app,Action<string,bool> check)
 {
  string folder=Directory.CreateTempSubdirectory("BrimDeckRootShelf-").FullName;string path=Path.Combine(folder,"original-drop.txt");File.WriteAllText(path,"fixture");
  var data=new DataObject(DataFormats.FileDrop,new[]{path});var shell=Field(panel,"_shell")!;var hover=(FrameworkElement)shell.GetType().GetProperty("HoverZone",Hidden)!.GetValue(shell)!;
  panel.OpenFromHotkey("brimdeck.usage.page");panel.UpdateLayout();await Layout();
  string Last()=>JsonSerializer.Serialize(app.Settings.ContributionLayout[nameof(DeckSettings.LastPage)]);
  string remembered=Last();
  hover.RaiseEvent(Drag(data,hover,DragDrop.PreviewDragEnterEvent));panel.UpdateLayout();await Layout();
  check("native drag temporarily selects the accepting package page without overwriting LastPage",panel.Expanded&&(string?)Field(panel,"_page")=="brimdeck.shelf.page"&&Last()==remembered);
  var page=((Dictionary<string,FrameworkElement>)Field(panel,"_viewElements")!)["brimdeck.shelf.page"];
  hover.RaiseEvent(Drag(data,hover,DragDrop.PreviewDragOverEvent));
  check("repeated drag-over retains the first arrival state and original page",Field(panel,"_dropPrevious") as string=="brimdeck.usage.page"&&(bool)Field(panel,"_dropWasExpanded")!&&page is IDesktopPageInteraction interaction&&interaction.Holds(false));
  hover.RaiseEvent(Drag(data,hover,DragDrop.PreviewDragLeaveEvent));await Until(()=>Field(panel,"_dropTarget") is null);await Layout();
  check("cancelled native drag restores the prior expanded page and LastPage",panel.Expanded&&(string?)Field(panel,"_page")=="brimdeck.usage.page"&&Last()==remembered);
  panel.SetExpanded(false);await Layout();hover.RaiseEvent(Drag(data,hover,DragDrop.PreviewDragEnterEvent));panel.UpdateLayout();await Layout();
  check("collapsed native drag opens the accepting page while keeping LastPage",panel.Expanded&&!(bool)Field(panel,"_dropWasExpanded")!&&Last()==remembered);
  var workspace=app.Plugins!.GetPackageProvider<IShelfDesktop>("brimdeck.shelf")!.Workspace!;
  var category=new ShelfCategory{Name="Native target category"};workspace.Data.FileCategories.Add(category);workspace.Edited();await Layout();
  page=((Dictionary<string,FrameworkElement>)Field(panel,"_viewElements")!)["brimdeck.shelf.page"];
  var tabs=((IEnumerable)Field(page,"_shelfTabs")!).Cast<object>();var entry=tabs.Single(tab=>(Guid?)tab.GetType().GetField("Item2")!.GetValue(tab)==category.Id&&(ShelfSide)tab.GetType().GetField("Item3")!.GetValue(tab)! == ShelfSide.Files);
  var target=(Border)entry.GetType().GetField("Item1")!.GetValue(entry)!;
  target.RaiseEvent(Drag(data,target,DragDrop.PreviewDropEvent));await Layout();
  check("native root drop preserves the package category hit and clears its temporary route",workspace.Data.Files.Any(file=>file.Path==path&&file.Categories.Contains(category.Id))&&Field(panel,"_dropTarget") is null&&Last()==remembered);
  check("shelf native typing declares its own keyboard lifecycle",((IDesktopPageInteraction)page).ManagesKeyboard);
  var navigation=(IDesktopPageNavigation)page;string name=navigation.NavigationName;
  var toolbar=(Panel)shell.GetType().GetProperty("ToolbarHost",Hidden)!.GetValue(shell)!;
  var button=Walk(toolbar).OfType<Button>().Single(value=>AutomationProperties.GetAutomationId(value)=="panel.page.brimdeck.shelf.page");button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));await Layout();
  check("actual same-page navigation flips the original sidebar instead of closing the shell",panel.Expanded&&name!=navigation.NavigationName);
  var keyboard=Field(panel,"_keyboard")!;Call(keyboard,"Release",false);
  Call(page,"ShelfSearch_Click",page,new RoutedEventArgs());await Layout();
  ((TextBox)Field(page,"_searchBox")!).RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left){RoutedEvent=UIElement.PreviewMouseLeftButtonDownEvent});await Layout();
  check("normal shelf typing does not acquire a hotkey keyboard lease",!panel.KeyboardHeld&&Field(page,"_searchBox") is TextBox{IsKeyboardFocusWithin:true});
  ((IDesktopPageInteraction)page).Escape();await Layout();
  Call(keyboard,"Take");Call(page,"ShelfSearch_Click",page,new RoutedEventArgs());await Layout();((IDesktopPageInteraction)page).Escape();await Layout();
  check("ending shelf search preserves an existing hotkey keyboard lease",panel.KeyboardHeld&&Keyboard.FocusedElement is Button);
  panel.SetExpanded(false);await Layout();check("closing the real shell releases its hotkey keyboard lease",!panel.KeyboardHeld);
  Directory.Delete(folder,true);
 }
}
