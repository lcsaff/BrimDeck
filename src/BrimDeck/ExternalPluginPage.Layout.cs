using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BrimDeck.PluginSdk;

namespace BrimDeck;

internal sealed partial class ExternalPluginPage
{
    private readonly bool _presentation;
    private readonly string _layout;
    private readonly Dictionary<string, FrameworkElement> _hosts = [];
    private readonly Dictionary<string, PluginControl> _declarations = [];

    private FrameworkElement CreateBody(PluginContribution declaration)
    {
        if (_presentation && _layout == "split-editor")
        {
            var body = new Grid { ClipToBounds = true };
            foreach (var control in declaration.Controls ?? [])
            {
                int row = body.RowDefinitions.Count;
                body.RowDefinitions.Add(new() { Height = control.Kind == "columns" ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
                var view = Create(control); Grid.SetRow(view, row); body.Children.Add(view);
            }
            body.RowDefinitions.Add(new() { Height = GridLength.Auto });
            Grid.SetRow(_status, body.RowDefinitions.Count - 1); body.Children.Add(_status);
            return body;
        }
        var stack = new StackPanel();
        foreach (var control in declaration.Controls ?? []) stack.Children.Add(Create(control));
        stack.Children.Add(_status);
        return new ScrollViewer { Content = stack, HorizontalScrollBarVisibility = _presentation ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    private FrameworkElement Columns(PluginControl control)
    {
        var grid = new Grid();
        int index = 0;
        foreach (var child in control.Children ?? [])
        {
            grid.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
            var element = Create(child); Grid.SetColumn(element, index); grid.Children.Add(element);
            if (index > 0)
            {
                var divider = new Border { Width = 1, HorizontalAlignment = HorizontalAlignment.Left, IsHitTestVisible = false };
                divider.SetResourceReference(BackgroundProperty, "ExternalDivider"); Grid.SetColumn(divider, index); grid.Children.Add(divider);
            }
            index++;
        }
        return grid;
    }

    // Measures semantic groups as units; only the toolbar moves its trailing group to
    // a separate line when the combined natural widths no longer fit.
    private sealed class ControlRow(bool toolbar) : Panel
    {
        private bool _wrap;
        private UIElement? _trailing;
        protected override Size MeasureOverride(Size availableSize)
        {
            double width = 0, height = 0;
            _trailing = null;
            foreach (UIElement child in InternalChildren)
            {
                child.Measure(new Size(double.PositiveInfinity, availableSize.Height));
                width += child.DesiredSize.Width; height = Math.Max(height, child.DesiredSize.Height);
                if (child is FrameworkElement { Tag: "trailing" }) _trailing = child;
            }
            _wrap = toolbar && _trailing is not null && width > availableSize.Width;
            return new Size(double.IsInfinity(availableSize.Width) ? width : Math.Min(width, availableSize.Width), Math.Max(toolbar ? 51 : 32, _wrap ? height * 2 : height));
        }
        protected override Size ArrangeOverride(Size finalSize)
        {
            double x = 0, rowHeight = _wrap ? finalSize.Height / 2 : finalSize.Height;
            double endX = finalSize.Width - InternalChildren.OfType<FrameworkElement>().Where(c => c.HorizontalAlignment == HorizontalAlignment.Right).Sum(c => c.DesiredSize.Width);
            var stretch = InternalChildren.OfType<FrameworkElement>().FirstOrDefault(c => c.HorizontalAlignment == HorizontalAlignment.Stretch && c.Tag is not "trailing");
            double used = InternalChildren.Cast<UIElement>().Sum(c => c.DesiredSize.Width);
            foreach (UIElement child in InternalChildren)
            {
                double width = child.DesiredSize.Width;
                if (child == stretch && !toolbar) width += Math.Max(0, finalSize.Width - used);
                if (child == _trailing && toolbar)
                    child.Arrange(new Rect(Math.Max(0, finalSize.Width - width), 0, width, rowHeight));
                else if (!toolbar && child is FrameworkElement { HorizontalAlignment: HorizontalAlignment.Right })
                { child.Arrange(new Rect(Math.Max(0, endX), 0, width, rowHeight)); endX += width; }
                else { child.Arrange(new Rect(x, _wrap ? rowHeight : 0, width, rowHeight)); x += width; }
            }
            return finalSize;
        }
    }
}
