using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;
using BrimDeck.PluginContracts;
using BrimDeck.PluginHost;

namespace BrimDeck;

internal static class RegistrationViews
{
    internal static string Title(RegisteredContribution item) =>
        Loc.IsEnglish ? item.Contribution.TitleEn ?? item.Contribution.Title : item.Contribution.Title;

    internal static FrameworkElement Create(App app, RegisteredContribution item, Guid profile, PanelLook look,
        double scale = 1, Color? cover = null, IDesktopSettingsControls? controls = null, string group = "", FrameworkElement? relatedView = null, DeckSettings? renderSettings = null,RegisteredPanelWindow? owner=null,
        IDesktopCoverSource? coverSource = null, double? targetDpi = null)
    {
        var id = item.Contribution.Id;
        if (app.Plugins?.GetProvider<ExternalPluginSession>(id, item.Activation) is { } external)
        {
            var declaration = external.Manifest.Contributions.Single(c => c.Id == id);
            if(declaration.View?.Type=="web")return new ExternalPluginWebView(external,id,look,
                declaration.Kind=="settings"?new SettingsPalette(controls?.IsDark??SettingsPalette.IsDark(app.Settings.Theme)):null);
            if (declaration.Kind is "page" or "settings") return new ExternalPluginPage(external, id, look,
                declaration.Kind == "settings" ? new SettingsPalette(controls?.IsDark ?? SettingsPalette.IsDark(app.Settings.Theme)) : null);
            var open = new Button { Content = declaration.Title };
            open.Click += (_, _) => { if (declaration.Page is { } page) app.ShowExternalPage(page, null); else _ = app.Plugins.ExecuteAsync(id); };
            return open;
        }
        if (app.Plugins?.GetProvider<IDesktopViewFactory>(id, item.Activation) is { } factory)
        {
            try
            {
                var options = PluginSettings.Read(renderSettings ?? app.Settings, item.PluginId, null);
                foreach (var pair in PluginSettings.Read(renderSettings ?? app.Settings, item.PluginId, profile)) options[pair.Key] = pair.Value?.DeepClone();
                var ownerReference=owner is null?null:new WeakReference<RegisteredPanelWindow>(owner);
                var request = new DesktopViewRequest(options, scale, look.Current, look.HighContrast, cover,
                    look.Readable, Fonts.Panel, Fonts.Bundled) { ProfileId = profile.ToString(), Controls = controls, Group = group, RelatedView = relatedView, ShowDialog = (anchor, dialog) => ShowViewDialog(app, anchor, dialog),
                    CoverSource = coverSource, TargetDpi = targetDpi,
                    PageInputEnabled = anchor => Window.GetWindow(anchor) is RegisteredPanelWindow panel && panel.CanUsePageInput(anchor),
                    KeyboardHeld = anchor => Window.GetWindow(anchor) is RegisteredPanelWindow panel && panel.KeyboardHeld,
                    PointerInsidePanel = anchor => Window.GetWindow(anchor) is RegisteredPanelWindow panel && panel.PointerInsidePanel,
                    FocusNavigation = anchor => {if(Window.GetWindow(anchor) is RegisteredPanelWindow panel)panel.FocusOwnedNavigation();},
                    BeginTextInput = box => {if(Window.GetWindow(box) is RegisteredPanelWindow panel)panel.BeginPageTyping(box);},
                    EndTextInput = anchor => {if(Window.GetWindow(anchor) is RegisteredPanelWindow panel)panel.EndPageTyping();},
                    CollapsedScreenBounds = anchor => Window.GetWindow(anchor) is RegisteredPanelWindow panel ? panel.CollapsedScreenBounds() : null,
                    InteractionChanged = anchor => {if(Window.GetWindow(anchor) is RegisteredPanelWindow panel)panel.NotifyPageInteractionChanged();},
                    ClosePanel = anchor => {var panel=Window.GetWindow(anchor) as RegisteredPanelWindow;if(panel is null&&ownerReference?.TryGetTarget(out var retained)==true&&retained.IsLoaded)panel=retained;panel?.SetExpanded(false);},
                    RefreshToolbar = anchor => {if(Window.GetWindow(anchor) is RegisteredPanelWindow panel)panel.RefreshOwnedToolbar();},
                    ShowToolbarMenu = (anchor, menu, fit) => { if(Window.GetWindow(anchor) is RegisteredPanelWindow panel) panel.ShowRegisteredToolbarMenu(anchor,menu,fit); else menu.IsOpen=true; } };
                if (factory.CreateView(id, request) is { } view) return view;
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                app.Plugins.ReportViewFailure(id, error);
            }
        }
        var state = item.Contribution.State as JsonObject;
        var label = state?["text"] is System.Text.Json.Nodes.JsonValue value && value.TryGetValue<string>(out var text) ? text : Title(item);
        return new TextBlock { Text = label, Foreground = UI.Brush(look.Primary), VerticalAlignment = VerticalAlignment.Center };
    }

    private static bool? ShowViewDialog(App app, FrameworkElement anchor, Window dialog)
    {
        dialog.Owner=Window.GetWindow(anchor);
        dialog.Resources.MergedDictionaries.Add(new ResourceDictionary {Source=new Uri("/BrimDeck;component/SettingsResources.xaml",UriKind.Relative)});
        var palette=new SettingsPalette(SettingsPalette.IsDark(app.Settings.Theme));
        palette.Apply(dialog.Resources);
        dialog.FontFamily=app.Settings.SettingsFollowsFont?Fonts.Panel:Fonts.PlainOf(UiFontRole.Panel);
        Native.SettingsChrome.Apply(dialog);
        dialog.SourceInitialized+=(_,_)=>Native.SettingsChrome.SetTheme(dialog,palette.Dark);
        if(dialog.Owner is {} owner) {var screen=Native.WindowsHost.WindowScreen(owner);dialog.MaxHeight=screen.Work.Height/screen.Scale-24;}
        TextOptions.SetTextFormattingMode(dialog,TextFormattingMode.Display);
        return dialog.ShowModal();
    }

    // Track the visual instance as layout may replace one view before WPF unloads its predecessor.
    internal sealed class VisibilityScope
    {
        private readonly string _window = Guid.NewGuid().ToString("N");
        private readonly Dictionary<string, FrameworkElement> _visible = [];
        private readonly Dictionary<string, (WeakReference<FrameworkElement> View, Guid Activation, Guid Profile)> _tracked = [];

        public void Track(PluginRuntime? runtime, RegisteredContribution item, Guid profile, FrameworkElement view, string slot = "")
        {
            if (runtime is null) return;
            var id = item.Contribution.Id;
            var key = slot.Length == 0 ? id : id + "/" + slot;
            var window = slot.Length == 0 ? _window : _window + "/" + slot;
            if (_tracked.TryGetValue(key, out var prior) && prior.View.TryGetTarget(out var tracked) && ReferenceEquals(tracked, view)
                && prior.Activation == item.Activation && prior.Profile == profile) return;
            _tracked[key] = (new(view), item.Activation, profile);
            view.IsVisibleChanged += (_, _) => Update();
            view.Loaded += (_, _) => Update();
            view.Unloaded += (_, _) => Update();
            void Update()
            {
                if (view.IsLoaded && view.IsVisible)
                {
                    _visible[key] = view;
                    runtime.SetViewVisible(id, window, profile.ToString(), true, item.Activation);
                }
                else if (_visible.TryGetValue(key, out var current) && current == view)
                {
                    _visible.Remove(key);
                    runtime.SetViewVisible(id, window, profile.ToString(), false, item.Activation);
                }
            }
        }
    }

    internal static JsonObject? Layout(DeckSettings settings, string id, bool create = false)
    {
        var views = settings.ContributionLayout["Views"] as JsonObject;
        if (views == null && create) settings.ContributionLayout["Views"] = views = new();
        if (views == null) return null;
        var own = views[id] as JsonObject;
        if (own == null && create) views[id] = own = new();
        return own;
    }

    internal static bool Shown(App app, DeckSettings settings, Guid profile, RegisteredContribution entry, CompactStyle style)
    {
        bool page = entry.Contribution.Kind == ContributionKind.Page;
        var visibility = app.Plugins?.GetProvider<ICompactVisibility>(entry.Contribution.Id, entry.Activation);
        if (!page && OwnsCompactVisibility(app, entry))
            return visibility?.IsVisible(entry.Contribution.Id, settings, style) != false;
        string key = page ? "visible" : style == CompactStyle.Capsule ? "capsule.visible" : "notch.visible";
        var layout = Layout(settings, entry.Contribution.Id);
        if (layout?[key] is System.Text.Json.Nodes.JsonValue choice && choice.TryGetValue<bool>(out var shown)) return shown;
        var option = PluginSettings.ReadField(app.Settings, entry.PluginId, profile, page ? "page.visible" : "compact.visible");
        if (option is System.Text.Json.Nodes.JsonValue value && value.TryGetValue<bool>(out var enabled))
            return enabled;
        return page || visibility?.IsVisible(entry.Contribution.Id, settings, style) != false;
    }

    internal static bool OwnsCompactVisibility(App app, RegisteredContribution item) =>
        app.Plugins?.GetProvider<IDesktopCompactSettings>(item.Contribution.Id, item.Activation)
            ?.OwnsVisibility(item.Contribution.Id) == true;

    internal static IReadOnlyList<DesktopSettingsPlacement> SettingsPlacements(App app, RegisteredContribution item)
    {
        if (app.Plugins is not { } runtime || runtime.GetProvider<IDesktopSettingsPlacement>(item.Contribution.Id, item.Activation) is not { } provider)
            return [];
        try { return provider.SettingsPlacements(item.Contribution.Id); }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            app.Dispatcher.InvokeAsync(() =>
            {
                if (runtime.Contributions.Any(current => current.Contribution.Id == item.Contribution.Id && current.Activation == item.Activation))
                    runtime.ReportViewFailure(item.Contribution.Id, error);
            });
            return [];
        }
    }

    // Uninstalled views retain their slots across a drag of the currently available ones.
    internal static void StoreOrder(DeckSettings settings, string key, IReadOnlyList<string> available)
    {
        var remaining = new Queue<string>(available);
        var ordered = new List<string>();
        if (settings.ContributionLayout[key] is JsonArray slots)
            foreach (var slot in slots.OfType<System.Text.Json.Nodes.JsonValue>())
            {
                if (!slot.TryGetValue<string>(out var id)) continue;
                if (!available.Contains(id)) ordered.Add(id);
                else if (remaining.TryDequeue(out var next)) ordered.Add(next);
            }
        settings.ContributionLayout[key] = new JsonArray(ordered.Concat(remaining).Distinct().Select(id => (JsonNode?)id).ToArray());
    }

    internal static List<string> Ordered(IEnumerable<string> known, IEnumerable<string> extra, JsonNode? stored)
    {
        var result = new List<string>();
        if (stored is JsonArray slots)
            foreach (var slot in slots.OfType<System.Text.Json.Nodes.JsonValue>())
                if (slot.TryGetValue<string>(out var id)) result.Add(id);
        return result.Concat(known).Concat(extra).Distinct(StringComparer.Ordinal).ToList();
    }
}
