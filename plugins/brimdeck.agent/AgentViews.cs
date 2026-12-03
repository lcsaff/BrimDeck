using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.Core.Agents;
using BrimDeck.DesktopContracts;

namespace BrimDeck.Agent;

public sealed partial class AgentPlugin
{
    private string CompactText()
    {
        if (AgentStacks.Of(Active) is not { } stack) return "";
        var status = stack.Label switch
        {
            AgentLabel.Approval => Loc.T("等待审批", "Approval needed"),
            AgentLabel.Question => Loc.T("等待回答", "Question"),
            AgentLabel.Waiting => Loc.T($"{stack.Count} 项待处理", $"{stack.Count} waiting"),
            AgentLabel.Working => Loc.T($"{stack.Count} 个会话工作中", $"{stack.Count} working"),
            AgentLabel.Elapsed => AgentStacks.Elapsed(DateTimeOffset.UtcNow - stack.Front.Since),
            _ => Loc.T("已完成", "Done")
        };
        return $"{stack.Front.Name}  {status}";
    }

    private string HookCommand()
    {
        using var bundled = _context.OpenExternalFile("helpers/brim.exe");
        return HookBrim.Choose(bundled?.Name ?? "", Environment.GetEnvironmentVariable(HookBrim.Variable), File.Exists);
    }

    public IReadOnlyList<string> MissingHooks(IReadOnlyList<string> seen)
    {
        var paths = AgentPaths.Current();
        var command = HookCommand();
        return [.. seen.Select(AgentHarnesses.Find).OfType<AgentHarness>()
            .Where(harness => AgentHookFiles.State(harness, paths, command) is not (HookState.Installed or HookState.Outdated))
            .Select(harness => harness.Name).Distinct()];
    }

    public FrameworkElement? CreateView(string id, DesktopViewRequest request)
    {
        if (!_active) return null;
        if (id == SettingsId) return SettingsView(request);
        if (id != CompactId) return null;
        var ink = request.Palette["textPrimary"];
        var label = new CompactWords("", 12 * request.Scale,
            request.Readable(Color.FromArgb(ink.A, ink.R, ink.G, ink.B), 4.5).ToString(), request.PanelFont)
            { Height = CompactGeometry.Whole(16 * request.Scale), VerticalAlignment = VerticalAlignment.Center };
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) => Refresh();
        label.Loaded += (_, _) => { Changed += Refresh; Refresh(); };
        label.Unloaded += (_, _) => { Changed -= Refresh; timer.Stop(); };
        label.IsVisibleChanged += (_, _) => Refresh();
        Refresh();
        return label;

        void Refresh()
        {
            label.Text = request.Options["NoticeStripAgents"]?.GetValue<bool>() == false ? "" : CompactText();
            AutomationProperties.SetName(label, label.Text);
            label.ToolTip = string.Join(Environment.NewLine, Active.Select(s => s.Name + " · " + s.Shown));
            if (label.IsLoaded && label.IsVisible && _active && AgentStacks.Of(Active)?.Label == AgentLabel.Elapsed) timer.Start(); else timer.Stop();
        }
    }

    private StackPanel SettingsView(DesktopViewRequest request) => new AgentSettingsView(request, _context, this, HookCommand, _noticeSettings?.Invoke());

    private JsonObject Read(string? profile) => _context.ReadSettings(profile) as JsonObject ?? new();
    private void Set(string? profile, string key, JsonNode? value)
    {
        if (!_active) return;
        var node = Read(profile); node[key] = value; _context.WriteSettings(profile, node);
    }
    private void ListSetting(string key, string id, bool add)
    {
        var values = Read(null)[key]?.Deserialize<List<string>>() ?? [];
        values.RemoveAll(value => value == id);
        if (add) values.Add(id);
        Set(null, key, JsonSerializer.SerializeToNode(values));
    }
}
