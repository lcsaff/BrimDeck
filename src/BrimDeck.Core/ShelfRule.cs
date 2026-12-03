namespace BrimDeck.Core;

// A category's rule (ShelfCategory.Rule): what a new copy, or a file added to the file transfer, must be like to go into the
// category by itself. It only adds: anything can still be put in a category by hand, and taking an entry out by hand holds
// until it is copied again. A condition not filled in yet is passed over; a rule with none filled in, or with a regular
// expression that does not read, adds nothing.
public enum RuleMatch { Any, All }
// Kind, Text, Site and Source are the clipboard's; FileType, Extension, FileName and Folder the file transfer's.
public enum RuleField { Kind, Text, Site, Source, FileType, Extension, FileName, Folder }
// How Text and FileName are compared. Format (Text only) takes a TextFormat's name as its value.
public enum RuleTest { Contains, StartsWith, EndsWith, Format, Regex }
public enum TextFormat { Email, Phone, Path, IpAddress, Number, Commit }
public enum FileKind { Folder, Image, Document, Spreadsheet, Presentation, Pdf, Archive, Installer, Video, Audio, Code }

public sealed class ShelfRule
{
    public RuleMatch Match { get; set; } = RuleMatch.Any;
    public List<RuleCondition> Conditions { get; set; } = [];
}

public sealed class RuleCondition
{
    public RuleField Field { get; set; }
    public RuleTest Test { get; set; }
    // Kind: ContentKind names (ClipContent); FileType: FileKind names.
    public List<string> Values { get; set; } = [];
    // Text and FileName: the text, the TextFormat's name or the pattern. Site, Source and Extension: items separated by commas.
    // Folder: the folder's path.
    public string Value { get; set; } = "";
}
