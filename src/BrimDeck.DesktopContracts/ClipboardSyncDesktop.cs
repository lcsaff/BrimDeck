using BrimDeck.Core;
using BrimDeck.Core.ClipboardSync;
using System.Windows;
using System.Windows.Threading;

namespace BrimDeck.DesktopContracts;

public enum SyncLevel { Idle, Active, Attention }

public sealed record DialogColors(bool Dark, string Primary, string Secondary, string Tertiary, string Accent,
    string Surface, string Inset, string Positive, string Negative);

public interface IDesktopDialogServices
{
    DialogColors ApplyAppearance(Window window, SettingsTheme theme);
}

public sealed record ClipboardSyncEnvironment(string Directory, Dispatcher Dispatcher,
    Func<DeckSettings> Settings, IShelfWorkspace Shelf, Func<uint> ClipboardSequence, IDesktopDialogServices? Dialogs = null);

public interface IClipboardSyncDesktop
{
    IClipboardSyncSessions? Sessions { get; }
    IClipboardSyncSessions Bind(ClipboardSyncEnvironment environment);
}

public interface IClipboardSyncSessions
{
    string Folder { get; }
    LanClipboardPeer? LanPeer { get; }
    bool Connected(bool doubao);
    void SetLanPeer(LanClipboardPeer? peer);
    void Apply();
}
