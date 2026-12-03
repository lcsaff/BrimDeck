using System.Reflection;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;
using BrimDeck.Music;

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

    public class DemandPlatform : DispatchProxy
    {
        internal DeckSettings[] Shown=[];
        protected override object? Invoke(MethodInfo? method, object?[]? arguments) => method?.Name switch
        {
            "get_VisibleSettings" => Shown,
            _ => throw new InvalidOperationException("Unexpected desktop access: " + method?.Name)
        };
    }
}
