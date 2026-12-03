using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using BrimDeck.Core;

namespace BrimDeck.Transfer;

internal sealed class ShelfStack : Grid
{
    private readonly Border[] _cards;
    private readonly Button[] _titles;
    private readonly DeckSettings _settings;
    private readonly CancellationToken _lifetime;
    private readonly HorizontalSwipe _stripScroll = new();
    private long _stripTouchpadUntil;
    private readonly Brush _surface;
    internal int SelectedIndex { get; private set; }
    internal event Action<int>? SelectionChanged;

    internal ShelfStack(ListBox clips, ListBox files, DeckSettings settings, CancellationToken lifetime, Brush surface)
    {
        _settings = settings;
        _surface = surface;
        _lifetime = lifetime;
        ClipToBounds = true;
        _titles = [Title(0, Loc.T("剪贴板", "Clipboard")), Title(1, Loc.T("文件", "Files"))];
        _cards = [Card(0, clips), Card(1, files)];
        Children.Add(_cards[1]);
        Children.Add(_cards[0]);
        AutomationProperties.SetAutomationId(this, "shelf.stack");
        PreviewMouseDown += (_, args) =>
        {
            if (settings.ShelfMiddleSwitch && args.ChangedButton == MouseButton.Middle)
            {
                Select(1 - SelectedIndex);
                args.Handled = true;
            }
        };
        if (settings.ShelfSwipeSwitch)
        {
            IsManipulationEnabled = true;
            double distance = 0;
            ManipulationStarting += (_, args) =>
            {
                args.ManipulationContainer = this;
                args.Mode = ManipulationModes.TranslateX;
                distance = 0;
            };
            ManipulationDelta += (_, args) =>
            {
                distance += args.DeltaManipulation.Translation.X;
                if (Math.Abs(distance) < 48) return;
                Select(1 - SelectedIndex);
                args.Complete();
                args.Handled = true;
            };
        }
        ArrangeCards();
    }

    internal void Select(int index)
    {
        if (_lifetime.IsCancellationRequested || index == SelectedIndex || index is < 0 or > 1) return;
        SelectedIndex = index;
        ArrangeCards();
        SelectionChanged?.Invoke(index);
    }

    private void ArrangeCards()
    {
        const double peek = 32;
        for (int index = 0; index < _cards.Length; index++)
        {
            bool front = index == SelectedIndex;
            bool left = _settings.ShelfSameSideStack || index == 0;
            var card = _cards[index];
            card.Margin = front ? new Thickness(peek, 12, 0, 0)
                : left ? new Thickness(0, 0, peek, 12) : new Thickness(peek, 0, 0, 12);
            Panel.SetZIndex(card, front ? 1 : 0);
            var content = (DockPanel)card.Child;
            content.LastChildFill = true;
            var list = content.Children.OfType<ListBox>().Single();
            list.Visibility = front ? Visibility.Visible : Visibility.Hidden;
            AutomationProperties.SetItemStatus(card, front ? Loc.T("当前卡片", "Front card") : Loc.T("后方卡片", "Back card"));
            _titles[index].HorizontalAlignment = front ? HorizontalAlignment.Stretch : left ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            if (!front) _titles[index].Width = peek;
            else _titles[index].Width = double.NaN;
        }
    }

    private Button Title(int index, string label)
    {
        var title = new Button { Content = label, Padding = new Thickness(4, 6, 4, 6),
            HorizontalContentAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetAutomationId(title, index == 0 ? "shelf.stack.clips" : "shelf.stack.files");
        title.Click += (_, _) => Select(index);
        title.PreviewMouseWheel += (_, args) =>
        {
            if (!_settings.ShelfStripWheelSwitch || index == SelectedIndex || _lifetime.IsCancellationRequested) return;
            long now = Environment.TickCount64;
            int step = _stripScroll.Feed(args.Delta, DateTimeOffset.UtcNow);
            if (args.Delta % Mouse.MouseWheelDeltaForOneLine != 0)
                _stripTouchpadUntil = now + (long)HorizontalSwipe.Quiet.TotalMilliseconds;
            bool flip = now < _stripTouchpadUntil ? step != 0
                : args.Delta != 0 && args.Delta % Mouse.MouseWheelDeltaForOneLine == 0 || step != 0;
            if (flip) Select(1 - SelectedIndex);
            args.Handled = true;
        };
        return title;
    }

    private Border Card(int index, ListBox content)
    {
        var body = new DockPanel();
        DockPanel.SetDock(_titles[index], Dock.Top);
        body.Children.Add(_titles[index]);
        body.Children.Add(content);
        var card = new Border { Child = body, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(Color.FromRgb(110, 110, 120)) };
        card.Background = _surface;
        return card;
    }
}
