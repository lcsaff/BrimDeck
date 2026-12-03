namespace BrimDeck.Core;

// Selected before desktop services and plugin instances start. CLI tools retain the standard user path.
public static class AppDataDirectory
{
    public static string Path { get; internal set; } = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BrimDeck");
}
