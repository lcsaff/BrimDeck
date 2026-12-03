using System.Text.Json;
using System.Text.Json.Nodes;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;
namespace BrimDeck.Music;

public sealed partial class MusicPlugin : IDesktopSettingsReset
{
    public bool CanResetSettings(string contributionId,string group) => contributionId == SettingsId && group is "style" or "players" or "gestures";
    public void ResetSettings(string contributionId,string group,string? profileId,PanelPalette currentPalette)
    {
        if(!CanResetSettings(contributionId,group) || _disposed) return;
        string[] fields=group switch
        {
            "style"=>[nameof(DeckSettings.EqualizerAlways),nameof(DeckSettings.EqualizerBars),nameof(DeckSettings.EqualizerMode),nameof(DeckSettings.EqualizerColor),nameof(DeckSettings.EqualizerCustomColor),
                nameof(DeckSettings.MusicText),nameof(DeckSettings.MusicEqualizerBars),nameof(DeckSettings.MusicTrackNotice),nameof(DeckSettings.MusicTrackNoticeInPart),nameof(DeckSettings.MusicPausedHide),
                nameof(DeckSettings.MusicInstrumentalTitle),nameof(DeckSettings.MusicLyricAutoWidth),nameof(DeckSettings.MusicTitleAutoWidth),nameof(DeckSettings.MusicCompactCover),nameof(DeckSettings.MusicPageCover),
                nameof(DeckSettings.LyricsEnabled),nameof(DeckSettings.MusicSimulatedKaraoke),nameof(DeckSettings.MusicLyricsLayout),nameof(DeckSettings.MusicLyricsAlign),nameof(DeckSettings.MusicLyricColor),nameof(DeckSettings.MusicLyricCustomColor)],
            "players"=>[nameof(DeckSettings.NeteaseFullControlEntry),nameof(DeckSettings.NeteaseAutoFullControl),nameof(DeckSettings.AppleMusicFullControl)],
            _=>[nameof(DeckSettings.MusicDragLeft),nameof(DeckSettings.MusicDragRight),nameof(DeckSettings.MusicDragUp),nameof(DeckSettings.MusicDragDown),nameof(DeckSettings.MusicSwipeLeft),nameof(DeckSettings.MusicSwipeRight)]
        };
        string? scope=group=="players"?null:profileId;
        var data=_context.ReadSettings(scope)?.AsObject()??new JsonObject();
        var defaults=JsonSerializer.SerializeToNode(new DeckSettings())!.AsObject();
        foreach(string field in fields) data[field]=defaults[field]?.DeepClone();
        _context.WriteSettings(scope,data);
    }
}
