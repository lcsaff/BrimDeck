using BrimDeck.Core;
using BrimDeck.DesktopContracts;
using BrimDeck.PluginContracts;
using Microsoft.Win32;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace BrimDeck.Transfer;

public sealed partial class ShelfPlugin : IOfficialPlugin, IDesktopSettingsValidator, ICompactVisibility, IDesktopBinding, IShelfDesktop,
    IDesktopViewFactory, IDesktopToolbarContent, IDesktopDropContribution, IDesktopSettingsPlacement, IDesktopSettingsPages, IDesktopSettingsSearch, IDisposable
{
    private const string SettingsId = "brimdeck.shelf.settings";

    IReadOnlyList<DesktopSettingsPlacement> IDesktopSettingsPlacement.SettingsPlacements(string contributionId) =>
        contributionId == SettingsId ? [new("settings.expanded", "expanded")] : [];

    IReadOnlyList<DesktopSettingsPage> IDesktopSettingsPages.SettingsPages(string contributionId) =>
        contributionId == SettingsId ?
        [
            new(SettingsId + ".layout", "页面布局", "Page layout", "layout", ["legacy:17"]),
            new(SettingsId + ".clipboard", "剪贴板", "Clipboard", "clipboard", ["legacy:13"]),
            new(SettingsId + ".transfer", "文件中转", "File transfer", "transfer", ["legacy:14"])
        ] : [];

    IReadOnlyList<DesktopSettingsSearchItem> IDesktopSettingsSearch.SettingsSearchItems(string contributionId) =>
        contributionId == SettingsId ?
        [
            new(SettingsId + ".clipboard", "记录剪贴板", "Record the clipboard", nameof(DeckSettings.ClipboardRecord)),
            new(SettingsId + ".clipboard", "退出后保留历史", "Keep history after exit", nameof(DeckSettings.ClipboardKeepHistory)),
            new(SettingsId + ".clipboard", "保存时长", "Keep for", nameof(DeckSettings.ClipboardKeepFor), "历史记录 clipboard history retention"),
            new(SettingsId + ".clipboard", "新建剪贴板分类", "New clipboard category", "shelf.clipboard.category"),
            new(SettingsId + ".transfer", "新建文件中转分类", "New file transfer category", "shelf.transfer.category")
        ] : [];

    void IDesktopSettingsValidator.Validate(BrimDeck.Core.DeckSettings settings)
    {
        settings.ClipboardWidth = double.IsFinite(settings.ClipboardWidth) ? Math.Clamp(settings.ClipboardWidth, DeckPages.MinWidth, DeckPages.MaxWidth) : ShelfSizes.Default.Width;
        settings.ClipboardHeight = double.IsFinite(settings.ClipboardHeight) ? Math.Clamp(settings.ClipboardHeight, DeckPages.MinHeight, DeckPages.MaxHeight) : ShelfSizes.Default.Height;
        if (!Enum.IsDefined(settings.TransferDragOut)) settings.TransferDragOut = TransferDragOut.Copy;
        if (!Enum.IsDefined(settings.ShelfShown)) settings.ShelfShown = ShelfShown.Both;
        if (!Enum.IsDefined(settings.ShelfArrangement)) settings.ShelfArrangement = ShelfArrangement.Split;
        if (!Enum.IsDefined(settings.ShelfClipView)) settings.ShelfClipView = ClipView.Single;
        if (!Enum.IsDefined(settings.ShelfFileView)) settings.ShelfFileView = FileView.Two;
        settings.ShelfFileShare = ShelfColumnPreference.Clamp(Math.Round(settings.ShelfFileShare, 1), settings.ShelfFileView);
        if (!Enum.IsDefined(settings.ClipboardKeepFor)) settings.ClipboardKeepFor = HistoryLength.Month;
        settings.ClipboardExcluded = ClipboardExclusions.Normalize(settings.ClipboardExcluded);
    }

    public bool IsVisible(string contributionId, BrimDeck.Core.DeckSettings settings, BrimDeck.Core.CompactStyle style) =>
        settings.ShowsTransfer(style);

    private IPluginContext? _context;
    private ShelfService? _workspace;
    private ShelfEnvironment? _environment;
    private Func<string?, DeckSettings>? _profileSettings;
    private Action _openPageSettings=()=>{};
    public IShelfWorkspace? Workspace => _workspace;
    public void Attach(IDesktopPlatform desktop)
    {
        _profileSettings = desktop.Profile;
        _openPageSettings=()=>desktop.OpenSettings(SettingsId+".clipboard",null);
        DeckSettings Settings()
        {
            var current = desktop.Settings;
            if (current.ClipboardPage || !desktop.VisibleSettings.Any(settings => settings.ClipboardPage)) return current;
            var enabled = current.Copy(); enabled.ClipboardPage = true;
            return enabled;
        }
        Bind(new(desktop.DataDirectory, desktop.Dispatcher, Settings, () => new ShelfPlatform(desktop.Dispatcher, desktop.OpenPasteTarget()), () => desktop.Exiting, desktop.Resuming)
        { IdentifyProcess = desktop.IdentifyProcess, FileShare = desktop.Provider<IDesktopFileShare> });
    }

    void IDesktopBinding.Changed(DesktopChange change)
    {
        if (change != DesktopChange.Packages && _environment is { } environment) _workspace?.Apply(environment.Settings());
    }

    public void Activate(IPluginContext context)
    {
        _context = context;
        context.Register(new("brimdeck.shelf.page", ContributionKind.Page, "剪贴板与文件中转", "Clipboard and transfer"));
        context.Register(new("brimdeck.shelf.compact", ContributionKind.Compact, "文件中转", "File transfer"));
        context.Register(new(SettingsId, ContributionKind.Settings, "剪贴板与文件中转", "Clipboard and transfer"));
        context.Register(new("brimdeck.shelf.storage", ContributionKind.Background, "本机剪贴板记录", "Local clipboard history"));
    }

    public IShelfWorkspace Bind(ShelfEnvironment environment)
    {
        _environment = environment;
        _workspace ??= new ShelfService(environment);
        _workspace.Apply(environment.Settings());
        return _workspace;
    }

    public FrameworkElement? CreateView(string contributionId, DesktopViewRequest request)
    {
        if (_workspace is not { } shelf || _environment is not { } environment || _context is not { } context) return null;
        if (contributionId == SettingsId)
        {
            return new ShelfSettingsView(request, context, shelf,
                () => _profileSettings?.Invoke(request.ProfileId) ?? environment.Settings(), environment.IdentifyProcess);
        }

        if (contributionId == "brimdeck.shelf.compact")return new ShelfCompactBadge(shelf,request);
        if (contributionId != "brimdeck.shelf.page") return null;
        if(request.Group.StartsWith("toolbar.",StringComparison.Ordinal))
            return request.RelatedView is ShelfPage page?request.Group switch{"toolbar.right"=>page.RightToolbar,"toolbar.overlay"=>page.OverlayToolbar,"toolbar.replacement"=>page.ReplacementToolbar,_=>null}:null;

        return new ShelfPage(request,shelf,environment,context,_openPageSettings,()=>_profileSettings?.Invoke(request.ProfileId)??environment.Settings());
    }
    public bool AcceptsExternalFiles(string contributionId,DeckSettings settings)=>contributionId=="brimdeck.shelf.page"&&settings.ClipboardPage&&settings.ShelfShown!=ShelfShown.Clipboard;
    public bool AcceptsDrop(string contributionId,IDataObject data,DeckSettings settings)=>AcceptsExternalFiles(contributionId,settings)&&DroppedFiles.May(data);
    public bool HasToolbarContent(string contributionId,string slot)=>contributionId=="brimdeck.shelf.page"&&slot is "right" or "overlay" or "replacement";

    public void Dispose()
    {
        Native.ShareSheet.Close();
        _workspace?.Dispose();
        _workspace = null; _environment = null; _context = null; _profileSettings = null;
    }
}
