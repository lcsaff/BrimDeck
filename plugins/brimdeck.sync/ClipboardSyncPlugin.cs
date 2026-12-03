using BrimDeck.Core;
using BrimDeck.Core.ClipboardSync;
using BrimDeck.DesktopContracts;
using BrimDeck.PluginContracts;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;

namespace BrimDeck.Sync;

public sealed partial class ClipboardSyncPlugin : IOfficialPlugin, IPluginImportNotes, IDesktopBinding, IClipboardSyncDesktop, IDesktopFileShare, IDesktopViewFactory, IDisposable
{
    private IPluginContext? _context;
    private ClipboardSyncEnvironment? _environment;
    private ClipboardSyncService? _sessions;
    private CancellationTokenSource? _lifetime;
    public IClipboardSyncSessions? Sessions => _sessions;
    string IDesktopFileShare.Label => Loc.T("通过微信输入法发送", "Send with WeType");
    bool IDesktopFileShare.Available => _sessions?.Connected(false) == true;
    bool IDesktopFileShare.HasOpenShare=>_sessions?.HasOpenShare==true;
    string? IDesktopFileShare.ReceiveLabel=>_sessions?.Connected(false)==true?Loc.T("接收微信输入法文件","Receive files from WeType"):null;
    void IDesktopFileShare.ReceiveFiles(Window? owner)=>_sessions?.OpenFileInbox();
    void IDesktopFileShare.Share(Window? owner, IReadOnlyList<string> paths) => _sessions?.ShareFiles(owner, paths);
    public IEnumerable<ImportNote> AfterImport(BackupPackage package, DeckSettings settings)
    {
        if (_sessions is not { } sessions) yield break;
        var sync = new List<string>();
        if (settings.WeTypeClipboardSync && !sessions.Connected(false)) sync.Add(Loc.T("微信输入法", "WeType"));
        if (settings.DoubaoClipboardSync && !sessions.Connected(true)) sync.Add(Loc.T("豆包输入法", "Doubao IME"));
        if (settings.LanClipboardSync && sessions.LanPeer is null) sync.Add(Loc.T("局域网", "Local network"));
        if (sync.Count > 0) yield return new(Loc.T("剪贴板同步需要在“剪贴板同步”中重新连接：", "Connect the clipboard sync again in Clipboard sync:"), sync);
    }

    public void Attach(IDesktopPlatform desktop)
    {
        var shelf = desktop.Provider<IShelfDesktop>()?.Workspace ?? throw new InvalidOperationException("Clipboard workspace unavailable.");
        Bind(new(desktop.DataDirectory, desktop.Dispatcher, () => desktop.Settings, shelf, () => shelf.ClipboardSequence, desktop.Dialogs));
    }

    void IDesktopBinding.Changed(DesktopChange change)
    {
        if (change == DesktopChange.Settings) _sessions?.Apply();
    }

    public void Activate(IPluginContext context)
    {
        _context = context;
        _lifetime = CancellationTokenSource.CreateLinkedTokenSource(context.Lifetime);
        context.Register(new("brimdeck.sync.settings", ContributionKind.Settings, "剪贴板同步", "Clipboard sync"));
        context.Register(new("brimdeck.sync.transport", ContributionKind.Background, "跨设备同步", "Cross-device sync"));
    }

    public IClipboardSyncSessions Bind(ClipboardSyncEnvironment environment)
    {
        if (_lifetime is null) throw new InvalidOperationException("Activate the sync plugin before binding its workspace.");
        _environment = environment;
        _sessions ??= new ClipboardSyncService(environment, _lifetime.Token, _context!.Track);
        _sessions.Apply();
        return _sessions;
    }

    public FrameworkElement? CreateView(string contributionId, DesktopViewRequest request)
    {
        if (contributionId != "brimdeck.sync.settings" || _context == null || _environment == null || _sessions == null) return null;
        return new SyncSettingsView(request, _context, _environment, _sessions);
    }

    public void Dispose()
    {
        _lifetime?.Cancel();
        _sessions?.Dispose();
        _lifetime?.Dispose();
        _context = null; _lifetime = null; _environment = null; _sessions = null;
    }
}
