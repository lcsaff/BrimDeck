namespace BrimDeck.Core;

// Claude Code and the Codex CLI inside WSL keep their session records in the distribution's own file system, which
// Windows reaches at \\wsl.localhost\<distribution>. Reading those paths starts a stopped distribution, so they are only
// visited when the user has asked for it.
public sealed record WslHome(string Distribution, string Claude, string Codex);

public static class WslLocations
{
    public static IReadOnlyList<WslHome> Discover() =>
        WslDistributions.Installed().SelectMany(name => Homes(name, @"\\wsl.localhost\" + name)).ToList();

    // The home folders of one distribution (root and every user under /home) that hold Claude or Codex records.
    public static IReadOnlyList<WslHome> Homes(string distribution, string distributionRoot)
    {
        var result = new List<WslHome>();
        try
        {
            var homes = new List<string> { Path.Combine(distributionRoot, "root") };
            var users = Path.Combine(distributionRoot, "home");
            if (Directory.Exists(users)) homes.AddRange(Directory.EnumerateDirectories(users));
            foreach (var home in homes)
            {
                var claude = Path.Combine(home, ".claude"); var codex = Path.Combine(home, ".codex");
                bool hasClaude = Directory.Exists(Path.Combine(claude, "projects")), hasCodex = Directory.Exists(codex);
                if (hasClaude || hasCodex) result.Add(new(distribution, hasClaude ? claude : "", hasCodex ? codex : ""));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return result;
    }
}
