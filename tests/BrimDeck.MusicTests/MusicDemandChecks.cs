using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;
using BrimDeck.Music;
using BrimDeck.PluginContracts;
using BrimDeck.PluginHost;

internal static partial class Program
{
    private static void DemandChecks()
    {
        const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        using var plugin = new MusicPlugin();
        var platform = DispatchProxy.Create<IDesktopPlatform, DemandPlatform>();
        var fixture = (DemandPlatform)(object)platform;
        typeof(MusicPlugin).GetField("_desktop", hidden)!.SetValue(plugin, platform);
        bool WantsCue() => (bool)typeof(MusicPlugin).GetProperty("NeedsTrackNotices", hidden)!.GetValue(plugin)!;
        void Check(bool value, string name) { if (!value) throw new Exception(name); Console.WriteLine("PASS " + name); }
        DeckSettings Idle() => new()
        {
            Style=CompactStyle.Notch, MusicPage=false, NotchMusic=false, CapsuleMusic=false,
            NotchEqualizer=false, CapsuleEqualizer=false, MusicTrackNotice=true, MusicIndicatorProgress=true,
            Maximized=WindowBehavior.Normal, Borderless=WindowBehavior.Normal, Exclusive=WindowBehavior.Normal,
            Occupied=WindowBehavior.Normal, FullscreenRules=[]
        };
        var idle=Idle(); fixture.Shown=[idle];
        Check(!idle.MediaWanted && !WantsCue(), "a track-change preference does not start media when no original media presentation is wanted");
        idle.MusicPage=true;
        Check(WantsCue(), "an enabled music page keeps the original track-change detection demand");
        idle.MusicPage=false; idle.NotchMusic=true;
        Check(WantsCue(), "visible collapsed music keeps track-change detection demand");
        idle.NotchMusic=false; idle.Style=CompactStyle.Line;
        Check(idle.MediaWanted && !WantsCue(), "indicator playback detection does not show a track cue on the line");
        idle.Style=CompactStyle.Notch; idle.Maximized=WindowBehavior.Line;
        Check(idle.MediaWanted && WantsCue(), "a rule that may show indicator progress retains the original media demand");
        idle=Idle(); var other=Idle(); other.MusicPage=true; fixture.Shown=[idle,other];
        Check(WantsCue(), "another visible display profile can own the media detection demand");
        other.MusicTrackNotice=false;
        Check(WantsCue(), "global media detection can serve a track cue on another visible display profile");
        other.MusicPage=false;
        Check(!WantsCue(), "all media presentations being disabled releases background track detection");
        other.MusicPage=true; idle.MusicTrackNotice=false;
        Check(!WantsCue(), "media demand alone does not enable disabled track notices");
        Console.WriteLine("9 music demand checks passed.");
    }

    private static async Task RetirementChecks(string folder)
    {
        const string id = "brimdeck.music";
        var settings = new DeckSettings { Style = CompactStyle.Notch, MusicPage = true, MusicTrackNotice = true };
        var platform = DispatchProxy.Create<IDesktopPlatform, DemandPlatform>();
        var fixture = (DemandPlatform)(object)platform;
        fixture.Shown = [settings];
        fixture.DataDirectory = folder;
        await using var host = new PluginRuntime(new Version(1, 4, 0), new Store(settings),
            attach: (_, plugin) => ((IDesktopBinding)plugin).Attach(platform));
        var manifest = JsonSerializer.Deserialize<PluginManifest>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "music.json")),
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        await host.LoadAsync([new(manifest, () => new MusicPlugin())]);

        var service = host.GetProvider<IMusicDesktop>(id + ".sessions")!;
        if (!service.Monitoring)
            throw new Exception("Track notices should start the monitor without a visible music view.");
        service.SetAudio(null, false, true, false);
        if (!service.Capturing)
            throw new Exception("The audio meter should be active before disabling music.");

        await host.SetEnabledAsync(id, false);
        var disabled = host.Plugins.Single();
        if (disabled.Status != PluginStatus.Disabled || disabled.Error != null || service.Monitoring || !service.AudioReleased.IsCompletedSuccessfully)
            throw new Exception($"Disabling music with background track notices should stop monitoring and release audio. {disabled.Status}: {disabled.Error}");
        Console.WriteLine("PASS disabling music with background track notices stops monitoring and releases audio");

        await host.SetEnabledAsync(id, true);
        var restarted = host.GetProvider<IMusicDesktop>(id + ".sessions");
        if (restarted is not { Monitoring: true } || ReferenceEquals(restarted, service))
            throw new Exception("Re-enabling music should start a fresh background monitor.");
        Console.WriteLine("PASS re-enabling music starts a fresh background monitor");
    }

    public class DemandPlatform : DispatchProxy
    {
        internal DeckSettings[] Shown=[];
        internal string DataDirectory = "";
        protected override object? Invoke(MethodInfo? method, object?[]? arguments) => method?.Name switch
        {
            "get_VisibleSettings" => Shown,
            "get_Settings" => Shown[0],
            "get_DataDirectory" => DataDirectory,
            "get_Dispatcher" => Dispatcher.CurrentDispatcher,
            "get_Offline" => false,
            "get_Exiting" => true,
            _ => throw new InvalidOperationException("Unexpected desktop access: " + method?.Name)
        };
    }
}
