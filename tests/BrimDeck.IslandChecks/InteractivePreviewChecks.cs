using System.IO;
using System.Text.Json;
using System.Reflection;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BrimDeck;
using BrimDeck.Core;

internal static class InteractivePreviewChecks
{
    internal static int Run(string host,string output)
    {
        output=Path.GetFullPath(output);Directory.CreateDirectory(output);
        var temporary=Directory.CreateTempSubdirectory("BrimDeck-interactive-");
        try
        {
            string data=Directory.CreateDirectory(Path.Combine(temporary.FullName,"data")).FullName;
            File.Copy(Path.Combine(Environment.CurrentDirectory,"docs/plans/official-plugins/fixtures/performance.json"),Path.Combine(data,"settings.json"));
            var app=new App(data,AppContext.BaseDirectory,Guid.NewGuid().ToString("N")){Offline=true};
            app.InitializeComponent();
            app.Dispatcher.InvokeAsync(async()=>
            {
                try
                {
                    while(app.MainWindow is not RegisteredPanelWindow {IsLoaded:true})await Task.Delay(30);
                    var panel=(RegisteredPanelWindow)app.MainWindow;
                    var settings=app.Settings.Copy();
                    settings.Style=CompactStyle.Notch;settings.NotchClock=true;settings.CapsuleClock=true;
                    settings.MusicPage=settings.UsagePage=settings.MonitorPage=settings.ClipboardPage=true;
                    settings.DevicesPage=settings.WeatherPage=settings.NoticesPage=settings.AgendaPage=true;
                    settings.Maximized=settings.Borderless=settings.Exclusive=settings.Occupied=WindowBehavior.Normal;
                    settings.FullscreenRules=[];settings.ClickToExpand=false;settings.LineOpens=IndicatorOpens.Panel;
                    settings.ClipboardRecord=settings.LanClipboardSync=settings.WeTypeClipboardSync=settings.DoubaoClipboardSync=false;
                    app.UpdateSettings(settings);panel.SetExpanded(false);
                    app.ShowPluginSettings("legacy:1");
                    await Task.Delay(800);
                    var shell=(RegisteredPanelShell)typeof(RegisteredPanelWindow).GetField("_shell",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(panel)!;
                    var bitmap=new RenderTargetBitmap(Math.Max(1,(int)Math.Ceiling(shell.Stage.ActualWidth)),Math.Max(1,(int)Math.Ceiling(shell.Stage.ActualHeight)),96,96,PixelFormats.Pbgra32);
                    bitmap.Render(shell.Stage);
                    var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    using(var image=File.Create(Path.Combine(output,"initial-island-wpf.png")))encoder.Save(image);
                    string stop=Path.Combine(output,"stop-"+Guid.NewGuid().ToString("N"));
                    File.WriteAllText(Path.Combine(output,"ready.json"),JsonSerializer.Serialize(new {
                        Host=Path.GetFullPath(host),Pid=Environment.ProcessId,StopFile=stop,
                        DataDirectory=data,Offline=true,Caption="R12 isolated preview; visible notch clock and main settings",
                        ClockEnabled=app.Settings.NotchClock,Visible=panel.IsVisible
                    },new JsonSerializerOptions{WriteIndented=true}));
                    string? previous=null;
                    var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(150)};
                    timer.Tick+=(_,_)=>
                    {
                        if(File.Exists(stop)){timer.Stop();app.ExitApplication();return;}
                        var box=shell.Surface.TransformToAncestor(shell.Stage).TransformBounds(new Rect(shell.Surface.RenderSize));
                        var state=new {Visible=panel.IsVisible,panel.Expanded,RenderedStyle=panel.RenderStyle.ToString(),
                            ConfiguredStyle=app.Settings.Style.ToString(),WindowWidth=Math.Round(panel.ActualWidth,2),
                            WindowHeight=Math.Round(panel.ActualHeight,2),LeftButton=Mouse.LeftButton.ToString(),
                            SurfaceX=Math.Round(box.X,2),SurfaceY=Math.Round(box.Y,2),SurfaceWidth=Math.Round(box.Width,2),SurfaceHeight=Math.Round(box.Height,2),
                            WindowOpacity=panel.Opacity,StageOpacity=shell.Stage.Opacity,SurfaceOpacity=shell.Surface.Opacity,
                            PointerOver=panel.IsMouseOver,Page=panel.SelectedPageId};
                        string text=JsonSerializer.Serialize(state);
                        if(text==previous)return;previous=text;
                        File.AppendAllText(Path.Combine(output,"window-state.jsonl"),JsonSerializer.Serialize(new {Utc=DateTime.UtcNow,State=state})+Environment.NewLine);
                    };
                    app.Exit+=(_,_)=>timer.Stop();timer.Start();
                    Console.WriteLine("Interactive preview ready; control file: "+stop);
                }
                catch(Exception error){Console.Error.WriteLine(error);app.Shutdown(1);}
            },DispatcherPriority.ApplicationIdle);
            return app.Run();
        }
        finally {Directory.Delete(temporary.FullName,true);}
    }
}
