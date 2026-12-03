using System.Text.Json.Serialization;

namespace BrimDeck.Core;

// The clipboard and file transfer page: what it keeps and the rules for keeping it. The clipboard column holds copied text and
// pictures and the phrases the user writes; the file transfer column holds the places of files, never copies of them.

public enum ClipKind { Text, Link, Code, Color, Image }

public sealed class ClipEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public ClipKind Kind { get; set; }
    // The plain text of a text entry; empty for a picture.
    public string Text { get; set; } = "";
    // The rich forms the copying application also offered (HTML, RTF), pasted with the text unless pasting as plain text. They are
    // kept in files of their own beside the history, read only to paste (ShelfService), as they are often many times the text and
    // the page never shows them. Histories saved before held them here; read in, they are moved to those files (TakeRich).
    [JsonPropertyName("Html"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? SavedHtml { get; set; }
    [JsonPropertyName("Rtf"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? SavedRtf { get; set; }
    // A picture's size in pixels; the picture itself is kept in its own file beside the history (ShelfFiles).
    public int PixelWidth { get; set; }
    public int PixelHeight { get; set; }
    public DateTimeOffset Copied { get; set; }
    // The application that copied it (process name), shown in the details; empty for a phrase.
    public string Source { get; set; } = "";
    // The categories it is in, "常用" among them; an entry can be in several.
    public List<Guid> Categories { get; set; } = [];
    // The first of them, also written for the versions up to 1.3.0-alpha.2, which knew one category per entry and read only this.
    [JsonPropertyName("Category")] public Guid? LegacyCategory { get => ShelfCategory.First(Categories); set => ShelfCategory.AddLegacy(Categories, value); }
    // A phrase the user wrote here instead of copying it.
    public bool Manual { get; set; }
}

public sealed class TransferFile
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Path { get; set; } = "";
    public DateTimeOffset Added { get; set; }
    // The categories it is in; a file can be in several. "Category" as for ClipEntry.
    public List<Guid> Categories { get; set; } = [];
    [JsonPropertyName("Category")] public Guid? LegacyCategory { get => ShelfCategory.First(Categories); set => ShelfCategory.AddLegacy(Categories, value); }
    [JsonIgnore] public string Name => System.IO.Path.GetFileName(Path.TrimEnd('\\', '/')) is { Length: > 0 } name ? name : Path;
}

public sealed class ShelfCategory
{
    // The "Category" of the versions with one category per entry (ClipEntry.LegacyCategory): written as the first, read in first.
    internal static Guid? First(List<Guid> categories) => categories.Count > 0 ? categories[0] : null;
    internal static void AddLegacy(List<Guid> categories, Guid? id)
    {
        if (id is { } known && !categories.Contains(known)) categories.Insert(0, known);
    }

    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    // "#RRGGBB", taken from the theme's swatches when the category is made.
    public string Color { get; set; } = "#9CB9FF";
    // Clipboard only: whether its entries are kept until deleted, or go with the history (at exit, or after the time it is kept
    // for: DeckSettings.ClipboardKeepHistory). "常用" always keeps. A category made now starts going with the history
    // (AddCategory); one saved before the choice existed has none and stays kept, as every category was then.
    [JsonPropertyName("Keep")] public bool? KeepChosen { get; set; }
    [JsonIgnore] public bool Keep { get => KeepChosen ?? true; set => KeepChosen = value; }
    // What goes in by itself (ShelfRules); null when nothing does.
    public ShelfRule? Rule { get; set; }
}

public enum ShelfSide { Clipboard, Files }

public sealed class ShelfData
{
    // "常用", the clipboard's own category: always first, never renamed or deleted; the phrases the user writes go there.
    public static readonly Guid Favorites = new("5f1c2b7e-0c4a-4f2e-9a61-3d2f8e1b6c01");

    public List<ClipEntry> Clips { get; set; } = [];
    public List<TransferFile> Files { get; set; } = [];
    public List<ShelfCategory> ClipCategories { get; set; } = [new ShelfCategory { Id = Favorites, Name = "常用" }];
    public List<ShelfCategory> FileCategories { get; set; } = [];

}

// What dragging files out of the file transfer with the left button does (DeckSettings.TransferDragOut); the right button does
// the other. Move lets the target move the originals; a target that only takes copies (a chat window, a browser) still copies
// them. Files moved away leave the list.
public enum TransferDragOut { Copy, Move }

// How long the history is kept past an exit (DeckSettings.ClipboardKeepFor): 1, 7 or 30 days.
public enum HistoryLength { Day, Week, Month }

// How the page shows its two columns: side by side with a divider between them, or as two cards, one in front over most of the
// width and the other behind it, showing only its side strip (the clipboard at the left, the file transfer at the right).
public enum ShelfArrangement { Split, Stacked }

// Which of the page's columns are shown: both, or one of them over the whole width.
public enum ShelfShown { Both, Clipboard, Files }

public enum ShelfTier { Compact, Standard, Spacious }

// How the clipboard shows its entries: one line each; three lines high, the text on up to three lines at the left and three lines
// of facts at the right (when it was copied, what it holds, its categories); or as blocks in as many columns as the width holds.
public enum ClipView { Single, Three, Blocks }

// How the file transfer shows its files: one line each; two lines, a large icon with the name and, under it, the size and date;
// large icons over the names in as many columns as the width holds (Grid), in one row that scrolls sideways (Row), or in one
// column (Column).
public enum FileView { Single, Two, Grid, Row, Column }

public static class ShelfColumnPreference
{
    public const double Default = 40;
    public const double Minimum = 20;
    public const double SingleColumnMinimum = 8;
    public const double Maximum = 80;

    public static double Clamp(double share, FileView view) => double.IsFinite(share)
        ? Math.Clamp(share, view == FileView.Column ? SingleColumnMinimum : Minimum, Maximum) : Default;
}
