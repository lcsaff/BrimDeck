using System.IO;
using BrimDeck.Core;

internal static class ThemeFixtures
{
    // These executables exercise rendering and editing without creating a desktop plugin host.
    internal static void Load()
    {
        var files = Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory, "ThemeFixtures"), "*.json");
        PanelThemes.UseContributions(files.ToDictionary(path => Path.GetFileNameWithoutExtension(path), File.ReadAllText));
    }
}
