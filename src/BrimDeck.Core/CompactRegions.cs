namespace BrimDeck.Core;

// Generic regions of the collapsed row. Packages choose their fixed/text/item metrics;
// the host does not need to know which package draws the rings or readings.
public sealed record CompactRegion(double Preferred, double Minimum, IReadOnlyList<double>? Items = null,
    double ItemGap = 0, bool Text = false, bool PrimaryItems = false, bool NaturalLeadingGap = false, int FitOrder = 1);
public sealed record CompactRegionPlacement(double[] Room, double[] Travel, double[] Cut, CompactSpacing.Placement Placement);

public static class CompactRegions
{
    public static double RequiredWidth(IReadOnlyList<CompactRegion> regions, double gap)
        => regions.Sum(region => Safe(region.Minimum)) + Math.Max(0, regions.Count - 1) * Safe(gap);
    public static double NaturalWidth(IReadOnlyList<CompactRegion> regions, double gap)
    {
        double width = regions.Sum(region => Safe(region.Preferred)) + Math.Max(0, regions.Count - 1) * Safe(gap);
        // The original row gives a secondary item strip its leading room even when
        // it is first beside a fixed face; Arrange widens the gaps evenly with it.
        if (regions.Count > 1 && regions.Any(region => region.NaturalLeadingGap)
            && !regions.Any(region => region.PrimaryItems || region.Text)) width += Safe(gap);
        return width;
    }
    // Original fixed-width fitting: the earlier-priority self-fitting part gives up its
    // optional width first, preserving every other part's minimum and whole-item window.
    // A renderer can choose a discrete level or a scroll slot; absent one, the interval is continuous.
    public static CompactRegion[] Fit(IReadOnlyList<CompactRegion> regions, double width, double gap,
        Func<int,double,double>? fit = null)
    {
        var result=regions.ToArray();
        bool Flexible(CompactRegion region)=>!region.Text && region.Items is not {Count:>0}
            && region.FitOrder>=0 && Safe(region.Minimum)<Safe(region.Preferred);
        double Need()=>result.Sum(region=>Flexible(region)?Safe(region.Preferred):Safe(region.Minimum))
            +Math.Max(0,result.Count(region=>region.Preferred>0)-1)*Safe(gap);
        foreach(int index in Enumerable.Range(0,result.Length).Where(i=>Flexible(result[i])).OrderBy(i=>result[i].FitOrder))
        {
            double needed=Need();if(needed<=Math.Max(0,width)+.5)break;
            var region=result[index];
            double without=needed-Safe(region.Preferred);
            double room=Math.Max(0,Math.Max(0,width)-without);
            double selected=fit?.Invoke(index,room)??Math.Clamp(room,Safe(region.Minimum),Safe(region.Preferred));
            if(!double.IsFinite(selected))selected=region.Preferred;
            // A part that is still too wide as marks alone keeps those marks; the surface's
            // required-width floor handles it, rather than cutting an icon in half.
            selected=Math.Clamp(selected,Safe(region.Minimum),Safe(region.Preferred));
            result[index]=region with {Preferred=selected,Minimum=selected,FitOrder=-1};
        }
        return result;
    }

    public static CompactRegionPlacement Arrange(IReadOnlyList<CompactRegion> regions, double width, double gap,
        double scale, double dpi, double flow = 0, IReadOnlyList<double>? rest = null)
    {
        regions=Fit(regions,width,gap);
        int count = regions.Count;
        var room = new double[count]; var travel = new double[count]; var cut = new double[count];
        int text = -1;
        for (int i = 0; i < count; i++) if (regions[i].Text) { text = i; break; }
        var sequences = Enumerable.Range(0, count).Where(i => regions[i].Items is { Count: > 0 }).ToArray();
        double fixedWidth = Enumerable.Range(0, count).Where(i => i != text && !sequences.Contains(i)).Sum(i => Safe(regions[i].Preferred));
        double titleWanted = text < 0 ? 0 : Safe(regions[text].Preferred);
        double titleMinimum = text < 0 ? 0 : Math.Min(titleWanted, Safe(regions[text].Minimum));
        double titleFirst = CompactSpacing.TitleMax * CompactGeometry.SafeScale(scale) + Math.Max(0, titleMinimum - 18 * scale);
        double titleShare = Math.Min(titleWanted, Math.Max(titleMinimum, titleFirst));
        double pool = Math.Max(0, width) - fixedWidth - Math.Max(0, count - 1) * Safe(gap) - titleShare;
        double needed = sequences.Sum(i => CompactSpacing.Minimum(regions[i].Items!, regions[i].ItemGap));
        if (pool < needed) pool += Math.Min(needed - pool, Math.Max(0, titleShare - titleMinimum));
        var whole = Share(regions, sequences, Math.Max(0, pool), flowing: false);
        var live = flow > 0 ? Share(regions, sequences, Math.Max(0, pool), flowing: true) : whole;
        foreach (int i in Enumerable.Range(0, count))
        {
            if (i == text) continue;
            room[i] = Safe(regions[i].Preferred);
        }
        for (int at = 0; at < sequences.Length; at++)
        {
            int index = sequences[at];
            var current = whole[at];
            room[index] = flow > 0 ? RowFlow.Window(rest is not null && index < rest.Count ? rest[index] : current.Window, live[at].Window, Math.Clamp(flow, 0, 1)) : current.Window;
            travel[index] = flow > 0 ? 0 : current.Travel;
            cut[index] = flow > 0 ? CompactSpacing.CutFade(regions[index].Items!, regions[index].ItemGap, room[index], Math.Min(6 * scale, gap)) : 0;
        }
        var placement = CompactSpacing.Arrange(room.Select(value => new CompactSpacing.Part(value)).ToArray(), text,
            titleWanted, titleMinimum, width, gap, scale, dpi, titleFirst);
        return new(placement.Room, travel, cut, placement);
    }

    private static (int Count, double Window, int Gaps, double Travel)[] Share(IReadOnlyList<CompactRegion> regions, int[] indices, double pool, bool flowing)
    {
        var result = new (int Count, double Window, int Gaps, double Travel)[indices.Length];
        if (indices.Length == 0) return result;
        if (indices.Length == 1)
        {
            var region = regions[indices[0]];
            result[0] = flowing ? (0, Math.Min(Safe(region.Preferred), pool), 0, 0) : CompactSpacing.Window(region.Items!, region.ItemGap, pool);
            return result;
        }
        if (indices.Length == 2)
        {
            var first = regions[indices[0]]; var second = regions[indices[1]];
            var shared = flowing ? CompactSpacing.ShareFlowing(first.Items!, first.ItemGap, second.Items!, second.ItemGap, pool)
                : CompactSpacing.Share(first.Items!, first.ItemGap, second.Items!, second.ItemGap, pool);
            result[0] = shared.First; result[1] = shared.Second; return result;
        }
        // Additional packages participate in the same monotonic whole-item order:
        // the region showing fewer items widens first; a step that cannot fit waits.
        var steps = indices.Select(i => Steps(regions[i])).ToArray();
        var selected = Enumerable.Repeat(-1, indices.Length).ToArray(); double left = pool;
        for (int i = 0; i < indices.Length; i++)
            if (steps[i].Count > 0 && steps[i][0] <= left + 1e-6) { selected[i] = 0; left -= steps[i][0]; }
        while (true)
        {
            int take = Enumerable.Range(0, indices.Length).Where(i => selected[i] >= 0 && selected[i] + 1 < steps[i].Count)
                .OrderBy(i => CompactSpacing.Window(regions[indices[i]].Items!, regions[indices[i]].ItemGap, steps[i][selected[i]]).Count).DefaultIfEmpty(-1).First();
            if (take < 0) break;
            double extra = steps[take][selected[take] + 1] - steps[take][selected[take]];
            if (extra > left + 1e-6)
            {
                if (flowing) { result[take] = (0, steps[take][selected[take]] + left, 0, 0); left = 0; }
                break;
            }
            selected[take]++; left -= extra;
        }
        for (int i = 0; i < indices.Length; i++)
            if (selected[i] >= 0 && result[i].Window <= 0) result[i] = CompactSpacing.Window(regions[indices[i]].Items!, regions[indices[i]].ItemGap, steps[i][selected[i]]);
        return result;
    }
    private static List<double> Steps(CompactRegion region)
    {
        var result = new List<double>(); double minimum = CompactSpacing.Minimum(region.Items!, region.ItemGap), prefix = 0;
        if (minimum > 0) result.Add(minimum);
        for (int i = 0; i < region.Items!.Count; i++)
        {
            prefix += Safe(region.Items[i]) + (i > 0 ? Safe(region.ItemGap) : 0);
            if (prefix > minimum + 1e-6 && CompactSpacing.Window(region.Items, region.ItemGap, prefix) is { Count: > 0 } window && window.Window > result[^1] + 1e-6) result.Add(window.Window);
        }
        return result;
    }
    private static double Safe(double value) => double.IsFinite(value) && value > 0 ? value : 0;
}
