using System.Windows;
using System.Windows.Controls;
using BrimDeck.Core;

namespace BrimDeck;

internal sealed partial class SettingsWindow
{
    private FrameworkElement RuleControls()
    {
        const string key = "profileRules";
        var settings = _app.Settings;
        var controls = new FormControls(this);
        var body = new StackPanel();
        foreach (var rule in settings.ProfileRules)
        {
            var form = new StackPanel { Margin = new Thickness(0, 7, 0, 7) };
            EditName(form, rule);
            form.Children.Add(controls.Toggle(Loc.T("启用", "Enabled"), rule.Enabled, value => Edit(rule, next => next.Enabled = value)));
            form.Children.Add(controls.Choice(Loc.T("触发条件", "Trigger"), rule.Trigger,
                [(ProfileTrigger.Running, Loc.T("运行时", "Running")), (ProfileTrigger.Foreground, Loc.T("在前台", "Foreground"))],
                value => Edit(rule, next => next.Trigger = value), nameof(rule.Trigger)));
            var choices = new[] { (Guid.Empty, Loc.T("保持当前方案", "Keep current profile")) }
                .Concat(settings.Profiles.Select(profile => (profile.Id, profile.Name))).ToArray();
            form.Children.Add(controls.Choice(Loc.T("切换到", "Switch to"), rule.Profile ?? Guid.Empty, choices,
                value => Edit(rule, next => next.Profile = value == Guid.Empty ? null : value), nameof(rule.Profile)));
            form.Children.Add(controls.Toggle(Loc.T("临时点击穿透", "Enable mouse pass-through"), rule.ClickThrough,
                value => Edit(rule, next => next.ClickThrough = value)));
            foreach (var display in _app.Displays)
            {
                var current = rule.Displays.FirstOrDefault(item => item.Id == display.Id);
                var options = new[] { ("inherit", Loc.T("沿用显示设置", "Use display settings")),
                        ("hide", Loc.T("隐藏", "Hide")), ("current", Loc.T("显示当前方案", "Show current profile")) }
                    .Concat(settings.Profiles.Select(profile => (profile.Id.ToString("D"), profile.Name))).ToArray();
                form.Children.Add(controls.Choice(display.Name, current is null ? "inherit" : current.Hidden ? "hide" :
                    current.Profile?.ToString("D") ?? "current", options, value => Edit(rule, next =>
                {
                    next.Displays.RemoveAll(item => item.Id == display.Id);
                    if (value != "inherit")
                        next.Displays.Add(new ProfileRuleDisplay { Id = display.Id, Name = display.Name, Hidden = value == "hide",
                            Profile = Guid.TryParse(value, out var id) ? id : null });
                }), display.Id));
            }
            var actions = new WrapPanel();
            int index = settings.ProfileRules.IndexOf(rule);
            AddButton(actions, Loc.T("上移", "Move up"), () => Move(rule, -1), index > 0);
            AddButton(actions, Loc.T("下移", "Move down"), () => Move(rule, +1), index < settings.ProfileRules.Count - 1);
            AddButton(actions, Loc.T("移除", "Remove"), () => Change(next => next.ProfileRules.RemoveAll(item => item.Id == rule.Id)));
            form.Children.Add(actions);
            body.Children.Add(new Expander { Header = rule.Name, Content = form });
        }
        EditName(body, null);
        var group = new Expander { Header = Loc.T("自动方案规则", "Automatic profile rules"),
            Content = body, IsExpanded = _openLayouts.Contains(key) };
        group.Expanded += (_, _) => _openLayouts.Add(key);
        group.Collapsed += (_, _) => _openLayouts.Remove(key);
        return group;

        void Edit(ProfileRule rule, Action<ProfileRule> edit) => Change(next =>
        {
            if (next.ProfileRules.FirstOrDefault(item => item.Id == rule.Id) is { } saved) edit(saved);
        });

        void Move(ProfileRule rule, int direction) => Change(next =>
        {
            var rules = next.ProfileRules;
            int index = rules.FindIndex(item => item.Id == rule.Id);
            int to = index + direction;
            if (index >= 0 && to >= 0 && to < rules.Count) (rules[index], rules[to]) = (rules[to], rules[index]);
        });

        void EditName(Panel target, ProfileRule? rule)
        {
            var name = new TextBox { Text = rule?.Name ?? "", MinWidth = 135 };
            var path = new TextBox { Text = rule?.Path ?? "", MinWidth = 135 };
            target.Children.Add(controls.Row(Loc.T("进程名称", "Process name"), name));
            target.Children.Add(controls.Row(Loc.T("可执行文件路径", "Executable path"), path));
            AddButton(target, rule is null ? Loc.T("添加规则", "Add rule") : Loc.T("应用", "Apply"), () =>
            {
                if (string.IsNullOrWhiteSpace(name.Text) && string.IsNullOrWhiteSpace(path.Text)) return;
                if (rule is null) Change(next => next.ProfileRules.Add(new ProfileRule { Name = name.Text, Path = path.Text }));
                else Edit(rule, next => { next.Name = name.Text; next.Path = path.Text; });
            }, rule is not null || settings.ProfileRules.Count < Profiles.MaximumRules);
        }
    }

    private static void AddButton(Panel panel, string text, Action click, bool enabled = true)
    {
        var button = new Button { Content = text, IsEnabled = enabled, Margin = new Thickness(3) };
        button.Click += (_, _) => click();
        panel.Children.Add(button);
    }
}
