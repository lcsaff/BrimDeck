using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.Core.Notices;
using BrimDeck.DesktopContracts;
using BrimDeck.Native;
using BrimDeck.PluginContracts;
using BrimDeck.Protocol;

namespace BrimDeck;

public partial class App
{
    internal bool Offline { get; set; }

    private sealed class DesktopPlatform(App app, IPluginContext context, bool resuming) : IDesktopPlatform
    {
        public Dispatcher Dispatcher => app.Dispatcher;
        public string DataDirectory => app.Store.DirectoryPath;
        public bool Resuming => resuming;
        public bool Exiting => app.Exiting || context.Lifetime.IsCancellationRequested;
        public bool Offline => app.Offline;
        public DeckSettings Settings => app.Settings;
        public IEnumerable<DeckSettings> VisibleSettings => app.ShownSettings;
        public DeckSettings Profile(string? profile) => app.SettingsFor(Guid.TryParse(profile, out var id) ? id : null);
        public IProviderSecrets Credentials { get; } = new PackageCredentials(app, context);
        public void Save() { if (!Exiting) { app._profileSettings.Clear(); app.QueueSave(); } }
        public T? Provider<T>() where T : class => !Exiting ? app.Plugins?.GetProvider<T>() : null;
        public IReadOnlyList<T> Providers<T>() where T : class => !Exiting ? app.Plugins?.GetProviders<T>() ?? [] : [];
        public void Present(DesktopPrompt prompt)
        {
            if (!Exiting) app.PresentShellPrompt(this, prompt, context.Lifetime);
        }
        public void Withdraw(string? key) => app.WithdrawShellPrompt(this, key);
        public bool Open(string url) => !Exiting && ShellLaunch.Start(url, "", "");
        public void Log(Exception error) => app.LogDesktopFailure(error);
        public IDisposable RegisterPipe(PipeRoutes routes, Func<NoticeMessage, CancellationToken, Task<NoticePipeReply>> handle)
            => app._noticePipe.Register(routes, handle);
        public (string Name, string Path) IdentifyProcess(int pid) => AppIdentity.NameAndPath(pid);
        public IPasteTarget OpenPasteTarget() => new DesktopPasteTarget();
        public IDesktopDialogServices Dialogs => new DesktopDialogServices();
        public IPanelPresentation Presentation => new PanelPresentation();
        public IPanelPalette Palette(string? profile) => Look(profile);
        public IPanelControls Controls(string? profile) => new PanelControls(app, Look(profile));
        public void ConfigureTextInput(System.Windows.Controls.TextBox box)
        {
            box.PreviewMouseLeftButtonDown+=(_,_)=>
            {
                if(System.Windows.Window.GetWindow(box) is RegisteredPanelWindow panel && (!panel.IsActive||!box.IsKeyboardFocusWithin))panel.BeginPageTyping(box);
            };
        }
        public void BeginTextInput(System.Windows.Controls.Control box)
        {if(!Exiting && System.Windows.Window.GetWindow(box) is RegisteredPanelWindow panel)panel.BeginPageTyping(box);}
        public void EndTextInput(System.Windows.FrameworkElement anchor)
        {if(!Exiting && System.Windows.Window.GetWindow(anchor) is RegisteredPanelWindow panel)panel.EndPageTyping();}
        public void OpenSettings(string route, string? control) { if (!Exiting) app.ShowPluginSettings(route, control); }
        public void SaveProfile(string? profile, DeckSettings settings)
        {
            if (Exiting) return;
            if (Guid.TryParse(profile, out var id) && id != app.Settings.CurrentProfile)
                app.Settings = Profiles.Store(app.Settings, id, settings);
            app.QueueSave();
        }
        public void ApplyProfile(string? profile, DeckSettings settings)
        {
            if (!Exiting) app.UpdateSettingsFor(Guid.TryParse(profile, out var id) ? id : null, settings);
        }
        public void ReloadPanelAppearance() { if (!Exiting) app.ApplyPanelTheme(reload: true); }
        public void Reveal<T>(string? itemId = null) where T : class { if (!Exiting) app.HotkeyPanel()?.OpenProviderPage<T>(itemId); }
        public void CollapsePanel(string? profileId)
        {
            if (Exiting) return;
            var profile = Guid.TryParse(profileId, out var id) ? id : app.Settings.CurrentProfile;
            app._registeredPanels.Values.FirstOrDefault(panel => panel.Expanded && panel.ProfileId == profile)?.SetExpanded(false);
        }
        public System.Windows.FrameworkElement IconPlate(string name, string? iconRef, double size, System.Windows.Media.Color color) =>
            BrimDeck.IconPlate.Create(name, iconRef, size, color);
        private PanelLook Look(string? profile)
        {
            if (!Guid.TryParse(profile, out var id) || id == app.Settings.CurrentProfile) return PanelTheme.Main;
            var look = new PanelLook(null);
            look.Use(Profile(profile));
            return look;
        }
    }
}
