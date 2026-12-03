using BrimDeck.Core;
using BrimDeck.DesktopContracts;

namespace BrimDeck;

// These source-linked visual fixtures use the host font while owning their frame callbacks.
internal static class ReadingsPresentation
{
    internal static readonly FrameMotion Motion = new();
    internal static readonly CompactLineMetrics Compact = new(
        () => Fonts.Face(UiFontRole.Panel), () => Fonts.Version);
}
