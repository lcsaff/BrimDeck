using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using BrimDeck;
using BrimDeck.DesktopContracts;
internal static class NativeWheelChecks
{
    private const BindingFlags Fields=BindingFlags.Instance|BindingFlags.NonPublic;
    internal static int Run()
    {
        var temporary=Directory.CreateTempSubdirectory("BrimDeck-wheel-");
        var app=new App(Path.Combine(temporary.FullName,"data"),Path.Combine(temporary.FullName,"install"),Guid.NewGuid().ToString("N")){Offline=true};
        app.InitializeComponent();
        app.Dispatcher.InvokeAsync(async()=>
        {
            try
            {
                while(app.MainWindow is not RegisteredPanelWindow{IsLoaded:true})await Task.Delay(20);
                var panel=(RegisteredPanelWindow)app.MainWindow;
                app.Settings.Animations=false;
                panel.SetExpanded(true);
                panel.UpdateLayout();
                var view=new WheelView();
                typeof(RegisteredPanelWindow).GetField("_page",Fields)!.SetValue(panel,"fixture.wheel");
                var views=(Dictionary<string,FrameworkElement>)typeof(RegisteredPanelWindow).GetField("_viewElements",Fields)!.GetValue(panel)!;
                views["fixture.wheel"]=view;
                var handle=new WindowInteropHelper(panel).Handle;
                var area=(Rect)typeof(RegisteredPanelWindow).GetMethod("ScreenArea",Fields)!.Invoke(panel,null)!;
                long point=(ushort)(short)(area.Left+area.Width/2) | ((long)(ushort)(short)(area.Top+area.Height/2)<<16);
                void Packet(int delta,bool horizontal)=>SendMessage(handle,horizontal?0x020E:0x020A,new IntPtr((long)(ushort)(short)delta<<16),new IntPtr(point));
                Packet(-120,true);
                Check(view.Packets.SequenceEqual(new[]{(-120,true)}),"native horizontal wheel keeps its signed delta and reaches the active contribution");
                SendMessage(handle,0x020E,new IntPtr((long)(ushort)(short)120<<16),new IntPtr(unchecked((int)0x80008000)));
                Check(view.Packets.Count==1,"wheel packets outside the island do not run a page gesture");
                Packet(30,false);
                Check(view.Packets.Last()==(30,false),"vertical wheel notifies the contribution without consuming normal scrolling");
                typeof(RegisteredPanelWindow).GetField("_settingsPreview",Fields)!.SetValue(panel,true);
                Packet(120,true);
                Check(view.Packets.Count==2,"settings previews never run page gestures");
                typeof(RegisteredPanelWindow).GetField("_settingsPreview",Fields)!.SetValue(panel,false);
                panel.ContextMenu!.IsOpen=true;Packet(120,true);
                Check(view.Packets.Count==2,"an open panel menu owns wheel input");
                panel.ContextMenu.IsOpen=false;
                panel.SetExpanded(false);Packet(120,true);
                Check(view.Packets.Count==2,"a collapsed shell does not dispatch page gestures");
                app.ExitApplication();
            }
            catch(Exception error){Console.Error.WriteLine(error);app.Shutdown(1);}
        },DispatcherPriority.ApplicationIdle);
        int exit=app.Run();temporary.Delete(true);return exit;
    }
    private static void Check(bool value,string label){if(!value)throw new Exception(label);Console.WriteLine("PASS "+label);}
    private sealed class WheelView:Grid,IDesktopNativeWheel
    {
        internal List<(int,bool)> Packets=[];
        public bool Wheel(int delta,bool horizontal){Packets.Add((delta,horizontal));return horizontal;}
    }
    [DllImport("user32.dll")]private static extern IntPtr SendMessage(IntPtr handle,int message,IntPtr wParam,IntPtr lParam);
}
