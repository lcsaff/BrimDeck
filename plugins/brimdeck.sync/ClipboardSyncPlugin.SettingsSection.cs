using BrimDeck.DesktopContracts;
namespace BrimDeck.Sync;
public sealed partial class ClipboardSyncPlugin:IDesktopSettingsNavigationSection, IDesktopSettingsSearch
{
    public IReadOnlyList<DesktopSettingsSearchItem> SettingsSearchItems(string contributionId) => contributionId == "brimdeck.sync.settings" ?
        [
            new(contributionId, "本机名称", "This device's name", "sync.deviceName", "重命名 rename"),
            new(contributionId, "局域网", "Local network", "sync.Lan", "配对 pair LAN"),
            new(contributionId, "微信输入法", "WeType", "sync.WeType", "关联设备 link device"),
            new(contributionId, "豆包输入法", "Doubao IME", "sync.Doubao", "登录 sign in")
        ] : [];

 public DesktopSettingsNavigationSection? SettingsNavigationSection(string contributionId)=>new("brimdeck.shelf","中转站","Shelf");
}
