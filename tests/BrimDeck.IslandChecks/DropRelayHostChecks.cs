using System.Collections;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Native;

internal static class DropRelayHostChecks
{
    private const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
    internal static async Task Run(RegisteredPanelWindow panel,App app,Action<string,bool> check)
    {
        // Exercise the original OLE relay with an owned in-process helper fixture. This
        // does not start an elevated process or inject shell/mouse input.
        check("external file acceptance follows the installed page capability",(bool)panel.GetType().GetProperty("TakesExternalFiles",Hidden)!.GetValue(panel)!);
        using var helper=(DropHelper)Activator.CreateInstance(typeof(DropHelper),Hidden,null,[Dispatcher.CurrentDispatcher],null)!;
        var helperProperty=typeof(App).GetProperty("DropHelper",Hidden)!;
        helperProperty.SetValue(app,helper);
        var folder=Directory.CreateTempSubdirectory("BrimDeck-relay-drop-");
        try
        {
            string path=Path.Combine(folder.FullName,"relayed.txt");File.WriteAllText(path,"owned OLE relay fixture");
            panel.SetExpanded(false);panel.UpdateLayout();await Idle();
            var shell=panel.GetType().GetField("_shell",Hidden)!.GetValue(panel)!;
            var hover=(FrameworkElement)shell.GetType().GetProperty("HoverZone",Hidden)!.GetValue(shell)!;
            var point=hover.PointToScreen(new Point(hover.ActualWidth/2,hover.ActualHeight/2));
            string x=((int)Math.Round(point.X)).ToString(),y=((int)Math.Round(point.Y)).ToString();
            string Last()=>JsonSerializer.Serialize(app.Settings.ContributionLayout[nameof(DeckSettings.LastPage)]);
            string remembered=Last();
            panel.HelperDrag(["enter","1",x,y,path]);panel.UpdateLayout();await Idle();
            check("authenticated-helper drag messages reach the actual WPF accepting page without changing LastPage",panel.Expanded&&Field(panel,"_dropPage") as string=="brimdeck.shelf.page"&&Last()==remembered);
            panel.HelperDrag(["leave"]);await Task.Delay(230);await Idle();
            check("relayed leave withdraws the transient drop route",Field(panel,"_dropTarget") is null);
            panel.SetExpanded(false);panel.UpdateLayout();await Idle();
        }
        finally{helperProperty.SetValue(app,null);folder.Delete(true);}
    }
    private static object? Field(object value,string field)=>value.GetType().GetField(field,Hidden)!.GetValue(value);
    private static Task Idle()=>Dispatcher.CurrentDispatcher.InvokeAsync(()=>{},DispatcherPriority.ContextIdle).Task;
}
