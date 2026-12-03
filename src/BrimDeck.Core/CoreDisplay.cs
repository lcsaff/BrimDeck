namespace BrimDeck.Core;

// How the processor's cores are drawn: as columns, as a dot matrix (one square per logical processor), or by Auto, columns while
// they stay readable and the matrix once the count would make them thinner than that (a machine with 192 threads).
// Saved as a number; a missing or unknown value is Auto.
public enum CoreDisplay { Auto = 0, Columns = 1, Matrix = 2 }

public static class CoreDisplayOptions
{
    public const int MaxPreferredColumns = 64;
    public static int NormalizeColumns(int columns) => columns is >= 0 and <= MaxPreferredColumns ? columns : 0;
}
