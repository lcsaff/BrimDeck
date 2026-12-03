using System.Collections;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;

internal static class MusicIdleDemandChecks
{
    internal static int Run(string host, string output)
    {
        const BindingFlags hidden=BindingFlags.Instance|BindingFlags.NonPublic;
        Directory.CreateDirectory(output);
        var temporary=Directory.CreateTempSubdirectory("BrimDeck-music-idle-");
        try
        {
            string data=Directory.CreateDirectory(Path.Combine(temporary.FullName,"data")).FullName;
            File.Copy(Path.Combine(Environment.CurrentDirectory,"docs/plans/official-plugins/fixtures/performance.json"),Path.Combine(data,"settings.json"));
            var app=new App(data,AppContext.BaseDirectory,Guid.NewGuid().ToString("N"));
            app.InitializeComponent();
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(50));
            using var stop=timeout.Token.Register(()=>app.Dispatcher.InvokeAsync(()=>app.Shutdown(1)));
            app.Dispatcher.InvokeAsync(async()=>
            {
                try
                {
                    while(app.MainWindow is not RegisteredPanelWindow {IsLoaded:true})await Task.Delay(30,timeout.Token);
                    await Task.Delay(15000,timeout.Token);
                    var panel=(RegisteredPanelWindow)app.MainWindow;
                    var music=app.Plugins!.GetProvider<IMusicDesktop>()!;
                    var type=music.GetType();
                    var shown=(IEnumerable<DeckSettings>)typeof(App).GetProperty("ShownSettings",hidden)!.GetValue(app)!;
                    object Settings(DeckSettings value)=>new {value.Style,value.MusicPage,value.NotchMusic,value.CapsuleMusic,
                        value.NotchEqualizer,value.CapsuleEqualizer,value.MusicTrackNotice,value.MusicIndicatorProgress,
                        value.MediaWanted,value.IndicatorMayShow,value.Maximized,value.Borderless,value.Exclusive,value.Occupied};
                    void Record(string phase,bool expected)
                    {
                    var snapshot=new {Host=Path.GetFullPath(host),ExpectedMonitoring=expected,panel.Expanded,panel.RenderStyle,music.Monitoring,
                        TrackDemand=type.GetProperty("NeedsTrackNotices",hidden)!.GetValue(music),
                        Visible=((IEnumerable)type.GetField("_visible",hidden)!.GetValue(music)!).Cast<object>().Select(item=>item.ToString()).ToArray(),
                        Root=Settings(app.Settings),Shown=shown.Select(Settings).ToArray(),
                        CompactLayout=app.Settings.ContributionLayout["Views"]?["brimdeck.music.compact"]?.DeepClone(),
                        EqualizerLayout=app.Settings.ContributionLayout["Views"]?["brimdeck.music.equalizer"]?.DeepClone(),
                        PackageErrors=app.PackageErrors};
                    string json=JsonSerializer.Serialize(snapshot,new JsonSerializerOptions {WriteIndented=true});
                    File.WriteAllText(Path.Combine(output,phase+".json"),json);
                    if(panel.Expanded)throw new InvalidOperationException("Idle demand fixture unexpectedly expanded.");
                    if(music.Monitoring!=expected)throw new InvalidOperationException(phase+": original media demand was not respected. "+json);
                    if(app.PackageErrors.Count!=0)throw new InvalidOperationException("Package discovery errors in media demand fixture.");
                    Console.WriteLine($"PASS {phase}: MediaWanted={app.Settings.MediaWanted}, Monitoring={music.Monitoring}");
                    }
                    var original=app.Settings.Copy();
                    if(!original.MediaWanted)throw new InvalidOperationException("The unchanged performance fixture must retain its indicator-rule media demand.");
                    Record("indicator-rules-request-media",true);
                    var quiet=original.Copy();
                    quiet.Maximized=quiet.Borderless=quiet.Exclusive=quiet.Occupied=WindowBehavior.Normal;
                    quiet.FullscreenRules=[];
                    if(quiet.MediaWanted)throw new InvalidOperationException("The all-presentations-off variant unexpectedly wants media.");
                    app.UpdateSettings(quiet);
                    for(int i=0;i<40&&music.Monitoring;i++)await Task.Delay(50,timeout.Token);
                    Record("all-presentations-off-release-media",false);
                    app.UpdateSettings(original);
                    for(int i=0;i<40&&!music.Monitoring;i++)await Task.Delay(50,timeout.Token);
                    Record("restored-indicator-rules-resume-media",true);
                    app.ExitApplication();
                }
                catch(Exception error){Console.Error.WriteLine(error);app.Shutdown(1);}
            },DispatcherPriority.ApplicationIdle);
            return app.Run();
        }
        finally { Directory.Delete(temporary.FullName,true); }
    }
}
