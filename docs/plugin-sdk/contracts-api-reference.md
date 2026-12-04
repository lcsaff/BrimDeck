# 插件 API 源码声明快照

2026-12-03；与 [权限和能力说明](contracts-and-permissions.zh-CN.md) 配套。包含 5 个 PluginContracts、75 个 DesktopContracts 接口的完整源文件（保留继承、默认实现、record 参数与回调），以及可触达的 Core 类型和公开 SDK。这里的进程内契约不等于第三方可调用 RPC。

## src/BrimDeck.PluginContracts/OfficialPlugin.cs

[源文件](../../src/BrimDeck.PluginContracts/OfficialPlugin.cs)

```csharp
using System.Text.Json.Nodes;

namespace BrimDeck.PluginContracts;

public sealed record PluginDependency(string Id, string MinVersion, string? MaxVersion = null);
public sealed record PluginManifest(string Id, string Version, string MinHostVersion, string MaxHostVersion,
    string EntryAssembly, string EntryType, string[] ContributionIds, PluginDependency[] Dependencies)
{
    public string? Name { get; init; }
    public string? NameEn { get; init; }
    public Dictionary<string, string>? SettingsAliases { get; init; }
    public string[]? DataPaths { get; init; }
    public PluginBackupFiles[]? BackupFiles { get; init; }
    public PluginBackupCollection[]? BackupCollections { get; init; }
    public Guid[]? CredentialIds { get; init; }
    public PluginCredentialCollection? CredentialCollection { get; init; }
}

public sealed record PluginBackupFiles(string ArchiveFolder, string DataFolder, string Field, string Prefix,
    string[] Groups, string[] Extensions, long MaxFileBytes);

public sealed record PluginBackupCollection(string Entry, string DataFile, string Key);

public interface IPluginBackupCollections
{
    JsonArray ExportRows(string entry);
    // Imports replace existing rows with the same key. A retry of the same rows is idempotent.
    void ImportRows(string entry, JsonArray rows);
}

public sealed record PluginCredentialCollection(string Collection, string Key, string? Provider = null, string? ExportWhen = null);

public enum ContributionKind { Page, Compact, Prompt, Settings, Command, Hotkey, Background, Theme, TrayCommand, Indicator }
public sealed record PluginContribution(string Id, ContributionKind Kind, string Title, string? TitleEn = null, JsonNode? State = null)
{
    // For a Hotkey, an optional global key combination in the host's regular settings syntax.
    public string? Gesture { get; init; }
    public string? GestureSetting { get; init; }
}
public sealed record PluginView(string ContributionId, string WindowId, string? ProfileId, bool Visible);
public sealed record PluginCommandResult(bool Success, string? Error = null, JsonNode? Value = null);

// One instance per activation. An instance implementing IDisposable releases its own resources
// after cancellation. Own also tracks resources acquired before activation succeeds.
public interface IOfficialPlugin
{
    void Activate(IPluginContext context);
}

public interface IPluginContext
{
    string PluginId { get; }
    CancellationToken Lifetime { get; }
    void Register(PluginContribution contribution);
    void Own(IDisposable resource);
    // Work that must finish before activation resources can be disposed.
    void Track(Task work) { }
    void Publish(string contributionId, JsonNode? state);
    // An independent copy from this activation's verified package. Paths are relative to the package root.
    // Caller owns the read-only lease. It keeps an external helper file stable while another process reads it.
    FileStream? OpenExternalFile(string relativePath) => null;
    byte[] ReadResource(string relativePath);
    // A null profile is the plugin's global scope. Values are JSON snapshots.
    JsonNode? ReadSettings(string? profileId);
    void WriteSettings(string? profileId, JsonNode? value);
}

public interface IPluginViews
{
    void VisibilityChanged(PluginView view);
}

public interface IPluginCommands
{
    ValueTask<PluginCommandResult> ExecuteAsync(string contributionId, JsonNode? arguments, CancellationToken cancellation);
}
```

## src/BrimDeck.DesktopContracts/AgendaDesktop.cs

[源文件](../../src/BrimDeck.DesktopContracts/AgendaDesktop.cs)

```csharp
using BrimDeck.Core;
using BrimDeck.Core.Agenda;
using BrimDeck.Core.Notices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace BrimDeck.DesktopContracts;

public sealed record AgendaEnvironment(string DataDirectory, Dispatcher Dispatcher, Func<DeckSettings> Settings,
    Func<bool> CanNotify, Action<NoticeInput> Post, Action<Notice> Delete)
{
    public IPanelPresentation? Presentation { get; init; }
    public Func<string?, IAgendaViewHost>? ViewHost { get; init; }
}

public interface IAgendaDesktop
{
    IAgendaData? Data { get; }
    IAgendaData Bind(AgendaEnvironment environment);
    IPlannerPage CreatePage(IAgendaViewHost host);
    AgendaStripVisual Row(AgendaStripContent content, IReadOnlyList<AgendaStripKind> shown, DateTime now,
        AgendaStripEventForm eventForm, AgendaStripTodoForm todoForm, int level, double slot, double scale,
        double dpi, IPanelPalette look, string? rested = null, bool inkFade = false);
    AgendaStripVisual Column(AgendaStripContent content, IReadOnlyList<AgendaStripKind> shown, DateTime now,
        double width, double scale, double dpi, IPanelPalette look);
}

public sealed record AgendaStripVisual(Grid Element, IReadOnlyList<(AgendaStripKind Kind, double Left, double Right)> Kinds, IPanelMarquee? Marquee);
public interface IAgendaViewHost
{
    IPanelPalette Look { get; }
    IAgendaData AgendaData { get; }
    DeckSettings PanelSettings { get; }
    void AgendaKeyboard(TextBox box);
    void AgendaBeginTyping(Control box);
    void AgendaEndTyping();
    void AgendaSettingsEdited();
    bool AgendaNoticeKept(string id);
    void AgendaOpenNotice(string id);
    FrameworkElement AgendaSourceIcon(AgendaSource source, double size);
}

public interface IPlannerPage
{
    FrameworkElement Element { get; }
    Func<DateTime> Clock { get; set; }
    void Render(double panelWidth, double width, double height);
    void Show(bool force = false);
    void Reveal(AgendaReveal reveal);
    bool Holds(bool active);
    bool Escape();
    void PressedAt(object? source);
    void Released();
    void Flush();
    void Closed();
}

public interface IAgendaData
{
    IAgendaBook Book { get; }
    AgendaReadState? ReadState { get; }
    string? KeptAs { get; }
    bool SaveFailed { get; }
    string FilePath { get; }
    bool CanNotify { get; }
    TimeSpan SnoozeDelay { get; }
    Func<DateTime> Clock { get; set; }
    event Action? Changed;
    event Action<AgendaReveal>? RevealRequested;
    AgendaReveal? PendingReveal { get; }
    AgendaReveal? TakeReveal();
    AgendaReveal? RevealFor(Notice notice, object? from);
    void Reveal(DateOnly day, AgendaView view, string? itemId = null, object? from = null);
    bool Snooze(Notice notice, TimeSpan delay, DateTime? at = null);
    void ApplySettings();
    void Flush();
}
```

## src/BrimDeck.DesktopContracts/AgentDesktop.cs

[源文件](../../src/BrimDeck.DesktopContracts/AgentDesktop.cs)

```csharp
using BrimDeck.Core.Agents;
using BrimDeck.Core;
using BrimDeck.Core.Notices;
using BrimDeck.Protocol;

namespace BrimDeck.DesktopContracts;

// The optional notifications integration supplies the presentation of an ask. Session tracking,
// transcript reads and persisted history also work when the notifications package is absent.
public sealed record AgentEnvironment(string DataDirectory, Func<int> HistoryHours, Func<bool> KeepHistory,
    Action<NoticeInput> SessionStarted, Action<string> CloseAsk);

public interface IAgentSessions
{
    event Action? Changed;
    IReadOnlyList<AgentSession> All { get; }
    IReadOnlyList<AgentSession> Active { get; }
    void Forget(AgentSession session);
    void Clear();
}

public interface IAgentDesktop : IAgentSessions, INoticeMessageHandler
{
    AgentMomentLook? NoticeLook(Notice notice, DeckSettings settings) => null;
    void Bind(AgentEnvironment environment);
    IReadOnlyList<string> MissingHooks(IReadOnlyList<string> seen);
    void Restore(IEnumerable<AgentSession> sessions);
    void Answered(string? replaceId);
    AgentWait? PlanWait(NoticeMessage message, NoticeAppRule? rule, NoticeLevelStyles styles, int staySeconds);
}
```

## src/BrimDeck.DesktopContracts/ClipboardSyncDesktop.cs

[源文件](../../src/BrimDeck.DesktopContracts/ClipboardSyncDesktop.cs)

```csharp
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
```

## src/BrimDeck.DesktopContracts/DesktopIcons.cs

[源文件](../../src/BrimDeck.DesktopContracts/DesktopIcons.cs)

```csharp
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace BrimDeck.DesktopContracts;

// Optional package-owned image references. GetIcon never waits for shell or disk
// work; IconLoaded is raised on the desktop dispatcher after a lookup settles.
public interface IDesktopIconSource
{
    bool Handles(string reference);
    BitmapSource? GetIcon(string reference, out Color? accent);
    event Action<string>? IconLoaded;
}
```

## src/BrimDeck.DesktopContracts/DesktopPlatform.cs

[源文件](../../src/BrimDeck.DesktopContracts/DesktopPlatform.cs)

```csharp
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
```

## src/BrimDeck.DesktopContracts/DesktopPrompt.cs

[源文件](../../src/BrimDeck.DesktopContracts/DesktopPrompt.cs)

```csharp
using BrimDeck.Core;
using System.Windows;

namespace BrimDeck.DesktopContracts;

public sealed record DesktopPromptAction(string Label, Func<Task> Invoke);
public sealed record DesktopPrompt(string Key, string Title, string Body)
{
    public int Priority { get; init; }
    public TimeSpan? Duration { get; init; } = TimeSpan.FromSeconds(5);
    public IReadOnlyList<DesktopPromptAction> Actions { get; init; } = [];
    public Func<DeckSettings, bool>? VisibleOn { get; init; }
    public Action? Dismiss { get; init; }
    public Func<IDesktopPromptSurface, CancellationToken, IDesktopPromptVisual>? Presentation { get; init; }
}

// Shape coordinates are unscaled by DPI and local to the monitor in the edge frame.
// MonitorPixels is the actual monitor rectangle, including its desktop origin.
public sealed record DesktopPromptGeometry(EdgeFrame Frame, CollapsedShape Shape, Rect MonitorPixels, double Dpi,
    double Scale, bool Expanded, bool Suppressed, bool Preview)
{
    public string? ProfileId { get; init; }
}

public interface IDesktopPromptSurface
{
    Window Owner { get; }
    DeckSettings Settings { get; }
    DesktopPromptGeometry Geometry { get; }
    Rect? CompactBounds(string contributionId);
    void FadeCompact(Action done);
    void SetCovered(bool covered, bool reveal = false);
    void SetLeaseHeld(bool held);
    void ExtendLease(TimeSpan minimumRemaining);
    void OpenPage(string contributionId, string? itemId, bool keyboard);
    event Action? GeometryChanged;
    event Action? Closed;
}

public interface IDesktopPromptVisual : IDisposable
{
    void Show();
    void Withdraw(bool immediate);
}

// Optional destination for basic prompts published by a contribution.
public interface IDesktopPromptReceiver
{
    void ReceivePrompt(string source, DesktopPrompt prompt);
}

// Optional state for a contributed command. The tray evaluates its label whenever its menu opens.
public interface IDesktopCommandState
{
    bool CanExecute(string id);
    string? Label(string id);
}
```

## src/BrimDeck.DesktopContracts/DesktopView.cs

[源文件](../../src/BrimDeck.DesktopContracts/DesktopView.cs)

```csharp
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using BrimDeck.Core;

namespace BrimDeck.DesktopContracts;

// The in-process WPF adapter for bundled views. The public plugin lifecycle and its
// descriptors live in PluginContracts and are independent of this adapter.
public interface IDesktopViewFactory
{
    FrameworkElement? CreateView(string contributionId, DesktopViewRequest request);
}

// Additional views in the common toolbar remain owned by their contribution.
// The host creates them through the ordinary view factory using "toolbar." + slot.
public interface IDesktopToolbarContent
{
    bool HasToolbarContent(string contributionId, string slot);
}

// A contribution may temporarily reserve the clock's space for its own toolbar controls.
public interface IDesktopToolbarState
{
    bool HideClock { get; }
}

// A view can hold its containing panel during editing and consume Escape before
// the common shell closes. Its editing lifecycle remains inside the plugin.
public interface IDesktopPageInteraction
{
    bool ManagesKeyboard => false;
    void Opened(bool fromCompact) { }
    bool Holds(bool active);
    bool Escape();
    void PressedAt(object? source);
    void Released();
    void Flush();
    void Closed();
}

// Package-owned decoration spans the entire island, behind the toolbar and content.
// The host supplies the common shape clip and the content layer's transition opacity.
public interface IDesktopSurfaceBackdrop
{
    FrameworkElement SurfaceBackdrop { get; }
}

// Native wheel packets reach the active package view, including through the taskbar mirror.
// A vertical packet can cancel an in-progress sideways gesture without consuming the scroll.
public interface IDesktopNativeWheel
{
    bool Wheel(int delta, bool horizontal);
}

// Layout is supplied in unscaled DIPs, including the whole page's toolbar row.
// A plugin can preserve its own original size tiers while the shell is resized.
public interface IDesktopPageLayout
{
    void ArrangePage(double width, double height, double bodyTop);
}

// Opaque, package-owned UI state can survive a view rebuild within one activation and profile.
public interface IDesktopViewState
{
    object? CaptureViewState();
    void RestoreViewState(object? state);
}

// A page owns its dimensions, header metrics and navigation mark. All dimensions are
// unscaled DIPs for the whole page, including its header; profile layout overrides are
// already applied by DescribePage. The host only fits the monitor and applies PanelScale.
public interface IDesktopPagePresentation
{
    DesktopPagePresentation? DescribePage(string contributionId, DeckSettings settings);
}

public sealed record DesktopPagePresentation
{
    public DesktopPagePresentation(double Width, double Height, double MinWidth, double MaxWidth,
        double MinHeight, double MaxHeight, double HeaderHeight, double ContentSide)
    {
        this.Width = Width; this.Height = Height;
        this.MinWidth = MinWidth; this.MaxWidth = MaxWidth; this.MinHeight = MinHeight; this.MaxHeight = MaxHeight;
        this.HeaderHeight = HeaderHeight; this.ContentSide = ContentSide;
        HeaderRow = HeaderHeight; HeaderSide = ContentSide;
    }
    public double Width { get; init; }
    public double Height { get; init; }
    public double MinWidth { get; init; }
    public double MaxWidth { get; init; }
    public double MinHeight { get; init; }
    public double MaxHeight { get; init; }
    public double HeaderHeight { get; init; }
    public double ContentSide { get; init; }
    // Body row and inset survive the host's shared first-page toolbar controls.
    public double HeaderRow { get; init; }
    public double HeaderSide { get; init; }
    public string? SettingsVisibilityLabel { get; init; }
    public bool HeaderFollowsSharedSwitch { get; init; }
    public bool SuppressNavigationToolTips { get; init; }
    public double HeaderSwitchGap { get; init; }
    public string? IconPath { get; init; }
    public string? IconText { get; init; }
    public string? IconFontFamily { get; init; }
    public double IconSize { get; init; } = 16;
    public double IconViewport { get; init; } = 24;
    public double IconStrokeThickness { get; init; } = 1.65;
    public bool IconRoundCaps { get; init; } = true;
}

public sealed record DesktopSettingsPlacement(string Page, string Group, int Order = 0);

public interface IDesktopSettingsPlacement
{
    IReadOnlyList<DesktopSettingsPlacement> SettingsPlacements(string contributionId);
}

// An optional subdivision of an existing settings contribution. The host routes by Id or an old alias
// and passes Group to CreateView. The empty group still requests the contribution's complete form.
public sealed record DesktopSettingsPage(string Id, string Title, string TitleEn, string Group,
    string[] LegacyAliases, bool ShowInNavigation = true)
{
    public string? ContentTitle { get; init; }
    public string? ContentTitleEn { get; init; }
}

public interface IDesktopSettingsPages
{
    IReadOnlyList<DesktopSettingsPage> SettingsPages(string contributionId);
}

// Optional metadata. RouteId names a registered settings page or placement. ControlId
// is the editor's automation ID or a target understood by IDesktopSettingsNavigation.
public sealed record DesktopSettingsSearchItem(string RouteId, string Title, string TitleEn,
    string? ControlId = null, string Keywords = "");

public interface IDesktopSettingsSearch
{
    IReadOnlyList<DesktopSettingsSearchItem> SettingsSearchItems(string contributionId);
}

// A settings provider owns the fields restored by a page reset, including mixed core placements.
// The host owns confirmation and passes the profile currently edited by the settings window.
public interface IDesktopSettingsReset
{
    bool CanResetSettings(string contributionId, string group);
    string? ResetWarning(string contributionId,string group) => null;
    void ResetSettings(string contributionId, string group, string? profileId, PanelPalette currentPalette);
}

// A compact widget can provide its own per-shape toggles in settings and supply
// their effective values through ICompactVisibility.
public interface IDesktopCompactSettings
{
    bool OwnsVisibility(string contributionId) => false;
    string? Help(string contributionId) => null;
}

public interface IDesktopIndicatorVisibility
{
    bool IsIndicatorVisible(string contributionId, DeckSettings settings);
}

public sealed record DesktopViewRequest(
    JsonObject Options,
    double Scale,
    PanelPalette Palette,
    bool HighContrast,
    Color? CoverColor,
    Func<Color, double, Color> Readable,
    FontFamily PanelFont,
    Func<string, FontFamily> BundledFont,
    DateTime? PreviewTime = null)
{
    public string? ProfileId { get; init; }
    public string Group { get; init; } = "";
    public IDesktopSettingsControls? Controls { get; init; }
    public FrameworkElement? RelatedView { get; init; }
    public Func<FrameworkElement, Window, bool?>? ShowDialog { get; init; }
    public Func<FrameworkElement,bool>? PageInputEnabled { get; init; }
    public Func<FrameworkElement,bool>? KeyboardHeld { get; init; }
    public Func<FrameworkElement,bool>? PointerInsidePanel { get; init; }
    public Action<FrameworkElement>? FocusNavigation { get; init; }
    public Action<Control>? BeginTextInput { get; init; }
    public Action<FrameworkElement>? EndTextInput { get; init; }
    public Func<FrameworkElement, Rect?>? CollapsedScreenBounds { get; init; }
    public Action<FrameworkElement>? InteractionChanged { get; init; }
    public Action<FrameworkElement>? ClosePanel { get; init; }
    public Action<FrameworkElement>? RefreshToolbar { get; init; }
    public Action<Button, ContextMenu, Action?>? ShowToolbarMenu { get; init; }
}

// Standard controls and theme resources from the containing settings window. The plugin
// supplies the fields, the choices and the change callbacks for its form.
public interface IDesktopSettingsControls
{
    FrameworkElement Number(string title,double value,double min,double max,double step,string unit,Action<double> change,string? help=null)
    {
        var field=new TextBox {Text=value.ToString(System.Globalization.CultureInfo.InvariantCulture),Width=110,ToolTip=help};
        field.LostKeyboardFocus+=(_,_)=> {if(double.TryParse(field.Text,System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out var next)&&double.IsFinite(next))change(Math.Clamp(next,min,max));};return field;
    }
    FrameworkElement StepsRow(string title,double value,double[] steps,string unit,Action<double> change)
        => SliderRow(title,value,steps.Min(),steps.Max(),1,unit,change);
    FontFamily Font(UiFontRole role) => new(UiFonts.DefaultChain(role));
    void Status(string message,bool error=false) { }
    void FieldFocus(Border frame,UIElement input,Func<Brush> rest) { }
    void AfterPopupClose(Action action) => action();
    void FitPopup(FrameworkElement anchor,Popup popup,FrameworkElement surface,double limit=double.PositiveInfinity) { }
    void TogglePopup(ButtonBase button,Popup popup)
    { AttachPopup(popup);button.Click+=(_,_)=>popup.IsOpen=!popup.IsOpen; }
    FrameworkElement Placement(string routeId, string group) => new StackPanel();
    bool IsDark => true;
    Brush Brush(string resourceKey) => System.Windows.Media.Brushes.Gray;
    FrameworkElement SliderRow(string title, double value, double min, double max, double step, string unit, Action<double> change)
    {
        var slider = new Slider { Value = value, Minimum = min, Maximum = max, TickFrequency = step, Width = 200 };
        slider.ValueChanged += (_, _) => change(slider.Value); return Row(title, slider);
    }
    void ShowDialog(Window dialog) => throw new NotSupportedException("The desktop host must supply an owner-scoped dialog presenter.");
    void PreviewOptions(string contributionId, JsonObject? patch) { }
    bool Confirm(string title, string message, string action, bool danger = true)
        => MessageBox.Show(message, title, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
    void SwapOptions(Grid host, FrameworkElement incoming, int direction)
    { host.Children.Clear(); host.Children.Add(incoming); }
    Border SegmentBorder(FrameworkElement content) => new() { Child = content };
    Style Style(string key);
    FrameworkElement Label(string text);
    FrameworkElement Section(string title) => Label(title);
    FrameworkElement Section(string title, string? help) => Section(title);
    FrameworkElement Section(string title, FrameworkElement? action, string? help)
    {
        var heading = Section(title, help);
        if (action is null) return heading;
        var row = new Grid { Height = 20, Margin = new Thickness(0, 0, 0, 6) };
        heading.Margin = new Thickness(0); row.Children.Add(heading);
        action.HorizontalAlignment = HorizontalAlignment.Right; row.Children.Add(action); return row;
    }
    FrameworkElement Heading(string title, string help, double fontSize = 11)
        => new TextBlock { Text=title,FontSize=fontSize,ToolTip=help };
    FrameworkElement HelpIcon(string title, string help, double size = 14)
        => new TextBlock { Text = "ⓘ", FontSize = size, ToolTip = help };
    void AttachPopup(Popup popup) { }
    FrameworkElement SmallHelp(string title,string help)=>HelpIcon(title,help,12);
    FrameworkElement HelpMark(string title,string help,double size=14) => new TextBlock {Text="ⓘ",FontSize=size,ToolTip=help};
    FrameworkElement Group(params FrameworkElement[] rows)
    {
        var panel = new StackPanel();
        foreach (var row in rows) panel.Children.Add(row);
        return panel;
    }
    void AttachReorder(Border handle, string name, Func<Panel?> rows, double rowHeight, Action<Panel> reordered, Action? starting = null) { }
    Brush Divider { get; }
    FrameworkElement Row(string title, FrameworkElement content);
    FrameworkElement Row(string title, FrameworkElement content, string help) => Row(title, content);
    FrameworkElement Row(string title, FrameworkElement content, FrameworkElement note, string? help = null)
    {
        var row = help is null ? Row(title, content) : Row(title, content, help);
        return new StackPanel { Children = { row, note } };
    }
    FrameworkElement Toggle(string title, bool value, Action<bool> change);
    FrameworkElement Toggle(string title, bool value, Action<bool> change, string help) => Toggle(title, value, change);
    FrameworkElement Choice<T>(string title, T value, (T Value, string Label)[] choices, Action<T> change, string group) where T : notnull;
    FrameworkElement Segments<T>(string title, T value, (T Value, string Label)[] choices, Action<T> change, string group, double width = 292, string? help = null)
        where T : notnull => Choice(title, value, choices, change, group);
    void StylePopup(ComboBox combo);
    FrameworkElement ColorGlyph(Color color, bool edit);
    FrameworkElement? ThemePreview(PanelPalette palette) => null;
    void AttachColorPicker(ButtonBase target, Func<string> current, string fallback, Action<string> apply);
}

// Package-owned compact metrics. A fixed widget keeps its preferred width; a sequence
// supplies the widths of its indivisible items and their internal gap. These values
// already include the compact height scale, independently of the expanded panel scale.
public sealed record DesktopCompactMetrics(double PreferredWidth, double MinimumWidth, double Height,
    IReadOnlyList<double>? ItemWidths = null, double ItemGap = 0, bool FlexibleText = false,
    double ColumnPreferredWidth = 0, bool PrimaryItems = false, bool NaturalLeadingGap = false, bool CenteredInk = false);

public interface IDesktopCompactView
{
    bool ReflowsCompactRow => false;
    // Lower priorities give up optional width first; the page package chooses its order.
    int CompactRowFitPriority => 1;
    // Return the chosen natural width when known; NaN requests the generic measure fallback.
    double FitCompactRow(double width) => double.NaN;
    void ArrangeCompactRow(double width) { }
    DesktopCompactMetrics CompactMetrics { get; }
    event EventHandler? CompactMetricsChanged { add { } remove { } }
    // The package keeps its original root mounted so Loaded/Unloaded acquisition remains
    // intact. The host supplies only the generic overflow viewport used for each line.
    void ArrangeCompactColumn(double width, Func<FrameworkElement, DesktopCompactMetrics, FrameworkElement> viewport) { }
}

// A package may keep an independent fixed item at the beginning of the compact
// composition while its main view follows the user's region order. The main
// business root stays mounted and retains ownership of data acquisition.
public interface IDesktopCompactLeadingView
{
    FrameworkElement? LeadingCompactView { get; }
    DesktopCompactMetrics LeadingCompactMetrics { get; }
}

// A settings view can resolve a normal deep-link target into its own dialog or subview.
public interface IDesktopSettingsNavigation
{
    bool NavigateSettingsControl(string controlName);
}

// The active page may own a second press on its navigation button and its changing mark.
// Return a fresh visual per call so direct and overflow navigation never share a parent.
public interface IDesktopPageNavigation
{
    FrameworkElement NavigationIcon { get; }
    string NavigationName { get; }
    bool PressNavigation();
}

// A package identifies which of its registered pages accepts an incoming native data object.
public interface IDesktopDropContribution
{
    bool AcceptsExternalFiles(string contributionId, DeckSettings settings) => false;
    bool AcceptsDrop(string contributionId, IDataObject data, DeckSettings settings);
}

// The shell selects the accepting page; its drop state and category routing stay in the package.
public interface IDesktopPageDrop
{
    void EnterDrop(bool opened);
    void LeaveDrop();
    void CompleteDrop(IDataObject data, DependencyObject? source);
}

// Settings sections may span independently owned packages (for example optional companion pages).
public sealed record DesktopSettingsNavigationSection(string Id,string Title,string TitleEn);
public interface IDesktopSettingsNavigationSection
{
    DesktopSettingsNavigationSection? SettingsNavigationSection(string contributionId);
}
```

## src/BrimDeck.DesktopContracts/MailDesktop.cs

[源文件](../../src/BrimDeck.DesktopContracts/MailDesktop.cs)

```csharp
using BrimDeck.Core.Mail;
using BrimDeck.Core.Notices;
using System.Windows.Threading;

namespace BrimDeck.DesktopContracts;

public sealed record MailEnvironment(Dispatcher Dispatcher, Func<IReadOnlyList<MailAccount>> Accounts,
    Func<bool> CanNotify, Action<NoticeInput> Post, Func<Guid, string> ReadSecret,
    Action<Guid, string> WriteSecret, Action<Exception> Log)
{
    public Func<string, bool>? OpenUrl { get; init; }
    public Action<MailAccount>? ForgetAccount { get; init; }
}

public interface IMailDesktop
{
    IMailConnections? Connections { get; }
    IMailConnections Bind(MailEnvironment environment);
    byte[]? ReadIcon(string name);
}

public interface IMailConnections
{
    event Action? Changed;
    bool CanNotify { get; }
    MailStatus? Status(Guid id);
    void ApplySettings();
    void Retry(Guid id);
    Task<MicrosoftTokens?> SignInMicrosoftAsync(string? address, Func<string, bool> open, CancellationToken stop);
}
```

## src/BrimDeck.DesktopContracts/MusicDesktop.cs

[源文件](../../src/BrimDeck.DesktopContracts/MusicDesktop.cs)

```csharp
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BrimDeck.Core;
using Windows.Media.Control;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;

namespace BrimDeck.DesktopContracts;

public sealed record MusicEnvironment(Dispatcher Dispatcher, string DataDirectory, Func<DeckSettings> Settings);
public sealed record SystemMusicTrack(Session Session, MediaTrack Track, BitmapSource? Cover);

public interface IMusicDesktop
{
    void Bind(MusicEnvironment environment);
    event Action? Changed;
    IReadOnlyList<SystemMusicTrack> Sessions { get; }
    Session? Preferred { get; }
    string? Error { get; }
    bool Monitoring { get; }
    bool Capturing { get; }
    Task AudioReleased { get; }
    void SetAudio(MediaAppOwner? owner, bool player, bool system, bool standIn);
    TimeSpan MeterLinger { set; }
    float Peak { get; }
    bool Levels(Span<double> levels, EqualizerMode mode);
    Task GestureAsync(MusicGestureAction action);
    Task<bool> SendAsync(Session session, MediaCommand command);
    Task<bool> SeekAsync(Session session, MediaTrack track, double fraction);
    Task<bool> ModeAsync(Session session, MediaTrack current, MusicPlaybackMode mode);
}
```

## src/BrimDeck.DesktopContracts/NoticePipe.cs

[源文件](../../src/BrimDeck.DesktopContracts/NoticePipe.cs)

```csharp
using BrimDeck.Protocol;

namespace BrimDeck.DesktopContracts;

// The pipe sends Reply immediately. When Waiting is true it sends Result as a second frame.
// Abandoned releases a wait when the client disconnects or its registration is withdrawn.
public sealed record NoticePipeReply(NoticeMessage Reply, Task<NoticeMessage>? Result = null, Action? Abandoned = null);

// A dependency keeps both registrations alive for a request and its optional result frame.
public sealed record PipeDependency(string MessageType, string UnavailableReason);

public sealed record PipeRoutes(IReadOnlyList<string> MessageTypes)
{
    public Func<NoticeMessage, string?>? Validate { get; init; }
    public Func<NoticeMessage, PipeDependency?>? Dependency { get; init; }
    public IReadOnlyDictionary<string, string>? UnavailablePeers { get; init; }
}

public interface INoticeMessageHandler
{
    PipeRoutes Routes { get; }
    Task<NoticePipeReply> HandleAsync(NoticeMessage message, CancellationToken cancellation);
}
```

## src/BrimDeck.DesktopContracts/NoticesDesktop.cs

[源文件](../../src/BrimDeck.DesktopContracts/NoticesDesktop.cs)

```csharp
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.Core.Agents;
using BrimDeck.Core.Notices;
using BrimDeck.Protocol;
using Windows.UI.Notifications.Management;

namespace BrimDeck.DesktopContracts;

public enum NoticeSourceState
{
    Off,
    // Windows has not been asked yet; the user grants access from the settings.
    NeedsAccess,
    // Access is denied (or was revoked) in Windows' privacy settings.
    Denied,
    // Receiving the notification named by each log entry, with periodic full-list reconciliation.
    EventLog,
    // Receiving by reading the notification list on a timer (the log cannot be used).
    Polling,
    Failed
}

public readonly record struct NoticeReplay(uint? Id, ToastLaunch? Kept);
public sealed record NoticesEnvironment(Func<DeckSettings> Settings, Dispatcher Dispatcher, string DataDirectory,
    Action<NoticeInput> Present, Action<Exception> Log,
    Func<uint, string?, IReadOnlyList<string?[]>?>? ReadWindowsToast, Func<string, byte[]?>? ReadLocalIcon)
{
    public Func<IAgentDesktop?>? Agent { get; init; }
    public Func<string, bool>? OpenAsShell { get; init; }
    // Uses the same instance key as Present. A null key withdraws any current presentation.
    public Action<string?>? Withdraw { get; init; }
}

public interface IWindowsNoticeSource : IDisposable
{
    const string OwnAppId = "BrimDeck.Desktop";
    NoticeSourceState State { get; }
    string Detail { get; }
    event Action<NoticeInput>? Received;
    event Action<NoticeInput>? Missed;
    event Action<string>? Removed;
    event Action? StateChanged;
    event Action<int>? Synced;
    void Start();
    void Stop();
    void SetQuiet(bool quiet);
    void Interacted();
    int Refresh(bool baseline = false);
    Task<bool> RemoveAsync(string instanceKey);
    Task<byte[]?> LogoAsync(string appId);
    Task<bool> LaunchAsync(string appId, NoticeReplay? replay = null);
    Task<UserNotificationListenerAccessStatus> RequestAccessAsync();
    Task<IReadOnlyList<NoticeInput>?> ReadCenterAsync(CancellationToken token = default);
}
public enum WslAgentState { Off, NotRunning, NotPackaged, Installing, Starting, Server, Monitor, MonitorDenied, NoBus, Failed, Idle, Unsupported }

public interface IWslNoticeSource : IDisposable
{
    IReadOnlyDictionary<string, (WslAgentState State, string Detail, bool Conflict)> States { get; }
    event Action<string, NoticeMessage>? Received;
    event Action? StateChanged;
    void Apply(IReadOnlyCollection<string> distributions);
    void Send(string distribution, NoticeMessage message);
}

public interface INoticeQuiet
{
    bool Locked { get; }
    bool FocusSupported { get; }
    bool FocusActive { get; }
    bool PresentationOrQuietTime();
    void Recheck();
    event Action? Changed;
}

public interface INoticesDesktop
{
    INoticeSounds? Sounds { get; }
    void Bind(NoticesEnvironment environment);
    IWindowsNoticeSource WindowsSource { get; }
    IWslNoticeSource Wsl { get; }
    bool CanAnswer(Notice notice, bool voice = false);
    Task<bool> AnswerAsync(Notice notice, BrimDeck.Native.CallAnswer answer);
    INoticeInbox Hub { get; }
    bool Enabled { get; }
    bool Paused { get; }
    void Pause(TimeSpan? duration);
    IReadOnlyList<DesktopPromptAction> PresentationActions(string instanceKey);
    bool DismissPresentation(string instanceKey);
    void Delete(Notice notice);
    void CloseAsk(string key);
    INoticeArchive Archive { get; }
    NoticeOutcome Post(NoticeInput input);
}

// Optional package-to-package settings data and previews; the desktop host does not
// interpret notification rules, agent styles or mailbox sources.
public interface IDesktopNoticeSettingsData
{
    event Action? Changed;
    DateTimeOffset? LastSeen(string appKey);
    void SendAgentSample(AgentStyle style, AgentMoment moment, string? harnessId, string? displayName, string? iconRef);
    System.Windows.FrameworkElement? SoundChoice(DesktopViewRequest request, NoticeLevel level, NoticeStyle style,
        Action<Action<NoticeStyle>> edit, string label, double width) => null;
}

public interface IDesktopCompactAttention
{
    bool IncludesAgents(DeckSettings settings, CompactStyle style);
}

public enum DesktopNoticeMarkSlot { Island, Compact, Page }

/// <summary>Optionally supplies the visual for a notification issued by this package.</summary>
public interface IDesktopNoticeMarkSource
{
    System.Windows.FrameworkElement? CreateNoticeMark(Notice notice, DeckSettings settings, IPanelControls controls,
        double size, DesktopNoticeMarkSlot slot);
}

public sealed record DesktopNoticeMoment(DateTime Start, DateTime? End, bool AllDay, bool InTitle,
    int Index, int Length, string Text, string Label, string Brief, string Detail)
{
    public bool FromReminder { get; init; }
}

public sealed record DesktopNoticePageAddonRequest(DesktopViewRequest View, IPanelControls Controls,
    Func<Notice, IReadOnlyList<DesktopNoticeMoment>> FindMoments, Action Changed,
    Action<System.Windows.Controls.TextBox> FocusEditor, Action EndEditing)
{
    public Func<Notice, bool> HasCode { get; init; } = notice => !string.IsNullOrEmpty(notice.Code);
    public Action<string> Dismiss { get; init; } = _ => { };
}

public interface IDesktopNoticePageAddons
{
    IDesktopNoticePageAddon? CreateNoticePageAddon(DesktopNoticePageAddonRequest request);
}

public sealed record DesktopNoticePageRowMark(string Text, string Color, string? Then = null);

public interface IDesktopNoticePageAddon
{
    bool OwnsNotice(Notice notice) => false;
    void FocusChanged(Notice? focus) { }
    bool EditorOpen => false;
    System.Windows.FrameworkElement? Strip(Notice notice) => null;
    System.Windows.FrameworkElement? Editor(Notice notice, double panelHeight) => null;
    IReadOnlyList<System.Windows.FrameworkElement> Actions(Notice notice) => [];
    DesktopNoticePageRowMark? RowMark(Notice notice) => null;
    bool Holds(bool active) => false;
    bool Escape() => false;
    void PressedAt(object? source) { }
    void Closed() { }
}

public interface INoticeSounds
{
    bool Looping { get; }
    void Loop(string? sound);
    void Once(string sound);
    Task<bool> PlayableAsync(string path);
}

public interface INoticeArchive
{
    NoticeHistoryState HistoryState { get; }
    string? FolderError { get; }
    bool CanRestrictFolder { get; }
    string IconFolder { get; }
    Func<IReadOnlyList<AgentSession>>? AgentHistory { get; set; }
    Func<string?, string?>? AgentIcon { get; set; }
    List<AgentSession>? LoadedAgents { get; }
    event Action? Changed;
    event Action<List<AgentSession>>? AgentsLoaded;
    void Apply();
    void RetryHistory();
    void ResetHistory();
    Task CloseHistoryFolderAsync();
    void AgentsChanged();
    void Flush();
}

public static class DesktopNoticeDelivery
{
    public static void Post(this IDesktopPlatform desktop, NoticeInput input)
    {
        if (desktop.Exiting) return;
        if (desktop.Provider<INoticesDesktop>() is { } notices) notices.Post(input);
        else desktop.Present(new(input.InstanceKey, input.Title, input.Body)
        {
            Duration = input.Awaited || input.Call ? null : input.Timeout is { } time && time > TimeSpan.Zero ? time : TimeSpan.FromSeconds(5)
        });
    }
}
```

## src/BrimDeck.DesktopContracts/PanelControls.cs

[源文件](../../src/BrimDeck.DesktopContracts/PanelControls.cs)

```csharp
using BrimDeck.Core;
using BrimDeck.Core.Notices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace BrimDeck.DesktopContracts;

public interface IPanelControls
{
    PanelPalette Current { get; }
    FontFamily PanelFont { get; }
    bool HighContrast { get; }
    int Generation { get; }
    string Hex(string key);
    string Readable(string color, double contrast = PanelThemes.GraphicContrast);
    double Corner(double radius);
    string Primary => Hex("textPrimary");
    string Secondary => Hex("textSecondary");
    string Tertiary => Hex("textTertiary");
    string Fill => Hex("fill");
    string FillSelected => Hex("fillSelected");
    string Hairline => Hex("hairline");
    string Accent => Hex("accent");
    string Track => Hex("track");
    bool Animations { get; }
    void ShowMenu(Button anchor, ContextMenu menu);
    void ShowContextMenu(FrameworkElement anchor, ContextMenu menu, bool atPointer = true)
    {
        PrepareMenu(menu); menu.PlacementTarget = anchor;
        menu.Placement = atPointer ? System.Windows.Controls.Primitives.PlacementMode.MousePoint : System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }
    void CloseMenu();
    Style? MenuStyle(string name);
    void PrepareMenu(ContextMenu menu);
    Brush Brush(string color);
    TextBlock Line(string text, double size, string color, FontWeight? weight = null);
    TextBlock Words(string text, double size, double line, string color, FontWeight? weight = null, bool wrap = false);
    double Width(string text, double size, FontWeight? weight = null);
    string Mix(string under, string over, double share);
    string Tint(string color, double opacity);
    Button Bare(object face, string name, Action click, Action<bool, bool>? paint = null);
    Button Face(FrameworkElement child, string name, Action click, double height, double radius, Thickness padding);
    Button Segment(FrameworkElement child, string name, bool selected, Action click, Action<bool> brighten, double height, Thickness padding);
    Border Segments(IReadOnlyList<Button> items, int selected, int? from, bool animate);
    void PlaceCompactLabel(TextBlock label, double height, double scale, double dpi);
}

public sealed record PanelMarqueeOptions(string Text, double Width, double Height, double Font, double Edge,
    bool Scroll, Color? Backdrop, bool InkFade, double Baseline, bool Rested);
public interface IPanelMarquee
{
    FrameworkElement Element { get; }
    string Text { get; }
    event Action? Finished;
}

public interface IPanelPalette
{
    int Generation { get; }
    string Hex(string key);
    double Corner(double radius);
    Color ColorOf(string key);
    Color? MarqueeBackdrop { get; }
    bool InkFade { get; }
    string Primary => Hex("textPrimary");
    string Secondary => Hex("textSecondary");
    string Tertiary => Hex("textTertiary");
    string Accent => Hex("accent");
    string Reminder => Hex("reminder");
    string Hairline => Hex("hairline");
    string Fill => Hex("fill");
    string FillSelected => Hex("fillSelected");
    string Track => Hex("track");
}

// The panel supplies the same typography, popup animation, input and scrolling as its other pages.
public interface IPanelPresentation
{
    FontFamily PanelFont { get; }
    double InkRise { get; }
    Brush Brush(string color);
    double PixelsPerDip(Visual visual);
    void OwnHover(DependencyObject element);
    void Scroll(ScrollViewer viewer);
    void PopupText(FrameworkElement popup, DependencyObject? from);
    void Enter(UIElement content);
    void Enter(UIElement content, double opacity, double offset);
    void Leave(UIElement content, Action done);
    bool Animates(DependencyObject content);
    bool Animates(DeckSettings settings);
    void Glide(TranslateTransform target, double to);
    void Glide(FrameworkElement target, double to);
    IPanelMarquee Marquee(PanelMarqueeOptions options);
    double CompactMiddle(double height, double dpi);
    double CompactAbove(double middle, double font, double dpi);
    void PlaceCompact(TextBlock block, double baseline);
}
```

## src/BrimDeck.DesktopContracts/ReadingsDesktop.cs

[源文件](../../src/BrimDeck.DesktopContracts/ReadingsDesktop.cs)

```csharp
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.Core.Notices;

namespace BrimDeck.DesktopContracts;

public sealed record ReadingsEnvironment(Dispatcher Dispatcher, string DataDirectory,
    Func<string?, DeckSettings> Settings, Action<NoticeInput> Notify)
{
    public Action<List<DeviceChoice>>? AdoptDeviceChoices { get; init; }
}

public interface IMonitorDesktop
{
    void Bind(ReadingsEnvironment environment);
    IMonitorSampler Sampler { get; }
    int VisibleViews { get; }
    int SamplersCreated { get; }
    bool SystemHasBattery { get; }
    bool OnMains { get; }
    Reading<BatterySample> QuickBattery();
    SensorReport? ReadSensors();
    Task<IReadOnlyList<StorageDrive>> ListDrivesAsync();
    IReadOnlyList<GpuAdapter> ListAdapters();
    IReadOnlyList<SensorStop> Stops { get; }
    void Resume(SensorStop stop);
    event Action? StopsChanged;
}

public interface IMonitorSampler : IDisposable
{
    MonitorSnapshot? Latest { get; }
    bool Resting { get; }
    bool HoldProcesses { get; set; }
    GpuUsageSource GpuUsage { set; }
    TrafficPeriod TrafficPeriod { set; }
    SensorState CpuSensor { get; }
    SensorState GpuSensor { get; }
    SensorState DriveSensor { get; }
    SensorState StorageState { get; }
    int StorageCount { get; }
    SensorState PowerSensor { get; }
    SensorState BatterySensor { get; }
    SensorState FramesSensor { get; }
    event Action<MonitorSnapshot>? Updated;
    event Action<string, string>? GpuKeyUpgraded;
    void SetDemand(bool wanted, int intervalSeconds, bool processes, bool immediate = false);
    void SetReads(bool cpu, bool memory, bool network);
    void SetExtras(bool temperatures, bool storage, bool driveTemperatures, bool power = false, bool battery = false, bool frames = false, bool gpu = false);
    void UsePlan(MemoryPlan plan);
    void Warm();
    void ShowGpuChoice();
}

public interface IDevicesDesktop
{
    void Bind(ReadingsEnvironment environment);
    IDeviceBatteries Batteries { get; }
    int VisibleViews { get; }
    int CollectorsCreated { get; }
    void ClearPace();
    void SavePace();
    bool Stopped(string hardware);
    void Resume(string hardware);
}

public interface IDeviceBatteries : IDisposable
{
    IReadOnlyList<DeviceBattery> All { get; }
    IReadOnlyList<DeviceBattery> Showing { get; }
    bool Settled { get; }
    BrimDeck.Native.DeviceDemand Demand { get; }
    event Action? Changed;
    void UsePlan(MemoryPlan plan);
    void SetDemand(BrimDeck.Native.DeviceDemand demand);
    void Refresh();
}
```

## src/BrimDeck.DesktopContracts/ShelfDesktop.cs

[源文件](../../src/BrimDeck.DesktopContracts/ShelfDesktop.cs)

```csharp
using BrimDeck.Core;
using BrimDeck.Core.ClipboardSync;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace BrimDeck.DesktopContracts;

public enum PasteResult { Pasted, Copied, Elevated, Busy }

public interface IDesktopFileShare
{
    string Label { get; }
    bool Available { get; }
    bool HasOpenShare => false;
    string? ReceiveLabel => null;
    void ReceiveFiles(Window? owner) { }
    void Share(Window? owner, IReadOnlyList<string> paths);
}

public sealed record ClipCopy(string Text, string Html, string Rtf, byte[]? Png, int PixelWidth,
    int PixelHeight, string Source, string SourcePath = "");

public interface IClipboardListener : IDisposable
{
    void IgnoreCurrent();
}

public interface IPasteTarget : IDisposable
{
    nint Foreground { get; }
    nint PreviousForeground { get; }
    bool IsOther(nint window);
    bool HasMoreRights(nint window);
    bool Activate(nint window);
    bool ModifiersDown { get; }
    bool SendPaste();
    Task<bool> PasteElevatedAsync(nint window);
}

public interface IShelfPlatform : IDisposable
{
    bool Put(DataObject data);
    void Paste(nint target, Action<PasteResult> done);
    bool ReleaseFileIcons();
}

public sealed record ShelfEnvironment(string Directory, Dispatcher Dispatcher, Func<DeckSettings> Settings,
    Func<IShelfPlatform> Platform, Func<bool> Exiting, bool Resume)
{
    public Func<int, (string Name, string Path)> IdentifyProcess { get; init; } = _ => ("", "");
    public Func<IDesktopFileShare?> FileShare { get; init; } = () => null;
    public Func<Action<ClipCopy>, Func<string, bool>, IClipboardListener>? Listen { get; init; }
}

public interface IShelfDesktop
{
    IShelfWorkspace? Workspace { get; }
    IShelfWorkspace Bind(ShelfEnvironment environment);
}

// One instance per activation. Both local history and sync obtain their copies from one listener.
public interface IShelfWorkspace
{
    ShelfData Data { get; }
    long? FileSize(string path);
    void ShowFileIcon(Window window, System.Windows.Controls.Image image, string path);
    Guid? ClipTab { get; }
    Guid? FileTab { get; }
    nint TypingTarget { get; set; }
    bool Watching { get; }
    uint ClipboardSequence { get; }
    event Action? Changed;
    event Action? TabChanged;
    void Apply(DeckSettings settings);
    IDisposable Watch(Action<ClipCopy> copied);
    void AcceptRemoteText(string text, string source, string html = "");
    bool AcceptRemoteImage(LanPng png, BitmapSource image, string source);
    void ShowTab(ShelfSide side, Guid? category);
    void Raise();
    void Edited();
    void Remove(IEnumerable<ClipEntry> entries, bool raise = true);
    void AddFiles(IEnumerable<string> paths, Guid? category);
    void RemoveFiles(IEnumerable<TransferFile> files);
    byte[]? PictureBytes(Guid id);
    BitmapSource? Picture(Guid id, int decodeWidth = 0);
    BitmapSource? Thumb(Guid id, int width, Action<BitmapSource?> arrived);
    string? PictureFile(ClipEntry entry);
    void DropRich(Guid id);
    bool Rest();
    void QueueSave();
    void Save(bool wait = false);
    DataObject ClipData(ClipEntry entry, bool plain = false);
    bool Put(DataObject data);
    void Paste(DataObject data, Action<PasteResult> done);
}
```

## src/BrimDeck.DesktopContracts/WeatherDesktop.cs

[源文件](../../src/BrimDeck.DesktopContracts/WeatherDesktop.cs)

```csharp
using BrimDeck.Core;
using BrimDeck.Core.Notices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace BrimDeck.DesktopContracts;

public sealed record WeatherSelection(City? City, string Source, string Host, int Generation);
public sealed record WeatherReading(string Name, double Temperature, double? Feels, int? Code, bool Day, DateTimeOffset At);
public interface IWeatherLease : IDisposable
{
    WeatherSelection Key { get; }
    WeatherReading? Latest { get; }
    bool Stale { get; }
}

// Compatibility surface for the existing desktop weather views. All getters are evaluated on
// the UI dispatcher so a change of profile or look takes effect without rebuilding the plugin.
public sealed record WeatherEnvironment(Func<City?> SelectedCity, Func<WeatherSettings> Preferences,
    Func<MemoryMode> MemoryMode, Func<bool> ShowBadge, Func<bool> ShowPage, Func<bool> ShowAlerts, Action<NoticeInput> Post)
{
    public string? DataDirectory { get; init; }
    public Func<bool> BackgroundEnabled { get; init; } = () => false;
    public Func<string?, IWeatherViewHost>? ViewHost { get; init; }
}

// Presentation services of a panel. They keep the same font, controls, menu placement and
// contrast as its other pages, including when a different profile is shown on each display.
public interface IWeatherViewHost
{
    IPanelControls Controls { get; }
    bool Offline { get; }
    WeatherSettings Preferences { get; }
    List<City> Cities { get; }
    int Selected { get; set; }
    void Save();
    void OpenSettings(bool addCity = false);
}

public interface IWeatherPage
{
    FrameworkElement Element { get; }
    void Render(double panelWidth, double panelHeight, double width, double height);
    void Cancel();
    void Show(bool force = false);
    void ReloadSettings();
}

public interface IWeatherDesktop
{
    IWeatherViewHost Panel(string? profile);
    void Bind(WeatherEnvironment environment);
    IWeatherPage CreatePage(IWeatherViewHost host);
    FrameworkElement CreateBadge(IWeatherViewHost host, WeatherReading reading, double scale, double dpi);
    IWeatherLease Acquire(WeatherSelection key, Action changed);
    WeatherReading? Preview(WeatherSelection key);
    void Wake();
    void LocatedAt(City city);
    bool Located { get; }
    bool LocatedByWindows { get; }
    string AutoKey { get; }
    bool TrySnapshot(string key, out WeatherSnapshot snapshot);
    void SaveSnapshot(string key, WeatherSnapshot snapshot, string? autoKey);
    int SourceGeneration { get; }
    HeFengCheck SourceStatus { get; }
    event Action<HeFengCheck>? SourceStatusChanged;
    void InvalidateSource();
    Task<HeFengCheck> ProbeAsync(WeatherSettings settings, CancellationToken token);
    Task<PlaceAnswer> SearchAsync(string words, CancellationToken token);
    Task<Place?> ResolveAsync(Place place, CancellationToken token);
    void ReleaseCachedSnapshots(bool includeSourceCache = false);
    Task<City?> LocateAsync(WeatherSettings settings, CancellationToken token);
    Task<(WeatherSnapshot Snapshot, bool Fresh)> ReadAsync(City city, WeatherSettings settings, string source,
        CancellationToken token, Action<WeatherSnapshot>? progress);
}
```

## src/BrimDeck.Core/ProviderSecrets.cs

[源文件](../../src/BrimDeck.Core/ProviderSecrets.cs)

```csharp
namespace BrimDeck.Core;

public interface IProviderSecrets
{
    string Read(Guid instanceId);
    void Write(Guid instanceId, string secret);
    void Delete(Guid instanceId);
}
```

## src/BrimDeck.Core/ThemeChoices.cs

[源文件](../../src/BrimDeck.Core/ThemeChoices.cs)

```csharp
using System.Text.Json;
using System.Text.Json.Nodes;
using JsonValueNode = System.Text.Json.Nodes.JsonValue;
using System.Text.Json.Serialization;

namespace BrimDeck.Core;

// A saved theme keeps its extension fields verbatim, including fields written by absent or newer packages.
[JsonConverter(typeof(ThemeChoices.Converter))]
public sealed class ThemeChoices
{
    private JsonObject _values = new();
    public sealed class AppColors
    {
        public string Theme { get; set; } = "";
        public string Warning { get; set; } = "";
        public string Critical { get; set; } = "";
    }

    public bool Contains(string key) => _values.ContainsKey(key);

    public T Get<T>(string key, Func<T> initial)
    {
        if (_values[key] is JsonValueNode value && value.TryGetValue<T>(out var cached)) return cached;
        var result = _values[key] is { } stored ? stored.Deserialize<T>() : initial();
        if (result == null) result = initial();
        if (!typeof(T).IsValueType && typeof(T) != typeof(string)) Set(key, result);
        return result!;
    }
    public void Set<T>(string key, T value) => _values[key] = JsonValueNode.Create(value);

    // Flat theme files used these names before plugin preferences. Their accessors remain source-compatible.
    public Dictionary<string, AppColors> Apps { get => Get(nameof(Apps), static () => new Dictionary<string, AppColors>()); set => Set(nameof(Apps), value); }
    public ClockStyle ClockStyle { get => Get(nameof(ClockStyle), static () => ClockStyle.Minimal); set => Set(nameof(ClockStyle), value); }
    public ClockColor ClockColor { get => Get(nameof(ClockColor), static () => ClockColor.White); set => Set(nameof(ClockColor), value); }
    public string ClockCustomColor { get => Get(nameof(ClockCustomColor), static () => ClockColors.DefaultCustom); set => Set(nameof(ClockCustomColor), value); }
    public List<string> ClockGradient { get => Get(nameof(ClockGradient), static () => new List<string>()); set => Set(nameof(ClockGradient), value); }

    public ThemeChoices Copy() => new() { _values = (JsonObject)_values.DeepClone() };
    public static ThemeChoices From(DeckSettings settings)
    {
        var row = new ThemeChoices();
        foreach (var participant in settings.ThemeParticipants) participant.Capture(settings, row);
        return row;
    }

    public void ApplyTo(DeckSettings settings)
    {
        foreach (var participant in settings.ThemeParticipants) participant.Restore(settings, this);
    }

    public sealed class Converter : JsonConverter<ThemeChoices>
    {
        public override ThemeChoices Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
            new() { _values = JsonNode.Parse(ref reader) as JsonObject ?? throw new JsonException("Expected a theme preferences object.") };
        public override void Write(Utf8JsonWriter writer, ThemeChoices value, JsonSerializerOptions options) => value._values.WriteTo(writer, options);
    }
}

public interface IThemePreferencesProvider
{
    IThemePreferences ThemePreferences { get; }
}

public interface IThemePreferences
{
    void Capture(DeckSettings settings, ThemeChoices row);
    bool Restore(DeckSettings settings, ThemeChoices row);
    void Match(DeckSettings settings, PanelPalette palette, PanelPalette? previous);
    void RestoreShared(DeckSettings settings, ThemeChoices row, bool clearMissing) { }
    bool PaletteChanged(DeckSettings settings, PanelPalette previous, PanelPalette next) => false;
}

public sealed partial class DeckSettings
{
    internal Func<IEnumerable<IThemePreferences>>? ActiveThemePreferences { get; set; }
    internal IEnumerable<IThemePreferences> ThemeParticipants => ActiveThemePreferences?.Invoke() ?? [];
}

public static partial class PanelThemes
{
    internal static void SaveChoices(DeckSettings target, DeckSettings source, string theme)
    {
        foreach (var participant in source.ThemeParticipants)
        {
            if (!target.ThemeChoices.TryGetValue(theme, out var row)) target.ThemeChoices[theme] = row = new();
            participant.Capture(source, row);
        }
    }

    internal static void RestoreShared(DeckSettings target, ThemeChoices row, bool clearMissing)
    {
        foreach (var participant in target.ThemeParticipants) participant.RestoreShared(target, row, clearMissing);
    }

    public static void SwitchTheme(DeckSettings settings, string from, PanelPalette? previous, string to, PanelPalette next)
    {
        from = NormalizeId(from); to = NormalizeId(to);
        settings.PanelTheme = to;
        if (from == to) return;
        SaveChoices(settings, settings, from);
        settings.ThemeChoices.TryGetValue(to, out var saved);
        foreach (var participant in settings.ThemeParticipants)
            if (saved is null || !participant.Restore(settings, saved)) participant.Match(settings, next, previous);
    }

    public static void ForgetTheme(DeckSettings settings, string id) => settings.ThemeChoices.Remove(NormalizeId(id));
}
```

## src/BrimDeck.Core/Agenda/IAgendaBook.cs

[源文件](../../src/BrimDeck.Core/Agenda/IAgendaBook.cs)

```csharp
namespace BrimDeck.Core.Agenda;

// What an item added from one notice became (AgendaBook.FromNotice): the notices page shows "已加入" and undoes it with these.
public sealed record AgendaFromNotice(IReadOnlyList<AgendaEvent> Events, IReadOnlyList<AgendaTodo> Todos)
{
    public bool Any => Events.Count > 0 || Todos.Count > 0;
}

// How much AgendaBook.Import took in: the events and to-dos added, and the days whose note was added or added to.
public sealed record AgendaImport(int Events, int Todos, int Notes)
{
    public bool Any => Events > 0 || Todos > 0 || Notes > 0;
}

// The planner's data and every change to it. Items are records: a change replaces one with an updated copy, keeping its Id.
// Each change that does something raises Changed once (AgendaCenter saves and redraws on it); a change that is refused or
// changes nothing returns null or false and raises nothing. Used on one thread only.
public interface IAgendaBook
{
    IReadOnlyList<AgendaEvent> Events { get; }
    IReadOnlyList<AgendaTodo> Todos { get; }
    IReadOnlyDictionary<DateOnly, string> Notes { get; }
    int Revision { get; }
    DateTime? RemindedTo { get; set; }
    event Action? Changed;
    AgendaData Snapshot();
    void Load(AgendaData data);
    void MergeLoaded(AgendaData file);
    AgendaImport Import(AgendaData other);
    AgendaEvent? FindEvent(string id);
    AgendaTodo? FindTodo(string id);
    string? Note(DateOnly day);
    AgendaEvent? AddEvent(string title, DateTime start, DateTime? end, bool allDay, DateTime now, string? detail = null, AgendaSource? source = null, AgendaRepeat repeat = AgendaRepeat.None, int? remind = null);
    AgendaEvent? UpdateEvent(string id, string title, DateTime start, DateTime? end, bool allDay, string? detail, AgendaRepeat? repeat = null);
    AgendaEvent? UpdateEvent(string id, string title, DateTime start, DateTime? end, bool allDay, string? detail, AgendaRepeat? repeat, int? remind);
    AgendaEvent? SkipOccurrence(string id, DateOnly day);
    AgendaEvent? EndBefore(string id, DateOnly day);
    AgendaEvent? RemoveEvent(string id);
    AgendaTodo? AddTodo(string text, DateOnly? day, DateTime now, DateOnly? due = null, AgendaSource? source = null);
    AgendaTodo? SetDone(string id, bool done, DateTime now);
    AgendaTodo? SetTodoText(string id, string text);
    AgendaTodo? SetDue(string id, DateOnly? due);
    AgendaTodo? SetTodoDay(string id, DateOnly? day);
    AgendaTodo? RemoveTodo(string id);
    int MoveToToday(DateOnly today);
    bool SetNote(DateOnly day, string? text);
    AgendaEvent? TodoToEvent(string todoId, DateTime start, DateTime? end, bool allDay, string? detail = null, AgendaRepeat repeat = AgendaRepeat.None, int? remind = null);
    AgendaTodo? EventToTodo(string eventId, DateOnly? day);
    bool Restore(AgendaEvent item);
    bool Restore(AgendaTodo item);
    AgendaFromNotice FromNotice(string noticeId);
    int RemoveFromNotice(string noticeId);
    IReadOnlyList<AgendaSegment> Segments(DateOnly day);
    AgendaTodoDay TodosOf(DateOnly day, DateOnly today);
    AgendaCounts Counts(DateOnly day, DateOnly today);
    IReadOnlyList<AgendaDayMark> Marks(DateOnly first, int count);
}
```

## src/BrimDeck.Core/Notices/NoticeInbox.cs

[源文件](../../src/BrimDeck.Core/Notices/NoticeInbox.cs)

```csharp
namespace BrimDeck.Core.Notices;

public enum NoticeReceipt { Accepted, Updated, Duplicate, Filtered }

// What Receive did. Present asks for the notice to be shown as it arrives; an update that only moves a task's progress
// does not, and refreshes a notice that is already shown instead.
public sealed record NoticeOutcome(NoticeReceipt Receipt, Notice? Notice, bool Present, string? Reason = null);

public interface INoticeInbox
{
    IReadOnlyList<Notice> Notices { get; }
    Notice? Find(string id);
    Notice? FindInstance(string instanceKey);
    void MarkViewed(string id);
}
```

## src/BrimDeck.PluginSdk/PackageArchive.cs

[源文件](../../src/BrimDeck.PluginSdk/PackageArchive.cs)

~~~csharp
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace BrimDeck.PluginSdk;

public sealed record VerifiedPackage(PluginManifest Manifest, string Digest, byte[] Bytes);

public static class PackageArchive
{
    public static PluginManifest Preview(byte[] bytes)
    {
        if (bytes.LongLength > PluginLimits.PackageBytes) throw new PluginException("package-too-large", "Package exceeds 128 MiB.");
        using var input = new MemoryStream(bytes, false);
        using var zip = new ZipArchive(input, ZipArchiveMode.Read);
        if (zip.Entries.Count > PluginLimits.FileCount) throw new PluginException("package-too-large", "Too many ZIP entries.");
        var manifests = zip.Entries.Where(e => e.FullName.Equals("plugin.json", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (manifests.Length != 1 || manifests[0].FullName != "plugin.json") throw new PluginException("invalid-manifest", "Expected one plugin.json at package root.");
        return PluginManifest.Parse(Read(manifests[0], PluginLimits.ManifestBytes));
    }

    public static VerifiedPackage Verify(byte[] bytes)
    {
        var manifest = Preview(bytes);
        if (!manifest.Files.ContainsKey(manifest.Entry)) throw new PluginException("missing-entry", "Entry is absent from the inventory.");
        using var input = new MemoryStream(bytes, false);
        using var zip = new ZipArchive(input, ZipArchiveMode.Read);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        foreach (var entry in zip.Entries)
        {
            PackagePath.Validate(entry.FullName);
            if (!seen.Add(entry.FullName)) throw new PluginException("duplicate-path", "Duplicate ZIP entry.");
            int type = (entry.ExternalAttributes >> 16) & 0xf000;
            if (type == 0xa000 || (entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0)
                throw new PluginException("invalid-path", "Links and reparse points are not allowed.");
            total = checked(total + entry.Length);
            if (total > PluginLimits.ExpandedBytes) throw new PluginException("package-too-large", "Expanded package exceeds 512 MiB.");
            if (entry.FullName == "plugin.json") continue;
            if (!manifest.Files.TryGetValue(entry.FullName, out var file) || entry.Length != file.Length)
                throw new PluginException("inventory-mismatch", "ZIP entry does not match the inventory.");
            var data = Read(entry, file.Length);
            if (Convert.ToHexStringLower(SHA256.HashData(data)) != file.Sha256)
                throw new PluginException("digest-mismatch", "Package file hash does not match the inventory.");
        }
        if (seen.Count != manifest.Files.Count + 1) throw new PluginException("inventory-mismatch", "Inventory contains missing files.");
        return new(manifest, Convert.ToHexStringLower(SHA256.HashData(bytes)), bytes.ToArray());
    }

    public static void Pack(PluginManifest manifest, string payload, string output)
    {
        manifest.Validate();
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(payload));
        var destination = Path.GetFullPath(output);
        if (destination.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new PluginException("invalid-path", "Output must be outside the payload directory.");
        var inventory = new Dictionary<string, PackageFile>(StringComparer.Ordinal);
        var contents = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        void Collect(string directory)
        {
            if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0) throw new PluginException("invalid-path", "Payload contains a linked directory.");
            foreach (var path in Directory.EnumerateFileSystemEntries(directory))
            {
                var attributes = File.GetAttributes(path);
                if ((attributes & FileAttributes.ReparsePoint) != 0) throw new PluginException("invalid-path", "Payload contains a link.");
                if ((attributes & FileAttributes.Directory) != 0) { Collect(path); continue; }
                string relative = Path.GetRelativePath(root, path).Replace('\\', '/');
                PackagePath.Validate(relative);
                string name = Path.GetFileName(path).ToLowerInvariant();
                if (name == "plugin.json" || name == "config.json" || name == "secrets.dat" || name.StartsWith(".env") ||
                    name.EndsWith(".user") || name.EndsWith(".pfx") || name.EndsWith(".pem") || name.EndsWith(".key") || name.StartsWith("appsettings"))
                    throw new PluginException("private-file", "Remove local configuration or credentials from the publish directory: " + relative);
                total = checked(total + new FileInfo(path).Length);
                if (total > PluginLimits.ExpandedBytes || contents.Count >= PluginLimits.FileCount - 1)
                    throw new PluginException("package-too-large", "Payload exceeds package limits.");
                var bytes = File.ReadAllBytes(path);
                if (!contents.TryAdd(relative, bytes)) throw new PluginException("duplicate-path", "Payload has Windows path aliases.");
                inventory.Add(relative, new(bytes.LongLength, Convert.ToHexStringLower(SHA256.HashData(bytes))));
            }
        }
        Collect(root);
        if (!inventory.ContainsKey(manifest.Entry)) throw new PluginException("missing-entry", "Entry executable is missing.");
        var packaged = manifest with { Files = inventory };
        packaged.Validate();
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, true))
        {
            using (var target = zip.CreateEntry("plugin.json").Open()) JsonSerializer.Serialize(target, packaged, PluginJson.Options);
            foreach (var (path, bytes) in contents.OrderBy(p => p.Key, StringComparer.Ordinal))
            { using var target = zip.CreateEntry(path, CompressionLevel.Optimal).Open(); target.Write(bytes); }
        }
        var archive = buffer.ToArray();
        Verify(archive);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        File.WriteAllBytes(destination, archive);
    }

    private static byte[] Read(ZipArchiveEntry entry, long maximum)
    {
        if (entry.Length > maximum || entry.Length > int.MaxValue) throw new PluginException("package-too-large", "ZIP entry exceeds its limit.");
        using var source = entry.Open();
        var bytes = new byte[(int)entry.Length];
        source.ReadExactly(bytes);
        if (source.ReadByte() != -1) throw new PluginException("inventory-mismatch", "ZIP entry expands beyond its declared length.");
        return bytes;
    }
}
~~~

## src/BrimDeck.PluginSdk/PluginManifest.cs

[源文件](../../src/BrimDeck.PluginSdk/PluginManifest.cs)

~~~csharp
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace BrimDeck.PluginSdk;

public static class PluginJson
{
    public static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = false,
        MaxDepth = 32,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
    };
}

public sealed class PluginException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

public static class PluginLimits
{
    public const int Protocol = 1;
    public const int ManifestBytes = 256 * 1024;
    public const int MessageBytes = 1024 * 1024;
    public const long PackageBytes = 128 * 1024 * 1024;
    public const long ExpandedBytes = 512 * 1024 * 1024;
    public const int FileCount = 4096;
    public const int Contributions = 128;
    public const int Controls = 256;
}

public sealed record ProtocolRange(int Min, int Max);
public sealed record PackageFile(long Length, string Sha256);
public sealed record PluginContribution
{
    public required string Kind { get; init; }
    public required string Id { get; init; }
    public required string Title { get; init; }
    public string? NavigationIcon { get; init; }
    public string? Gesture { get; init; }
    public string? Page { get; init; }
    public string? Layout { get; init; }
    public PluginViewDescriptor? View { get; init; }
    public PluginControl[]? Controls { get; init; }
}

// Columns and groups contain children; leaf controls use value/items. IDs are page-local.
public sealed record PluginControl
{
    public required string Id { get; init; }
    public required string Kind { get; init; }
    public string? Label { get; init; }
    public string? Value { get; init; }
    public string[]? Items { get; init; }
    public PluginControl[]? Children { get; init; }
    public bool Multiline { get; init; }
    public bool Secret { get; init; }
    public string? Gesture { get; init; }
    public string? Variant { get; init; }
    public string? Icon { get; init; }
    public string? LabelMode { get; init; }
    public string? Description { get; init; }
    public string? Placeholder { get; init; }
    public string? Alignment { get; init; }
}

public sealed record PluginManifest
{
    public required string Id { get; init; }
    public required string Version { get; init; }
    public required string Name { get; init; }
    public required string Author { get; init; }
    public required ProtocolRange Protocol { get; init; }
    public required string Entry { get; init; }
    public required PluginContribution[] Contributions { get; init; }
    public string[]? RequiredFeatures { get; init; }
    public Dictionary<string, PackageFile> Files { get; init; } = new(StringComparer.Ordinal);

    public static PluginManifest Parse(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length > PluginLimits.ManifestBytes) throw new PluginException("manifest-too-large", "Manifest exceeds 256 KiB.");
        PluginManifest result;
        try { result = JsonSerializer.Deserialize<PluginManifest>(bytes, PluginJson.Options) ?? throw new JsonException(); }
        catch (JsonException) { throw new PluginException("invalid-manifest", "Manifest is missing required fields or contains invalid JSON."); }
        result.Validate();
        return result;
    }

    public void Validate()
    {
        ValidateId(Id);
        if (!System.Version.TryParse(Version, out var version) || version.Build < 0 || version.Revision >= 0 ||
            string.IsNullOrWhiteSpace(Name) || Name.Length > 128 || string.IsNullOrWhiteSpace(Author) || Author.Length > 128 ||
            Protocol is null || Contributions is null || Files is null)
            throw new PluginException("invalid-manifest", "Expected a three-component version, name, author, protocol and contributions.");
        if (Protocol.Min < 1 || Protocol.Min > PluginLimits.Protocol || Protocol.Max < PluginLimits.Protocol || Protocol.Max < Protocol.Min)
            throw new PluginException("incompatible-protocol", "This host supports protocol 1.");
        if (RequiredFeatures?.Any(feature => feature is not ("declarative-ui-v2" or "custom-webview-v1")) == true)
            throw new PluginException("unsupported-feature", "Unknown required protocol feature.");
        bool presentation = RequiredFeatures?.Contains("declarative-ui-v2", StringComparer.Ordinal) == true;
        PackagePath.Validate(Entry);
        if (!Entry.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) throw new PluginException("missing-entry", "Entry must be a Windows executable.");
        if (Contributions.Length > PluginLimits.Contributions) throw new PluginException("invalid-manifest", "Too many contributions.");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in Contributions)
        {
            if (item is null) throw new PluginException("invalid-manifest", "Null contribution.");
            ValidateId(item.Id);
            if (!ids.Add(item.Id)) throw new PluginException("duplicate-id", "Duplicate contribution ID.");
            if (!item.Id.StartsWith(Id + ".", StringComparison.Ordinal) || string.IsNullOrWhiteSpace(item.Title) || item.Title.Length > 128 ||
                item.Kind is not ("page" or "compact" or "settings" or "command" or "hotkey"))
                throw new PluginException("invalid-manifest", "Invalid contribution kind, title or ownership.");
            if (item.NavigationIcon is not null && (item.Kind != "page" || item.NavigationIcon != "languages"))
                throw new PluginException("invalid-manifest", "Unsupported page navigation icon.");
            var controls = new HashSet<string>(StringComparer.Ordinal);
            if (item.View is { } view)
            {
                if (view.Type is not ("web" or "declarative") || view.BridgeVersion != 1 || item.Kind is not ("page" or "settings"))
                    throw new PluginException("invalid-manifest", "Unsupported view descriptor.");
                if(view.PreferredWidth is{} width&&(!double.IsFinite(width)||width<320||width>1200)||
                    view.PreferredHeight is{} height&&(!double.IsFinite(height)||height<160||height>900))
                    throw new PluginException("invalid-manifest","Custom view preferred size is outside host bounds.");
                if (view.Type == "web")
                {
                    if (RequiredFeatures?.Contains("custom-webview-v1", StringComparer.Ordinal) != true ||
                        item.Controls is { Length: > 0 } || item.Layout is not null || view.Entry is null)
                        throw new PluginException("invalid-manifest", "Web views require their feature, entry and exclusive layout channel.");
                    PackagePath.Validate(view.Entry);
                    if (Files.Count > 0 && !Files.ContainsKey(view.Entry)) throw new PluginException("missing-view-entry", "Web entry is absent from the package inventory.");
                }
                else if (view.Entry is not null) throw new PluginException("invalid-manifest", "Declarative views have no web entry.");
            }
            if (item.Layout is not (null or "flow" or "split-editor" or "settings-form") ||
                item.Layout is not null && (!presentation || item.Kind is not ("page" or "settings")))
                throw new PluginException("invalid-manifest", "Invalid layout or missing declarative-ui-v2 feature.");
            void Visit(IEnumerable<PluginControl> list, int depth)
            {
                if (depth > 8) throw new PluginException("invalid-manifest", "Control nesting exceeds eight levels.");
                foreach (var control in list)
                {
                    if (control is null || string.IsNullOrWhiteSpace(control.Id) || control.Id.Length > 128 || !controls.Add(control.Id) || controls.Count > PluginLimits.Controls ||
                        control.Kind is not ("columns" or "group" or "row" or "input" or "output" or "select" or "button" or "status"))
                        throw new PluginException("invalid-manifest", "Invalid, duplicate or excessive controls.");
                    ValidatePresentation(control, presentation);
                    if (control.Children is { } children) Visit(children, depth + 1);
                }
            }
            Visit(item.Controls ?? [], 0);
        }
        foreach (var item in Contributions)
            if (item.Page is { } page && !Contributions.Any(c => c.Id == page && c.Kind == "page"))
                throw new PluginException("invalid-manifest", "Page target must be owned by this package.");
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (path, file) in Files)
        {
            PackagePath.Validate(path);
            if (!paths.Add(path) || path.Equals("plugin.json", StringComparison.OrdinalIgnoreCase) || file is null ||
                file.Length < 0 || file.Length > PluginLimits.ExpandedBytes || !Regex.IsMatch(file.Sha256 ?? "", "^[a-f0-9]{64}$"))
                throw new PluginException("invalid-manifest", "Invalid package file inventory.");
        }
    }

    private static void ValidatePresentation(PluginControl control, bool feature)
    {
        bool extended = control.Kind == "row" || control.Variant is not null || control.Icon is not null ||
            control.LabelMode is not null || control.Description is not null || control.Placeholder is not null || control.Alignment is not null;
        if (extended && !feature) throw new PluginException("invalid-manifest", "Presentation fields require declarative-ui-v2.");
        bool validVariant = control.Variant switch
        {
            null or "default" => true,
            "toolbar" or "trailing" or "field-row" => control.Kind == "row",
            "icon" => control.Kind == "button" && control.Icon is not null,
            "icon-badge" => control.Kind == "group" && control.Icon is not null &&
                control.Children is { Length: 1 } children && children[0] is { Kind: "status", Variant: "dot" },
            "dot" => control.Kind == "status",
            "editor" => control.Kind is "input" or "output" && !control.Secret,
            "section" => control.Kind == "group",
            "hotkey" => control.Kind == "input" && !control.Secret && !control.Multiline,
            _ => false
        };
        if (!validVariant || control.LabelMode is not (null or "visible" or "accessible") ||
            control.Icon is not null && control.Kind != "button" && !(control.Kind == "group" && control.Variant == "icon-badge") ||
            control.Alignment is not (null or "start" or "end" or "stretch") ||
            control.Icon is not (null or "languages" or "arrow-right-left" or "copy" or "scan-text" or "settings-2" or "eye" or "eye-off" or "radar" or "plug-zap" or "shield-check") ||
            control.Kind == "row" && control.Children is null)
            throw new PluginException("invalid-manifest", "Invalid presentation field or control variant combination.");
    }

    public static void ValidateId(string id)
    {
        if (id is null || id.Length > 128 || !Regex.IsMatch(id, "^[a-z][a-z0-9]*(?:[.-][a-z0-9]+)+$"))
            throw new PluginException("invalid-id", "IDs must be lowercase dotted names.");
        PackagePath.Validate(id);
    }
}

public static class PackagePath
{
    public static void Validate(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Length > 240 || path.Contains('\\') || path.StartsWith('/') ||
            path.Split('/').Any(segment => segment.Length == 0 || segment is "." or ".." || segment.EndsWith('.') || segment.EndsWith(' ') ||
                segment.Any(c => c < 32 || "<>:\"|?*".Contains(c)) ||
                Regex.IsMatch(segment.Split('.')[0], "^(CON|PRN|AUX|NUL|COM[0-9¹²³]|LPT[0-9¹²³])$", RegexOptions.IgnoreCase)))
            throw new PluginException("invalid-path", "Package path is not a canonical Windows relative path.");
    }
}
~~~

## src/BrimDeck.PluginSdk/PluginProcess.cs

[源文件](../../src/BrimDeck.PluginSdk/PluginProcess.cs)

~~~csharp
using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BrimDeck.PluginSdk;

public sealed record PluginPageEvent(string ContributionId, string PageInstanceId, string Event,
    string? ControlId = null, string? Value = null, long Generation = 0);
public sealed record PluginControlUpdate(string Id, string? Value = null, bool Append = false, bool? Enabled = null)
{
    public string? Tone { get; init; }
    public bool? Visible { get; init; }
}

public abstract class PluginBase
{
    public virtual Task InitializeAsync(PluginContext context, CancellationToken cancellation) => Task.CompletedTask;
    public virtual Task<JsonNode?> ExecuteAsync(string command, JsonNode? arguments, CancellationToken cancellation) => Task.FromResult<JsonNode?>(null);
    public virtual Task PageAsync(PluginPageEvent page, CancellationToken cancellation) => Task.CompletedTask;
    public virtual Task ViewAsync(PluginViewEvent view, CancellationToken cancellation) => Task.CompletedTask;
    public virtual Task StopAsync() => Task.CompletedTask;
}

public sealed partial class PluginContext
{
    private readonly Func<string, JsonNode?, CancellationToken, Task<JsonNode?>> _request;
    private readonly Func<PluginMessage, CancellationToken, Task> _send;
    private sealed class PageState
    { public JsonObject Values = new(), Enabled = new(), Tones = new(), Visible = new(); public long Sequence, Generation; }
    private readonly Dictionary<string, PageState> _pages = [];
    private readonly SemaphoreSlim _updates = new(1);
    internal PluginContext(Func<string, JsonNode?, CancellationToken, Task<JsonNode?>> request, Func<PluginMessage, CancellationToken, Task> send)
    { _request = request; _send = send; }

    public async Task<JsonObject> ReadSettingsAsync(CancellationToken cancellation = default) =>
        await _request("settings-read", null, cancellation) as JsonObject ?? new();
    public Task WriteSettingsAsync(JsonObject value, CancellationToken cancellation = default) => _request("settings-write", value, cancellation);
    public async Task<string?> ReadCredentialAsync(string key, CancellationToken cancellation = default) =>
        (await _request("credential-read", new JsonObject { ["key"] = key }, cancellation))?.GetValue<string>();
    public Task WriteCredentialAsync(string key, string? value, CancellationToken cancellation = default) =>
        _request("credential-write", new JsonObject { ["key"] = key, ["value"] = value }, cancellation);
    public Task LogAsync(string category, string diagnosticId, CancellationToken cancellation = default) =>
        _request("log", new JsonObject { ["category"] = category, ["diagnosticId"] = diagnosticId }, cancellation);
    public Task ShowPageAsync(string contributionId, string? focusControl = null, CancellationToken cancellation = default) =>
        _request("show-page", new JsonObject { ["id"] = contributionId, ["focus"] = focusControl }, cancellation);
    public Task TogglePageAsync(string contributionId, CancellationToken cancellation = default) =>
        _request("show-page", new JsonObject { ["id"] = contributionId, ["toggle"] = true }, cancellation);
    public Task ShowSettingsAsync(string contributionId, CancellationToken cancellation = default) =>
        _request("show-settings", new JsonObject { ["id"] = contributionId }, cancellation);
    public Task CopyAsync(string text, CancellationToken cancellation = default) => _request("clipboard-write", JsonValue.Create(text), cancellation);

    public async Task UpdateAsync(string pageInstanceId, long generation, IEnumerable<PluginControlUpdate> controls, CancellationToken cancellation = default)
    {
        var changes = controls.ToArray();
        if (changes.Length > PluginLimits.Controls || changes.Any(change => string.IsNullOrWhiteSpace(change.Id) ||
            change.Tone is not (null or "neutral" or "positive" or "negative" or "muted")))
            throw new PluginException("invalid-message", "Invalid presentation update.");
        await _updates.WaitAsync(cancellation);
        try
        {
            long sequence;
            lock (_pages)
            {
                var page = GetPage(pageInstanceId);
                if (generation < page.Generation) return;
                page.Generation = generation;
                foreach (var change in changes)
                {
                    if (change.Value is { } value) page.Values[change.Id] = change.Append ? (page.Values[change.Id]?.GetValue<string>() ?? "") + value : value;
                    if (change.Enabled is { } enabled) page.Enabled[change.Id] = enabled;
                    if (change.Tone is { } tone) page.Tones[change.Id] = tone;
                    if (change.Visible is { } visible) page.Visible[change.Id] = visible;
                }
                sequence = ++page.Sequence;
            }
            await _send(new() { Type = "state", PageInstanceId = pageInstanceId, Generation = generation, Sequence = sequence,
                Payload = JsonSerializer.SerializeToNode(changes, PluginJson.Options) }, cancellation);
        }
        finally { _updates.Release(); }
    }
    private PageState GetPage(string id)
    { if (!_pages.TryGetValue(id, out var state)) _pages[id] = state = new(); return state; }
    internal void BeginPage(string id, long generation)
    { lock (_pages) { var page = GetPage(id); page.Generation = Math.Max(page.Generation, generation); } }
    internal (JsonObject Values, long Sequence) Snapshot(string id)
    {
        lock (_pages)
        {
            var page = GetPage(id); var values = (JsonObject)page.Values.DeepClone();
            values["$enabled"] = page.Enabled.DeepClone();
            values["$tones"] = page.Tones.DeepClone(); values["$visible"] = page.Visible.DeepClone();
            return (values, page.Sequence);
        }
    }
}

public static class PluginProcess
{
    // Launch credentials are inherited only by the host-created process, never command-line arguments.
    public static async Task RunAsync(PluginBase plugin, CancellationToken cancellation = default)
    {
        var pipeName = Environment.GetEnvironmentVariable("BRIMDECK_PIPE") ?? throw new InvalidOperationException("Launch this plugin from BrimDeck.");
        var token = Environment.GetEnvironmentVariable("BRIMDECK_TOKEN") ?? throw new InvalidOperationException("Missing launch token.");
        var activation = Environment.GetEnvironmentVariable("BRIMDECK_ACTIVATION") ?? throw new InvalidOperationException("Missing activation.");
        Environment.SetEnvironmentVariable("BRIMDECK_TOKEN", null);
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await pipe.ConnectAsync(5000, lifetime.Token);
        using var writes = new SemaphoreSlim(1);
        var pending = new ConcurrentDictionary<string, TaskCompletionSource<JsonNode?>>();
        var executing = new ConcurrentDictionary<string, CancellationTokenSource>();
        var viewOperations = new ConcurrentDictionary<string, SemaphoreSlim>();
        var tasks = new ConcurrentDictionary<long, Task>();
        long ordinal = 0;
        async Task Send(PluginMessage message, CancellationToken ct)
        {
            await writes.WaitAsync(ct);
            try { await PluginWire.WriteAsync(pipe, message with { ActivationId = activation }, ct); }
            finally { writes.Release(); }
        }
        async Task<JsonNode?> Request(string type, JsonNode? payload, CancellationToken ct)
        {
            var id = "p-" + Interlocked.Increment(ref ordinal);
            var completion = new TaskCompletionSource<JsonNode?>(TaskCreationOptions.RunContinuationsAsynchronously);
            pending[id] = completion;
            try
            {
                await Send(new() { Type = type, RequestId = id, Payload = payload }, ct);
                return await completion.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
            }
            finally { pending.TryRemove(id, out _); }
        }
        var context = new PluginContext(Request, Send);
        await Send(new() { Type = "hello", Payload = new JsonObject { ["token"] = token, ["pid"] = Environment.ProcessId, ["protocol"] = 1 } }, lifetime.Token);
        var welcome = await PluginWire.ReadAsync(pipe, lifetime.Token);
        if (welcome?.Type != "welcome" || welcome.ActivationId != activation) throw new PluginException("handshake-failed", "Host rejected the plugin handshake.");

        async Task Handle(PluginMessage message)
        {
            using var operation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            string id = message.RequestId ?? "";
            if (!executing.TryAdd(id, operation)) return;
            SemaphoreSlim? viewGate=null;bool ownsViewGate=false;
            try
            {
                if(message.Type is "view-event" or "view-snapshot" or "view-closed" && message.PageInstanceId is {} viewId)
                {viewGate=viewOperations.GetOrAdd(viewId,_=>new(1));await viewGate.WaitAsync(operation.Token);ownsViewGate=true;}
                JsonNode? result; long responseSequence = 0;
                switch (message.Type)
                {
                    case "initialize": await plugin.InitializeAsync(context, operation.Token); result = null; break;
                    case "command": result = await plugin.ExecuteAsync(message.Payload?["id"]?.GetValue<string>() ?? "", message.Payload?["arguments"], operation.Token); break;
                    case "view-closed":
                        var closing = message.Payload?.Deserialize<PluginViewEvent>(PluginJson.Options) ?? throw new PluginException("invalid-message", "Missing view closure.");
                        if (closing.ViewInstanceId != message.PageInstanceId || closing.Generation != message.Generation || closing.Event != "closed") throw new PluginException("invalid-message", "View closure routing mismatch.");
                        try { await plugin.ViewAsync(closing, operation.Token); }
                        finally { context.EndView(closing.ViewInstanceId); }
                        result = null; break;
                    case "view-event":
                    case "view-snapshot":
                        var view = message.Payload?.Deserialize<PluginViewEvent>(PluginJson.Options) ?? throw new PluginException("invalid-message", "Missing view event.");
                        if (view.ViewInstanceId != message.PageInstanceId || view.Generation != message.Generation) throw new PluginException("invalid-message", "View routing mismatch.");
                        context.BeginView(view.ViewInstanceId, view.Generation);
                        await plugin.ViewAsync(view, operation.Token);
                        var viewSnapshot = context.ViewSnapshot(view.ViewInstanceId);
                        result=viewSnapshot.State; responseSequence=viewSnapshot.Sequence; break;
                    case "page-event":
                    case "snapshot":
                        var page = message.Payload?.Deserialize<PluginPageEvent>(PluginJson.Options) ?? throw new PluginException("invalid-message", "Missing page event.");
                        if (page.PageInstanceId != message.PageInstanceId || page.Generation != message.Generation) throw new PluginException("invalid-message", "Page routing mismatch.");
                        context.BeginPage(page.PageInstanceId, page.Generation);
                        await plugin.PageAsync(page, operation.Token);
                        var snapshot = context.Snapshot(page.PageInstanceId);
                        result = snapshot.Values; responseSequence = snapshot.Sequence; break;
                    default: throw new PluginException("unsupported-message", "Unknown host request.");
                }
                await Send(message with { Type = "result", Payload = result, Error = null,
                    Sequence = responseSequence }, lifetime.Token);
            }
            catch (Exception error) when (!lifetime.IsCancellationRequested)
            {
                // Arbitrary exception text may contain API keys or user text; expose only stable categories.
                await Send(message with { Type = "result", Payload = null, Error = error is PluginException fault ? fault.Code : error is OperationCanceledException ? "cancelled" : "plugin-error" }, lifetime.Token);
            }
            finally
            {
                if(ownsViewGate)viewGate!.Release();
                if(message.Type=="view-closed"&&message.PageInstanceId is{} retired)viewOperations.TryRemove(retired,out _);
                executing.TryRemove(id, out _);
            }
        }

        try
        {
            while (!lifetime.IsCancellationRequested && await PluginWire.ReadAsync(pipe, lifetime.Token) is { } message)
            {
                if (message.ActivationId != activation) continue;
                if (message.Type == "result")
                {
                    if (message.RequestId is { } response && pending.TryGetValue(response, out var completion))
                    {
                        if (message.Error is { } error) completion.TrySetException(new PluginException(error, error));
                        else completion.TrySetResult(message.Payload);
                    }
                }
                else if (message.Type == "cancel")
                { if (message.RequestId is { } request && executing.TryGetValue(request, out var active)) await active.CancelAsync(); }
                else if (message.Type == "stop") break;
                else
                {
                    long key = Interlocked.Increment(ref ordinal);
                    var task = Handle(message); tasks[key] = task;
                    _ = task.ContinueWith(_ => tasks.TryRemove(key, out var ignored), TaskScheduler.Default);
                }
            }
        }
        finally
        {
            await lifetime.CancelAsync();
            foreach (var completion in pending.Values) completion.TrySetCanceled();
            try { await Task.WhenAll(tasks.Values).WaitAsync(TimeSpan.FromSeconds(2)); } catch { }
            await plugin.StopAsync().WaitAsync(TimeSpan.FromSeconds(2));
        }
    }
}
~~~

## src/BrimDeck.PluginSdk/PluginWire.cs

[源文件](../../src/BrimDeck.PluginSdk/PluginWire.cs)

~~~csharp
using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BrimDeck.PluginSdk;

public sealed record PluginMessage
{
    public int V { get; init; } = 1;
    public required string Type { get; init; }
    public string? RequestId { get; init; }
    public string? ActivationId { get; init; }
    public string? PageInstanceId { get; init; }
    public long Generation { get; init; }
    public long Sequence { get; init; }
    public JsonNode? Payload { get; init; }
    public string? Error { get; init; }
}

public static class PluginWire
{
    // A caller must serialize writes to each stream. Reads have one owner per direction.
    public static async Task WriteAsync(Stream stream, PluginMessage message, CancellationToken cancellation = default)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(message, PluginJson.Options);
        if (bytes.Length > PluginLimits.MessageBytes) throw new PluginException("message-too-large", "Message exceeds 1 MiB.");
        var header = new byte[4]; BinaryPrimitives.WriteInt32LittleEndian(header, bytes.Length);
        await stream.WriteAsync(header, cancellation);
        await stream.WriteAsync(bytes, cancellation);
        await stream.FlushAsync(cancellation);
    }

    public static async Task<PluginMessage?> ReadAsync(Stream stream, CancellationToken cancellation = default)
    {
        var header = new byte[4];
        int count = await stream.ReadAsync(header.AsMemory(0, 1), cancellation);
        if (count == 0) return null;
        await stream.ReadExactlyAsync(header.AsMemory(1), cancellation);
        int length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length < 1 || length > PluginLimits.MessageBytes) throw new PluginException("message-too-large", "Invalid message length.");
        var bytes = new byte[length]; await stream.ReadExactlyAsync(bytes, cancellation);
        PluginMessage message;
        try { message = JsonSerializer.Deserialize<PluginMessage>(bytes, PluginJson.Options) ?? throw new JsonException(); }
        catch (JsonException) { throw new PluginException("invalid-message", "Malformed protocol message."); }
        if (message.V != 1 || string.IsNullOrWhiteSpace(message.Type)) throw new PluginException("incompatible-protocol", "Unsupported wire protocol.");
        return message;
    }
}
~~~

## src/BrimDeck.PluginSdk/PluginView.cs

[源文件](../../src/BrimDeck.PluginSdk/PluginView.cs)

~~~csharp
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BrimDeck.PluginSdk;

public sealed record PluginViewDescriptor
{
    public required string Type { get; init; }
    public string? Entry { get; init; }
    public int BridgeVersion { get; init; } = 1;
    public double? PreferredWidth { get; init; }
    public double? PreferredHeight { get; init; }
}

public sealed record PluginViewEvent(string ContributionId, string ViewInstanceId, string Event,
    JsonNode? Payload = null, long Generation = 0);

public sealed partial class PluginContext
{
    private sealed class ViewState { public JsonNode State = new JsonObject(); public long Sequence, Generation; }
    private readonly Dictionary<string, ViewState> _views = [];
    private ViewState GetView(string id) { if (!_views.TryGetValue(id, out var value)) _views[id] = value = new(); return value; }
    internal void BeginView(string id, long generation) { lock (_views) { var view = GetView(id); view.Generation = Math.Max(generation, view.Generation); } }
    internal void EndView(string id) { lock (_views) _views.Remove(id); }
    internal (JsonNode State, long Sequence) ViewSnapshot(string id) { lock (_views) { if(!_views.TryGetValue(id,out var view))throw new PluginException("view-closed","View instance is retired.");return (view.State.DeepClone(),view.Sequence); } }

    public async Task UpdateViewAsync(string instance, long generation, JsonNode state, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        var copy = state.DeepClone();
        await _updates.WaitAsync(cancellation);
        try
        {
            PluginMessage message;
            lock (_views)
            {
                if (!_views.TryGetValue(instance, out var view) || generation < view.Generation) return;
                message = new() { Type="view-state",PageInstanceId=instance,Generation=generation,Sequence=view.Sequence+1,Payload=copy };
                // Reserve envelope space for the activation and request metadata before committing state.
                if (JsonSerializer.SerializeToUtf8Bytes(message,PluginJson.Options).Length > PluginLimits.MessageBytes-1024)
                    throw new PluginException("message-too-large","View state exceeds the message limit.");
                view.State=copy.DeepClone(); view.Generation=generation; view.Sequence=message.Sequence;
            }
            await _send(message,cancellation);
        }
        finally { _updates.Release(); }
    }
}
~~~
