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
    DesktopCompactOptions? DescribeOptions(string contributionId, CompactStyle style) => null;
}

public sealed record DesktopCompactOptions(string Label, string ToggleId, string SearchId,
    Action<DeckSettings, bool> SetVisible);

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
    public IDesktopCoverSource? CoverSource { get; init; }
    public double? TargetDpi { get; init; }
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

public interface IDesktopCoverSource
{
    Color? CurrentColor(DesktopViewRequest request);
    IDisposable WatchColor(DesktopViewRequest request, Action<Color?> changed);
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
    FrameworkElement CardChoice<T>(string title, T value, (T Value, string Label)[] choices, Action<T> change, string group) where T : notnull
        => Choice(title, value, choices, change, group);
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
