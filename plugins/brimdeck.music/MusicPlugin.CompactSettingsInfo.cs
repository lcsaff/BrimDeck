using BrimDeck.Core;
using BrimDeck.DesktopContracts;
namespace BrimDeck.Music;
public sealed partial class MusicPlugin : IDesktopCompactSettings, IDesktopSettingsNavigationSection
{
    public DesktopSettingsNavigationSection? SettingsNavigationSection(string contributionId)
        => new("brimdeck.music", "音乐", "Music");
    public string? Help(string contributionId)=>contributionId==Compact
        ?Loc.T("拖动只改变歌名或歌词的位置。封面始终在最左侧。","Dragging moves only the title or lyric. The cover stays at the left."):null;
}
