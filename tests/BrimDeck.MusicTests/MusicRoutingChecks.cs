using System.Reflection;
using System.Collections;
using BrimDeck.Core;
using BrimDeck.Music;
using BrimDeck.DesktopContracts;
using MediaState=BrimDeck.Core.MediaState;
internal static partial class Program
{
    private static void RoutingChecks()
    {
        const BindingFlags members=BindingFlags.NonPublic|BindingFlags.Public|BindingFlags.Instance;
        var plugin=new MusicPlugin();var pluginType=typeof(MusicPlugin);
        var routeType=pluginType.GetNestedType("PlaybackSource",BindingFlags.NonPublic)!;
        object Route(MediaTrack track)=>Activator.CreateInstance(routeType,members,null,[track,null,new MediaAppOwner(null,"fixture","fixture"),null,null,null],null)!;
        MediaTrack? Playing(params MediaTrack[] tracks)
        {
            var array=Array.CreateInstance(routeType,tracks.Length);
            for(int i=0;i<tracks.Length;i++)array.SetValue(Route(tracks[i]),i);
            var selected=pluginType.GetMethod("Playing",members)!.Invoke(plugin,[array]);
            return selected is null?null:(MediaTrack)routeType.GetProperty("Track")!.GetValue(selected)!;
        }
        void Check(bool value,string name){if(!value)throw new Exception(name);Console.WriteLine("PASS "+name);}
        var song=new MediaTrack {Id="source-a",Source="A",Title="Fixture",State=MediaState.Playing};
        Check(Playing(song)?.State==MediaState.Playing,"a playing route keeps its actual state");
        Check(Playing(song with{State=MediaState.Stopped})?.State==MediaState.Paused,"a transient stop between songs is displayed as paused during the original grace");
        var stack=pluginType.GetField("_stack",members)!.GetValue(plugin)!;
        var entries=(IDictionary)stack.GetType().GetField("_entries",members)!.GetValue(stack)!;
        var entry=entries[song.Id]!;entry.GetType().GetField("StoppedAt",members)!.SetValue(entry,DateTimeOffset.UtcNow-TimeSpan.FromSeconds(4));
        Check(Playing(song with{State=MediaState.Stopped})?.State==MediaState.Stopped,"a sustained stop leaves the short track-change grace");
        var other=new MediaTrack {Id="source-b",Source="B",Title="Second",State=MediaState.Paused};
        Playing(song with{State=MediaState.Paused},other);
        pluginType.GetField("_selected",members)!.SetValue(plugin,song.Id);
        Check(Playing(song with{State=MediaState.Paused},other)?.Id==song.Id,"manual source selection is retained until newer playback starts");
        Check(Playing(song with{State=MediaState.Paused},other with{State=MediaState.Playing})?.Id==other.Id,"new playback takes over from an unpinned manual source");
        pluginType.GetField("_pinnedSource",members)!.SetValue(plugin,song.Id);
        pluginType.GetField("_pinnedSourceName",members)!.SetValue(plugin,song.Source);
        Check(Playing(song with{State=MediaState.Paused},other with{State=MediaState.Playing})?.Id==song.Id,"an explicitly pinned source wins over newer playback");
    }
}
