using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;

namespace BrimDeck;

internal sealed class PanelControls(App app, PanelLook look) : IPanelControls
{
    private ContextMenu? _menu;
    private readonly Lazy<ResourceDictionary> _menuStyles=new(()=>new ResourceDictionary {Source=new Uri("/BrimDeck;component/ToolbarResources.xaml",UriKind.Relative)});
    public PanelPalette Current => look.Current;
    public FontFamily PanelFont => UI.PanelFont;
    public bool HighContrast => look.HighContrast;
    public int Generation => look.Generation;
    public string Hex(string key) => look.Hex(key);
    public string Readable(string color, double contrast) => look.Readable(color, contrast);
    public double Corner(double radius) => look.Corner(radius);
    public bool Animations => Soft.For(app.Settings);
    public void ShowMenu(Button anchor, ContextMenu menu)
    {
        CloseMenu(); _menu = menu;
        if(Window.GetWindow(anchor) is RegisteredPanelWindow panel)panel.ShowNaturalToolbarMenu(anchor,menu);
        else {PanelTheme.Text(menu,anchor);menu.PlacementTarget = anchor; menu.Placement = PlacementMode.Bottom; menu.IsOpen = true;}
    }
    public void CloseMenu()
    {
        if (_menu != null) { _menu.IsOpen = false; _menu = null; }
    }
    public void ShowContextMenu(FrameworkElement anchor,ContextMenu menu,bool atPointer=true)
    {
        CloseMenu();_menu=menu;PrepareMenu(menu);
        if(Window.GetWindow(anchor) is RegisteredPanelWindow panel)panel.ShowRegisteredToolbarMenu(anchor,menu,null,atPointer);
        else{PanelTheme.Text(menu,anchor);menu.PlacementTarget=anchor;menu.Placement=atPointer?PlacementMode.MousePoint:PlacementMode.Bottom;menu.IsOpen=true;}
    }
    public Style? MenuStyle(string name) => app.TryFindResource(name) as Style ?? _menuStyles.Value[name] as Style;
    public void PrepareMenu(ContextMenu menu) => look.PublishTo(menu.Resources, onlyOwn: true);
    public Brush Brush(string color) => UI.Brush(color);
    public TextBlock Line(string text, double size, string color, FontWeight? weight) => UI.Line(text, size, color, weight);
    public TextBlock Words(string text, double size, double line, string color, FontWeight? weight, bool wrap) =>
        PanelDrawing.Words(text, size, line, color, weight, wrap);
    public double Width(string text, double size, FontWeight? weight) => PanelDrawing.Width(text, size, weight);
    public string Mix(string under, string over, double share) => PanelDrawing.Mix(under, over, share);
    public string Tint(string color, double opacity) => PanelDrawing.Tint(color, opacity);
    public Button Bare(object face, string name, Action click, Action<bool, bool>? paint) => PanelDrawing.Bare(face, name, click, paint);
    public Button Face(FrameworkElement child, string name, Action click, double height, double radius, Thickness padding) =>
        PanelDrawing.Face(look, child, name, click, height, radius, padding);
    public Button Segment(FrameworkElement child, string name, bool selected, Action click, Action<bool> brighten, double height, Thickness padding) =>
        PanelDrawing.Segment(look, child, name, selected, click, brighten, height, padding);
    public Border Segments(IReadOnlyList<Button> items, int selected, int? from, bool animate) => PanelDrawing.Segments(look, items, selected, from, animate);
    public void PlaceCompactLabel(TextBlock label, double height, double scale, double dpi) => CompactLine.Place(label, CompactLine.Baseline(height, 12.5 * scale, dpi));
}
