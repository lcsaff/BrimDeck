using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.Core.Notices;
using BrimDeck.Protocol;

namespace BrimDeck.DesktopContracts;

public enum DesktopChange { Settings, Displays, Packages, Resume }

public interface IPluginImportNotes
{
    IEnumerable<ImportNote> AfterImport(BackupPackage package, DeckSettings settings);
}

public interface ICompactVisibility
{
    bool IsVisible(string contributionId, DeckSettings settings, CompactStyle style);
}

public interface IDesktopSettingsValidator
{
    void Validate(DeckSettings settings);
}

public interface IDesktopBinding
{
    void Attach(IDesktopPlatform desktop);
    void Changed(DesktopChange change) { }
}

// A fresh facade is supplied for each successful activation. Cross-package lookups always
// resolve the currently active instance, including after an optional provider is reinstalled.
public interface IDesktopPlatform
{
    Dispatcher Dispatcher { get; }
    string DataDirectory { get; }
    bool Exiting { get; }
    bool Offline { get; }
    bool Resuming { get; }
    DeckSettings Settings { get; }
    IEnumerable<DeckSettings> VisibleSettings { get; }
    DeckSettings Profile(string? profile);
    void Save();
    IProviderSecrets Credentials { get; }
    T? Provider<T>() where T : class;
    IReadOnlyList<T> Providers<T>() where T : class => Provider<T>() is { } provider ? [provider] : [];
    void Present(DesktopPrompt prompt);
    void Withdraw(string? key);
    bool Open(string url);
    void Log(Exception error);
    IDisposable RegisterPipe(PipeRoutes routes, Func<NoticeMessage, CancellationToken, Task<NoticePipeReply>> handle);
    IDisposable RegisterPipe(IReadOnlyList<string> types, Func<NoticeMessage, CancellationToken, Task<NoticePipeReply>> handle)
        => RegisterPipe(new PipeRoutes(types), handle);
    (string Name, string Path) IdentifyProcess(int pid);
    IPasteTarget OpenPasteTarget();
    IDesktopDialogServices Dialogs { get; }
    IPanelControls Controls(string? profile);
    IPanelPalette Palette(string? profile);
    IPanelPresentation Presentation { get; }
    void OpenSettings(string route, string? control);
    void SaveProfile(string? profile, DeckSettings settings);
    void ApplyProfile(string? profile, DeckSettings settings) => SaveProfile(profile, settings);
    void ReloadPanelAppearance() { }
    void Reveal<T>(string? itemId = null) where T : class;
    void CollapsePanel(string? profileId) { }
    void ConfigureTextInput(System.Windows.Controls.TextBox box) { }
    void BeginTextInput(System.Windows.Controls.Control box) => box.Focus();
    void EndTextInput(System.Windows.FrameworkElement anchor) { }
    System.Windows.FrameworkElement IconPlate(string name, string? iconRef, double size, System.Windows.Media.Color color);
}
