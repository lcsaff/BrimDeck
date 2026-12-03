using System.IO;
using System.Windows;
using System.Windows.Threading;
using System.Windows.Media;
using BrimDeck;
using BrimDeck.DesktopContracts;

internal static class PromptLeaseChecks
{
    internal static int Run()
    {
        var temporary = Directory.CreateTempSubdirectory("BrimDeck-prompt-lease-");
        var app = new App(Path.Combine(temporary.FullName,"data"),Path.Combine(temporary.FullName,"install"),Guid.NewGuid().ToString("N")) { Offline=true };
        app.InitializeComponent();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var stop = timeout.Token.Register(()=>app.Dispatcher.InvokeAsync(()=>app.Shutdown(1)));
        app.Dispatcher.InvokeAsync(async () =>
        {
            try
            {
                while(app.MainWindow is not RegisteredPanelWindow { IsLoaded:true }) await Task.Delay(20,timeout.Token);
                var panel=(RegisteredPanelWindow)app.MainWindow;
                var owner=new object();
                FakeVisual? visual=null;
                int factories=0;
                DesktopPrompt Prompt(string key)=>new(key,"Fixture","Fixture body") { Duration=TimeSpan.FromMilliseconds(90),
                    Presentation=(surface,_)=>{ factories++;return visual=new FakeVisual(surface); } };
                panel.ShowPrompt(owner,Prompt("first"),default);
                Check(factories==1 && visual is {Shown:1},"a contributed visual replaces the generic prompt form");
                var first=visual!;
                first.Surface.SetLeaseHeld(true);
                await Task.Delay(150,timeout.Token);
                Check(first.Withdrawn==0,"a held visual survives its original duration");
                panel.ShowPrompt(owner,Prompt("second"),default);
                await Task.Delay(150,timeout.Token);
                Check(factories==1 && first.Shown==2 && first.Withdrawn==0,"a replacement for the same owner keeps its visual and hover hold");
                first.Surface.SetLeaseHeld(false);
                first.Surface.ExtendLease(TimeSpan.FromMilliseconds(180));
                await Task.Delay(100,timeout.Token);
                Check(first.Withdrawn==0,"the visual's minimum playback length extends the deadline");
                await Task.Delay(150,timeout.Token);
                Check(first.Withdrawn==1 && first.Disposed==1,"an unheld completed lease withdraws and releases exactly once");
                panel.ShowPrompt(owner,Prompt("third") with { Duration=TimeSpan.FromSeconds(3) },default);
                var next=visual!;
                Check(factories==2 && !ReferenceEquals(first.Surface,next.Surface),"a fresh lease receives a distinct surface identity");
                next.Surface.SetCovered(true);
                first.Surface.SetCovered(false);
                Check(Find((DependencyObject)panel.Content,"HoverZone") is { Visibility:Visibility.Hidden },
                    "a previous lease cannot uncover a newer visual");
                panel.HidePrompt(null);
                next.Surface.SetCovered(false);
                Check(next.Withdrawn==1 && next.Disposed==1,"explicit withdrawal releases the active visual");
                int lowFactories=0;
                var highOwner=new object();
                panel.ShowPrompt(highOwner,Prompt("high") with {Priority=5,Duration=TimeSpan.FromSeconds(3)},default);
                var high=visual!;
                var lowOwner=new object();
                var low=new DesktopPrompt("low","Low","Fixture") {Priority=-1,Presentation=(surface,_)=>{lowFactories++;return new FakeVisual(surface);}};
                panel.ShowPrompt(lowOwner,low,default);
                Check(lowFactories==0 && high.Withdrawn==0,"a lower-priority cue cannot replace an active notice or enter a queue");
                panel.WithdrawPrompt(highOwner,null);
                Check(lowFactories==0,"a rejected lower-priority cue is not replayed later");
                panel.ShowPrompt(lowOwner,low,default);
                Check(lowFactories==1,"a new lower-priority cue can start after the higher-priority lease ends");
                panel.HidePrompt(null);
                app.ExitApplication();
            }
            catch(Exception error){Console.Error.WriteLine(error);app.Shutdown(1);}
        },DispatcherPriority.ApplicationIdle);
        int exit=app.Run();
        temporary.Delete(true);
        return exit;
    }
    private static void Check(bool result,string label){if(!result)throw new InvalidOperationException(label);Console.WriteLine("PASS "+label);}
    private static FrameworkElement? Find(DependencyObject node,string name)
    {
        if(node is FrameworkElement {Name:var found} element && found==name)return element;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++)if(Find(VisualTreeHelper.GetChild(node,i),name) is {} child)return child;
        return null;
    }
    private sealed class FakeVisual(IDesktopPromptSurface surface):IDesktopPromptVisual
    {
        internal IDesktopPromptSurface Surface=>surface;
        internal int Shown,Withdrawn,Disposed;
        public void Show()=>Shown++;
        public void Withdraw(bool immediate)=>Withdrawn++;
        public void Dispose()=>Disposed++;
    }
}
