using BrimDeck.Core;

namespace BrimDeck;

// Width negotiation of the fixed-width hosts calls the registered renderer once for each level.
internal static class AgendaStripView
{
    public const int Levels = 6, ScrollLevel = 3;
    public static double MinimumSlot(double scale) => CompactGeometry.Whole(36 * CompactGeometry.SafeScale(scale));
}
