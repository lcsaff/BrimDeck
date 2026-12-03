using System.Windows.Controls;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;

namespace BrimDeck.Transfer;

internal sealed class ShelfPageFrame : DockPanel, IDesktopNativeWheel
{
    internal ShelfWheelRouting? NativeWheel { get; set; }
    public bool Wheel(int delta, bool horizontal) => NativeWheel?.WheelAt(delta, horizontal, DateTimeOffset.UtcNow) == true;
}

// Original ShelfSideWheel routing: a gesture belongs to the file row or to the
// stacked page until it rests or reverses. A vertical packet makes a diagonal
// gesture a scroll, and the coasting packets never switch a second card.
internal sealed class ShelfWheelRouting(Func<bool> canSwitch, Func<bool> enabled, Action flip,
    Func<int, bool> rowReaches, Action<int> rowSwipe)
{
    private readonly HorizontalSwipe _swipe = new();
    private DateTimeOffset _sideAt = DateTimeOffset.MinValue;
    private int _sideWay;
    private bool _sideRow;

    public bool WheelAt(int delta, bool horizontal, DateTimeOffset now)
    {
        if (!horizontal) { _swipe.Vertical(now); return false; }
        if (delta == 0) return false;
        if (now - _sideAt >= HorizontalSwipe.Quiet || Math.Sign(delta) != _sideWay)
            _sideRow = rowReaches(delta);
        _sideAt = now; _sideWay = Math.Sign(delta);
        if (_sideRow) { rowSwipe(delta); return true; }
        if (!canSwitch() || !enabled()) return false;
        if (_swipe.Feed(delta, now) != 0) flip();
        return true;
    }
}
