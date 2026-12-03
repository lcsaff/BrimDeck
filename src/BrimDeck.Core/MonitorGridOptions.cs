namespace BrimDeck.Core;

// One reading in the expanded monitor's grid of four columns. Storage readings are one tile per drive letter; all other readings
// have one tile each. Rows and columns describe occupied grid cells, not pixels.
public sealed record ExpandedGridTile(ExpandedItem Item, string? Letter, int Column, int Row, int Columns, int Rows);

public abstract class MonitorGridOptions
{
    public const int ColumnCount = 4;
    // The grid is intentionally bounded so a damaged settings file cannot make the monitor allocate an unbounded number of rows.
    public const int MaxRows = 128;

    // Clamp a proposed tile to a valid grid position and shape. Invalid item/drive identities are programmer errors here;
    // Normalize ignores them when reading saved settings.
    public static ExpandedGridTile Constrain(ExpandedGridTile tile)
    {
        ArgumentNullException.ThrowIfNull(tile);
        if (TryConstrain(tile, out var constrained)) return constrained;
        if (!Enum.IsDefined(tile.Item)) throw new ArgumentOutOfRangeException(nameof(tile), "Unknown expanded monitor item.");
        throw new ArgumentException("Storage tiles need a drive letter in the form X:.", nameof(tile));
    }

    // Invalid identities and shapes are dropped, duplicate readings keep their first saved position, and colliding tiles move
    // down to the next free cells. Existing non-colliding positions remain intact.
    public static List<ExpandedGridTile> Normalize(IEnumerable<ExpandedGridTile?>? tiles)
    {
        var unique = new List<ExpandedGridTile>();
        var seen = new HashSet<(ExpandedItem Item, string? Letter)>();
        foreach (var tile in tiles ?? [])
        {
            if (!TryConstrain(tile, out var constrained)) continue;
            if (seen.Add(Key(constrained))) unique.Add(constrained);
        }
        return PlaceCore(unique);
    }

    protected static List<ExpandedGridTile> PlaceCore(IReadOnlyList<ExpandedGridTile> items)
    {
        var placed = new List<ExpandedGridTile>(items.Count);
        foreach (var item in items)
        {
            if (TryFindPosition(item, placed, out var position)) placed.Add(position);
        }
        // The stable order also determines collision priority.
        return placed;
    }

    protected static bool TryFindPosition(ExpandedGridTile tile, IReadOnlyList<ExpandedGridTile> placed, out ExpandedGridTile result)
    {
        int maxStart = MaxRows - tile.Rows;
        IEnumerable<int> Rows()
        {
            for (int row = tile.Row; row <= maxStart; row++) yield return row;
            for (int row = 0; row < tile.Row && row <= maxStart; row++) yield return row;
        }
        // Its own column first, then the nearest ones either side.
        IEnumerable<int> Columns()
        {
            int last = ColumnCount - tile.Columns, own = Math.Clamp(tile.Column, 0, last);
            yield return own;
            for (int step = 1; step <= last; step++)
            {
                if (own - step >= 0) yield return own - step;
                if (own + step <= last) yield return own + step;
            }
        }

        foreach (int row in Rows())
            foreach (int column in Columns())
            {
                var candidate = tile with { Row = row, Column = column };
                if (placed.All(other => !Overlaps(candidate, other)))
                {
                    result = candidate;
                    return true;
                }
            }
        result = tile;
        return false;
    }

    protected static bool Overlaps(ExpandedGridTile a, ExpandedGridTile b)
        => a.Column < b.Column + b.Columns && b.Column < a.Column + a.Columns
            && a.Row < b.Row + b.Rows && b.Row < a.Row + a.Rows;

    protected static bool TryConstrain(ExpandedGridTile? tile, out ExpandedGridTile constrained)
    {
        constrained = null!;
        if (tile is null || !Enum.IsDefined(tile.Item)) return false;
        string? letter = tile.Item == ExpandedItem.Storage ? NormalizeLetter(tile.Letter) : null;
        if (tile.Item == ExpandedItem.Storage && letter is null) return false;
        int columns = Math.Clamp(tile.Columns, 1, ColumnCount);
        int rows = RowsFor(tile.Item, tile.Rows);
        constrained = tile with
        {
            Letter = letter,
            Column = columns == ColumnCount ? 0 : Math.Clamp(tile.Column, 0, ColumnCount - columns),
            Row = Math.Clamp(tile.Row, 0, MaxRows - rows),
            Columns = columns,
            Rows = rows
        };
        return true;
    }

    // How many rows a tile may take: only what shows more when taller can be taller. The gauges gain their graphs from two rows,
    // memory puts its bar under its figure, the process list shows more rows; a rate, a drive, power and the frame rate are one line.
    public const int TallestList = 10, TallestGraph = 8;
    public static (int Min, int Max) RowRange(ExpandedItem item) => item switch
    {
        ExpandedItem.Processes => (2, TallestList),
        ExpandedItem.Cpu or ExpandedItem.Gpu => (1, TallestGraph),
        ExpandedItem.Memory => (1, 2),
        _ => (1, 1)
    };

    protected static int RowsFor(ExpandedItem item, int rows)
    {
        var (min, max) = RowRange(item);
        return Math.Clamp(rows, min, max);
    }

    protected static string? NormalizeLetter(string? letter)
    {
        var normalized = letter?.Trim().ToUpperInvariant();
        return normalized is [>= 'A' and <= 'Z', ':'] ? normalized : null;
    }

    protected static bool SameLetter(string? a, string? b)
        => StringComparer.OrdinalIgnoreCase.Equals(a?.Trim(), b?.Trim());

    protected static (ExpandedItem Item, string? Letter) Key(ExpandedGridTile tile)
        => (tile.Item, tile.Item == ExpandedItem.Storage ? NormalizeLetter(tile.Letter) : null);
}
