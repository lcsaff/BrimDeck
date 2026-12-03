using System.Text.RegularExpressions;
using BrimDeck.Core;

// Guard the active plugin boundaries rather than retired host presenters. Every compact word must use the shared ink renderer;
// the Windows line check renders these same controls, and this map makes each CompactPart require a rendering fixture.
static class CompactTextRuleTests
{
    // Only active production components, with method boundaries where a file also holds expanded pages.
    private static readonly (string File, string? From, string? To)[] Sources =
    [
        ("plugins/brimdeck.monitor/Views/MonitorStrip.cs", null, null),
        ("plugins/brimdeck.devices/Views/DeviceStrip.cs", null, null),
        ("plugins/brimdeck.agenda/AgendaStripView.cs", null, null),
        ("plugins/brimdeck.shelf/ShelfCompactBadge.cs", null, null),
        ("plugins/brimdeck.weather/CompactWeatherBadge.cs", null, null),
        ("plugins/brimdeck.notices/NoticeCompactStacks.cs", null, null),
        ("plugins/brimdeck.notices/NoticesPlugin.Compact.cs", null, null),
        ("plugins/brimdeck.agent/AgentViews.cs", "public FrameworkElement? CreateView(", "private StackPanel SettingsView("),
        ("plugins/brimdeck.usage/UsagePlugin.cs", "private static FrameworkElement CompactRing(", "public async ValueTask DisposeAsync("),
        ("plugins/brimdeck.music/MusicViews.CompactTitle.cs", null, null),
    ];

    // What puts text in the row past CompactText.
    private const string Bypass = @"\bnew\s+(TextBlock|TextBox|Label|AccessText|Glyphs|FormattedText)\b|\.DrawText\s*\(|\bUI\.(Text|Line|Centered|Fixed|InkCentered)\s*\(|\bBaselineKept\s*\(|\bAgendaFields\.Words\s*\(";

    // Each part of the row and what the line check builds it with: a new part goes here and in the check's Parts.
    private static readonly Dictionary<CompactPart, string> Measured = new()
    {
        [CompactPart.Rings] = "visuals.QuotaRing(",
        [CompactPart.Music] = "visuals.MusicPart(\"brimdeck.music.compact\"",
        [CompactPart.Monitor] = "new MonitorStrip(",
        [CompactPart.Equalizer] = "visuals.MusicPart(\"brimdeck.music.equalizer\"",
        [CompactPart.Clock] = "visuals.Create(\"brimdeck.clock.compact\"",
        [CompactPart.Transfer] = "visuals.FileBadge(",
        [CompactPart.Devices] = "new DeviceStrip(",
        [CompactPart.Notices] = "(\"notices\"",
        [CompactPart.Agents] = "visuals.Create(\"brimdeck.agent.compact\"",
        [CompactPart.Agenda] = "visuals.AgendaRow(",
        [CompactPart.Weather] = "CompactWeatherBadge.Build(",
    };

    public static void Run(Action<string, bool> check)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "BrimDeck.sln"))) root = root.Parent;
        if (root is null) { check("Collapsed row text: the source tree is found", false); return; }
        string Read(string path) => File.ReadAllText(Path.Combine(root.FullName, path));
        var found = new List<string>();
        foreach (var (file, from, to) in Sources)
        {
            string text = Read(file);
            int start = from is null ? 0 : text.IndexOf(from, StringComparison.Ordinal);
            int end = to is null ? text.Length : text.IndexOf(to, Math.Max(0, start), StringComparison.Ordinal);
            if (start < 0 || end < start) { found.Add(file + ": compact boundary not found"); continue; }
            string code = Regex.Replace(text[start..end], @"//[^\r\n]*", "");
            foreach (Match match in Regex.Matches(code, Bypass))
            {
                int line = text[..start].Count(ch => ch == '\n') + code[..match.Index].Count(ch => ch == '\n') + 1;
                found.Add($"{file}:{line} {match.Value.Trim()}");
            }
        }
        check("Collapsed row text: active plugin controls draw words through CompactText or CompactWords" +
            (found.Count > 0 ? $" ({string.Join("; ", found)})" : ""), found.Count == 0);

        // These renderers also serve full pages. Their compact branch must use the shared renderer with an owner, and the
        // live compact factories must select that branch. ClockFace has its own shape renderer and reports each run.
        bool Scroller(string file) => Regex.IsMatch(Read(file),
            @"if\s*\(CenterCompactInk\s*&&\s*!Wrap\s*&&\s*Tail.Length\s*==\s*0\)\s*(?:BrimDeck\.DesktopContracts\.)?CompactText.Draw\(dc,\s*this,");
        check("Collapsed row text: scrolling package and host rows use owner-aware ink centering",
            Scroller("plugins/brimdeck.music/MusicPageDrawing.cs") && Scroller("src/BrimDeck/PanelMarquee.cs") &&
            Read("plugins/brimdeck.music/MusicViews.CompactTitle.cs").Contains("CenterCompactInk = true", StringComparison.Ordinal) &&
            Read("src/BrimDeck/PanelPresentation.cs").Contains("CenterCompactInk = true", StringComparison.Ordinal) &&
            Read("plugins/brimdeck.clock/ClockFace.cs").Contains("CompactText.Record(new CompactText.Piece(this,", StringComparison.Ordinal));

        string lineCheck = File.ReadAllText(Path.Combine(root.FullName, "tests", "BrimDeck.IslandChecks", "CompactLineChecks.cs"));
        var unknown = Enum.GetValues<CompactPart>().Where(part => !Measured.ContainsKey(part)).ToList();
        var missing = Measured.Where(part => !lineCheck.Contains(part.Value, StringComparison.Ordinal)).Select(part => part.Key).ToList();
        check("Collapsed row text: every part of the row is measured by the line check (tests/BrimDeck.IslandChecks, \"line\")" + (unknown.Count + missing.Count > 0
            ? $" ({string.Join(", ", unknown.Concat(missing))}: build it in CompactLineChecks.Parts and enter it in CompactTextRuleTests.Measured)" : ""),
            unknown.Count == 0 && missing.Count == 0);
    }
}
