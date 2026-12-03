using static BrimDeck.Core.CompactGeometry;
using static BrimDeck.Core.EqualizerOptions;

namespace BrimDeck.Core;

// The collapsed row, left to right: the cover region, then the quota rings, the lyric or track notice, the system readings, the
// equalizer and the clock in the order of CompactPart chosen for the style. The rings, the lyric and the readings share the
// middle; the equalizer and the clock keep regions of their own. The order only places the parts; their widths are the same in
// any order. The equalizer shows with the media (the cover and the lyric) unless it is chosen apart (equalizer). The row shows what fits of each region whole: the rings and the
// readings that do not fit scroll through it (CompactSpacing.Window), and the surface is never narrower than the cover, the
// equalizer, the clock and the shortest lyric (RequiredWidth). CompactSpacing places the parts with one gap between all of them.
// Sizes follow the height through Scale (1 at the default 32 DIP height) and are whole DIPs; font sizes are
// whole or half DIPs. The width only moves the middle: the side regions keep their size until the middle is empty.
public sealed record CompactMusicLayout(double MiddleWidth, double RingSize, double RingGap, int VisibleRings, double RingWidth, double TextWidth, bool ScrollRings)
{
    // The narrowest scrolling lyric: about one and a half characters. Below it the lyric rests, clipped.
    public const double MinimumText = 18;
    public double Scale { get; init; } = 1;
    public double ContentWidth { get; init; }
    public double RowHeight { get; init; } = 24;
    // Cover region: the cover, then the gap to the middle. The region shrinks the gap first, then cuts the cover's right side.
    public double CoverWidth { get; init; }
    public double CoverSize { get; init; } = 20;
    public double CoverRadius { get; init; } = 4;
    // Equalizer region: the gap from the middle, then the bars; the gap goes first, then the bars' left side. Alone it has no gap.
    public double EqualizerWidth { get; init; }
    public double EqualizerSize { get; init; } = 18;
    public double EqualizerHeight { get; init; } = 14;
    public double EqualizerBar { get; init; } = 3;
    // System readings region (CompactMonitor), with a gap toward its neighbour; alone in the row it is centred.
    public double MonitorWidth { get; init; }
    public bool MonitorAlone { get; init; }
    // Clock region: the gap, then the face; a lone clock has no gap and is centred.
    public double ClockWidth { get; init; }
    public double ClockFace { get; init; }
    public bool ClockAlone { get; init; }
    // Space between the rings and the lyric, only while both have room.
    public double Between { get; init; }
    public double RingThickness { get; init; } = 2;
    // Drawing scale follows the final diameter, including the nested rings' readability floor.
    public double RingScale { get; init; } = 1;
    // Fade beside rotating rings and at the lyric's edges.
    public double RingEdge { get; init; } = 3;
    public double TextEdge { get; init; } = 6;
    public double TextFont { get; init; } = 11.5;
    public double TextHeight { get; init; } = 22;
    public bool TextScrolls { get; init; }
    public static double BarsWidth(int bars, double scale) => Math.Max(1, Whole((3 + (SafeBars(bars) - 1) * 5) * SafeScale(scale)));
    private static double Safe(double width) => double.IsFinite(width) && width > 0 ? width : 0;
    // The narrowest content for what the row shows, so the surface is never narrower (CollapsedGeometry.Resolve) and is no
    // wider than that needs: the clock; while media plays the cover, the equalizer and the shortest lyric; one quota ring when
    // the rings show (ring: its size, 0 without rings) and the narrowest window of the system readings when they show
    // (reading: CompactSpacing.Minimum, 0 without readings), which their carousels then show in turn; all with the gaps between
    // them. A clock alone, or rings alone, so make a short surface. In whole DIPs, rounded up, so rounding never takes a part away.
    public static double RequiredWidth(double scale, bool media, bool text, double clockFace, double ring = 0, double reading = 0, bool? equalizer = null, int bars = DefaultBars, bool cover = true)
    {
        double s = SafeScale(scale), gap = Gap(s), width = 0;
        int parts = 0;
        void Add(double part) { if (part <= 0) return; width += part; parts++; }
        if (media && cover) Add(Math.Max(1, Whole(20 * s)));
        if (equalizer ?? media) Add(BarsWidth(bars, s));
        if (media && text) Add(Whole(MinimumText * s));
        Add(Safe(ring)); Add(Safe(reading)); Add(Safe(clockFace));
        return parts == 0 ? 0 : Math.Ceiling(width + (parts - 1) * gap - 1e-9);
    }

    // The width an auto-width row keeps for the lyric or the title at scale 1. It does not follow the text, so the surface
    // keeps its width from line to line; a longer line scrolls in it.
    public const double TextSlot = 160;

    // The middle text's room when it follows its length (DeckSettings.MusicLyricAutoWidth for the lyric, MusicTitleAutoWidth for
    // the title), at scale 1. It is never shorter than FollowSlotMin, so a short line or the pause between lines does not shrink
    // the surface to a sliver. The room itself has no longest: only the screen ends it (FollowWidth's limit), and text longer
    // than the room the screen leaves scrolls in it. (It stopped at 400 DIP and at half the screen until 1.3.1: a surface
    // already wider than that for its other parts kept the fixed slot, and a long line scrolled far from the screen's ends.)
    public const double FollowSlotMin = 48;
    // The room for text textWidth DIPs wide (its drawn width), at this scale, in whole DIPs: one DIP is added so rounding never
    // makes fitting text scroll.
    public static double FollowSlot(double textWidth, double scale)
    {
        double s = SafeScale(scale), wanted = double.IsFinite(textWidth) && textWidth > 0 ? Math.Ceiling(textWidth - 1e-9) + 1 : 0;
        return Math.Max(wanted, Whole(FollowSlotMin * s));
    }
    // The content width an auto-width surface takes with the middle text following its length: natural, the width with the
    // text's room (NaturalWidth with FollowSlot); steady, the width with the fixed slot (TextSlot); limit, the content width of
    // the widest surface the style may be on its monitor (the screen for the notch, the work area for the capsule). Text that
    // would pass the limit stops there, unless the content needs more with the fixed slot, whose width it then keeps; a
    // non-finite limit leaves the natural width.
    public static double FollowWidth(double natural, double steady, double limit)
    {
        if (!double.IsFinite(limit) || natural <= limit) return natural;
        return Math.Max(Math.Max(0, limit), Math.Min(steady, natural));
    }

    // The width a row with this content takes without cutting or rotating anything: the cover, every ring, the lyric's fixed
    // slot, the system readings, the equalizer and the clock, with their gaps. An auto-width surface takes it
    // (CollapsedGeometry.Resolve). dpi (device pixels per DIP, 0 for none): the width is rounded up to whole device pixels. The row
    // is laid out in whole device pixels, rounded down (DevicePixels.Down), so a width with a fraction left in it (a clock face
    // that is not a whole number of DIPs) would leave the readings a fraction short of the room they asked for, and they would scroll.
    // ring: the rings' diameter at scale 1 (QuotaRing.Diameter). textSlot: the middle text's room in DIPs at this scale (FollowSlot); 0
    // for the fixed slot (TextSlot).
    public static double NaturalWidth(double scale, bool media, int rings, bool text, double clockFace, double monitorFace, double dpi = 0, bool? equalizer = null, int bars = DefaultBars, bool cover = true, double ring = DefaultRingDiameter, double textSlot = 0)
        => dpi > 0 ? DevicePixels.Up(Natural(scale, media, rings, text, clockFace, monitorFace, equalizer ?? media, bars, cover, ring, textSlot), dpi) : Natural(scale, media, rings, text, clockFace, monitorFace, equalizer ?? media, bars, cover, ring, textSlot);

    private static double Natural(double scale, bool media, int rings, bool text, double clockFace, double monitorFace, bool equalizer, int count, bool cover, double ring, double textSlot)
    {
        double s = SafeScale(scale), face = Safe(clockFace), monitor = Safe(monitorFace), bars = BarsWidth(count, s);
        rings = Math.Max(0, rings);
        // Media without the cover shows only its text and the equalizer, which are counted on their own.
        media &= cover;
        double width = media ? Whole(20 * s) + Whole(8 * s) : 0;
        width += RingsAndText(s, rings, text, RingSizeFor(ring, s), textSlot);
        bool alone = monitor > 0 && !media && !equalizer && rings == 0 && !text && face == 0;
        width += monitor == 0 ? 0 : alone ? monitor : monitor + Whole(8 * s);
        // The bars hold the gap toward the middle, the clock the gap toward whatever is before it.
        width += !equalizer ? 0 : media || rings > 0 || text || monitor > 0 ? bars + Whole(8 * s) : bars;
        width += face == 0 ? 0 : !media && !equalizer && rings == 0 && !text && monitor == 0 ? face : face + Whole(8 * s);
        return width;
    }

    // A ring's size in the row: its diameter at scale 1 (ring: QuotaRing.Diameter) at this scale, in whole DIPs.
    public static double RingSizeFor(double scale) => RingSizeFor(DefaultRingDiameter, scale);
    public static double RingSizeFor(double ring, double scale)
    {
        double diameter = double.IsFinite(ring) && ring > 0 ? ring : DefaultRingDiameter;
        // Nested rings match the system dials, with a smaller floor that leaves breathing room in a 24 DIP island.
        return diameter == DefaultRingDiameter ? Math.Max(MinimumRingDiameter, Whole(16 * SafeScale(scale)))
            : Math.Max(1, Whole(diameter * SafeScale(scale)));
    }

    // The width the rings and the lyric's fixed slot take without cutting or rotating the rings.
    private static double RingsAndText(double s, int rings, bool text, double size, double textSlot = 0)
    {
        double ringSpan = rings == 0 ? 0 : rings * size + (rings - 1) * Whole(8 * s);
        // Beside a lyric the rings may take at most 40 % of the middle (Calculate), so the middle is wide enough for that too.
        double desired = double.IsFinite(textSlot) && textSlot > 0 ? Whole(textSlot) : Whole(TextSlot * s);
        return !text ? ringSpan : rings == 0 ? desired : Math.Max(Math.Ceiling(ringSpan / .4), ringSpan + Whole(8 * s) + desired);
    }

    // contentWidth here excludes the clock, as before custom sizes: the cover, middle and equalizer share it.
    public static CompactMusicLayout Calculate(double contentWidth, bool media, int rings, bool text)
        => Calculate(contentWidth, 1, media, rings, text, 0);

    // contentWidth is the whole row in DIPs; clockFace is the clock's reserved width at this scale, or 0 without a clock;
    // monitorFace is the width all chosen system readings want, or 0 without them; readings wider than their region scroll in it.
    // showCover false leaves the cover out while media plays; the lyric and the equalizer still show with the media.
    // ring: the rings' diameter at scale 1 (QuotaRing.Diameter).
    public static CompactMusicLayout Calculate(double contentWidth, double scale, bool media, int rings, bool text, double clockFace, double monitorFace = 0, bool? equalizer = null, int barCount = DefaultBars, bool showCover = true, double ring = DefaultRingDiameter)
    {
        double s = SafeScale(scale), width = Safe(contentWidth), face = Safe(clockFace), monitorWanted = Safe(monitorFace);
        rings = Math.Max(0, rings);
        bool bars = equalizer ?? media;
        // From here media means the cover; the lyric counts through text.
        media &= showCover;
        double cover = Math.Max(1, Whole(20 * s)), coverGap = Whole(8 * s);
        double eqW = BarsWidth(barCount, s), eqH = Math.Max(1, Whole(14 * s)), eqGap = Whole(8 * s), bar = Math.Max(1, Whole(3 * s));
        // Beside system readings or the equalizer the clock is not alone.
        bool clockAlone = face > 0 && !media && !text && !bars && rings == 0 && monitorWanted == 0;
        // The bars hold the gap toward the middle, so without anything there they have none; the clock holds its own.
        bool barsGap = media || rings > 0 || text || monitorWanted > 0;
        double coverRegion = media ? cover + coverGap : 0, eqRegion = !bars ? 0 : barsGap ? eqGap + eqW : eqW;
        double clockRegion = face == 0 ? 0 : clockAlone ? face : face + Whole(8 * s);
        // The middle gives way first. When it is empty, the equalizer, then the cover, then the clock shrink in turn,
        // each to nothing before the next starts, so a 1 DIP change in width changes one region by at most 1 DIP.
        double deficit = Math.Max(0, coverRegion + eqRegion + clockRegion - width);
        double Take(double region) { double cut = Math.Min(region, deficit); deficit -= cut; return region - cut; }
        eqRegion = Take(eqRegion); coverRegion = Take(coverRegion); clockRegion = Take(clockRegion);
        double middle = Math.Max(0, width - coverRegion - eqRegion - clockRegion);
        // A middle too short for everything narrows the readings first, while the rings and the lyric keep their width; once
        // the two halves are even they narrow together. The readings scroll in what they keep, as the rings and the lyric do.
        // One ring and the shortest lyric always stay. Alone, the readings have the row. All are min and max of linear
        // functions of the width, with slopes from 0 to 1, as above.
        bool monitorAlone = monitorWanted > 0 && !media && !bars && rings == 0 && !text && face == 0;
        double monitorNeed = monitorWanted + Whole(8 * s), size = RingSizeFor(ring, s);
        double monitorRegion = monitorWanted == 0 ? 0 : monitorAlone ? Math.Min(monitorWanted, middle)
            : Math.Min(Math.Min(monitorNeed, Math.Max(middle - RingsAndText(s, rings, text, size), middle / 2)),
                Math.Max(0, middle - (rings > 0 ? size : 0) - (text ? Whole(MinimumText * s) : 0)));
        middle = Math.Max(0, middle - monitorRegion);

        // Rings have one size for a given height: the width never shrinks them. The ring region is cut at its edge, through a
        // ring if need be, and rotates while it is narrower than all the rings.
        double gap = Whole(8 * s);
        double between = Whole(8 * s), desired = Whole(56 * s), minimum = Whole(MinimumText * s);
        static double Span(int count, double size, double gap) => count == 0 ? 0 : count * size + (count - 1) * gap;
        double all = Span(rings, size, gap);
        double ringWidth, textWidth, used = 0;
        if (!text) { ringWidth = Math.Min(middle, all); textWidth = 0; }
        else if (rings == 0) { ringWidth = 0; textWidth = middle; }
        else
        {
            // Every share is a min or max of linear functions of the middle with slopes from 0 to 1, so one DIP of width moves
            // each region by at most one DIP; no threshold reallocates the row, and no lyric text, ring rotation or clock digit
            // takes part. The lyric fills to its minimum first, then the space between, then the rings: at least one ring, and
            // otherwise 40 % of the middle as long as the lyric keeps its preferred width, never more than all the rings.
            textWidth = Math.Min(middle, minimum);
            used = Math.Min(middle - textWidth, between);
            double rest = middle - textWidth - used;
            ringWidth = Math.Min(all, Math.Max(Math.Min(rest, size), Math.Min(middle * .4, rest - (desired - minimum))));
            textWidth = middle - used - ringWidth;
        }
        textWidth = Math.Max(0, textWidth); ringWidth = Math.Max(0, ringWidth);
        // Whole rings inside the region, for reference; the region itself is not rounded to them.
        int visible = Math.Clamp((int)Math.Floor((ringWidth + gap) / (size + gap) + 1e-9), 0, rings);
        double ringScale = ring == DefaultRingDiameter || !double.IsFinite(ring) || ring <= 0 ? size / DefaultRingDiameter : s;
        return new(middle, size, gap, visible, ringWidth, textWidth, rings > 0 && ringWidth >= size && ringWidth < all - 1e-9)
        {
            Scale = s, ContentWidth = width, RowHeight = Math.Max(size, Math.Max(1, Whole(24 * s))),
            CoverWidth = coverRegion, CoverSize = cover, CoverRadius = Whole(4 * s),
            EqualizerWidth = eqRegion, EqualizerSize = eqW, EqualizerHeight = eqH, EqualizerBar = bar,
            ClockWidth = clockRegion, ClockFace = face, ClockAlone = clockAlone,
            MonitorWidth = monitorRegion, MonitorAlone = monitorAlone,
            Between = used, RingScale = ringScale,
            RingThickness = Math.Max(.5, Half(2 * ringScale)), RingEdge = Whole(3 * s), TextEdge = Whole(6 * s),
            TextFont = Math.Max(1, Half(11.5 * s)), TextHeight = Math.Max(1, Whole(22 * s)), TextScrolls = text && textWidth >= minimum
        };
    }
}

public static class MusicSizes
{
    public static (double Width, double Height) For(PanelSize size) => size switch
    { PanelSize.Compact => (440, 140), PanelSize.Spacious => (760, 300), _ => (440, 200) };
}
