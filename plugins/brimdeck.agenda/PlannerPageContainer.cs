using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;

namespace BrimDeck.Agenda;

// The original AgendaContent box: each side follows this page's density tier,
// and its bottom keeps fourteen DIPs clear of the island's rounded corners.
internal sealed class PlannerPageContainer : Grid, IDesktopPageLayout, IDesktopPageInteraction
{
    private readonly IPlannerPage _page;
    private readonly Grid _content = new();
    internal PlannerPageContainer(IPlannerPage page, double scale)
    {
        _page = page;
        if (scale != 1) _content.LayoutTransform = new ScaleTransform(scale, scale);
        _content.Children.Add(page.Element);
        Children.Add(_content);
    }
    public void ArrangePage(double width, double height, double bodyTop)
    {
        var header = PanelHeader.ForPanel(height);
        _page.Element.Margin = new Thickness(header.ContentSide, 0, header.ContentSide, 14);
        _page.Render(width, Math.Max(1, width - 2 * header.ContentSide), Math.Max(1, height - bodyTop - 14));
    }
    public bool Holds(bool active) => _page.Holds(active);
    public bool Escape() => _page.Escape();
    public void PressedAt(object? source) => _page.PressedAt(source);
    public void Released() => _page.Released();
    public void Flush() => _page.Flush();
    public void Closed() => _page.Closed();
}
