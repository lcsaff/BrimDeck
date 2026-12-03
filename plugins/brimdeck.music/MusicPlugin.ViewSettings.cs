using System.Text.Json;
using System.Text.Json.Nodes;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;

namespace BrimDeck.Music;

public sealed partial class MusicPlugin
{
    private DeckSettings ViewSettings(DesktopViewRequest request)
    {
        var settings=(_desktop?.Profile(request.ProfileId)??_environment?.Settings()??new DeckSettings()).Copy();
        var offered=request.Options.Deserialize<DeckSettings>()??new();
        Overlay(settings.PluginGlobals,offered.PluginGlobals);
        Overlay(settings.PluginValues,offered.PluginValues);
        return settings;
        static void Overlay(JsonObject target,JsonObject source)
        {
            const string id="brimdeck.music";
            if(source[id] is not JsonObject changed)return;
            if(target[id] is not JsonObject bag)target[id]=bag=new JsonObject();
            foreach(var pair in changed)bag[pair.Key]=pair.Value?.DeepClone();
        }
    }
}
