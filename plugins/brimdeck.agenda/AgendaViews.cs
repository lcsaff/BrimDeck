using BrimDeck.Core;
using BrimDeck.Core.Agenda;
using BrimDeck.DesktopContracts;
using Microsoft.Win32;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace BrimDeck.Agenda;

public sealed partial class AgendaPlugin
{
    public FrameworkElement? CreateView(string contributionId, DesktopViewRequest request)
    {
        if (_environment?.ViewHost?.Invoke(request.ProfileId) is not { } host || _center is null) return null;
        if (contributionId == "brimdeck.agenda.settings")
        {
            _settingsCanNotify = host.AgendaData.CanNotify;
            return request.Controls is {} controls
                ? new AgendaSettingsView(this,host,controls,()=>Habits,EditAgendaSettings,route=>_desktop?.OpenSettings(route,null)).Build():null;
        }
        if (contributionId == "brimdeck.agenda.compact") return new AgendaCompactPanel(this,host,request);
        if (contributionId != "brimdeck.agenda.page") return null;
        var page = CreatePage(host);
        var data = host.AgendaData;
        double width = request.Options["page.width"]?.GetValue<double>() ?? host.PanelSettings.AgendaWidth;
        double height = request.Options["page.height"]?.GetValue<double>() ?? host.PanelSettings.AgendaHeight;
        var content = new PlannerPageContainer(page, request.Scale);
        content.ArrangePage(width, height, PanelHeader.ForPanel(height).Row);
        bool Active() => _context is { Lifetime.IsCancellationRequested: false };
        void Refresh() { if (Active()) page.Show(); }
        var minute = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        minute.Tick += (_, _) => Refresh();
        page.Element.Loaded += (_, _) =>
        {
            if (!Active()) return;
            data.Changed += Refresh; minute.Start(); Refresh();
        };
        page.Element.Unloaded += (_, _) => { data.Changed -= Refresh; minute.Stop(); };
        return content;
    }

    private FrameworkElement SettingsForm(IAgendaViewHost host)
    {
        var panel = new StackPanel();
        var settings = Habits;
        var result = new TextBlock { TextWrapping = TextWrapping.Wrap };
        string T(string zh, string en) => Loc.T(zh, en);
        void Save<T>(string property, T value)
        {
            if (_context is not { } context || context.Lifetime.IsCancellationRequested) return;
            var json = context.ReadSettings(null) as JsonObject ?? new();
            json[property] = JsonSerializer.SerializeToNode(value);
            context.WriteSettings(null, json);
            _center?.ApplySettings();
        }
        void Choice<T>(string property, string title, T selected, IEnumerable<T> options, Func<T, string> caption)
        {
            var values = options.ToList();
            var field = new StackPanel { Margin = new Thickness(0, 5, 0, 5) };
            field.Children.Add(new TextBlock { Text = title });
            var combo = new ComboBox { ItemsSource = values.Select(caption).ToArray(), SelectedIndex = values.IndexOf(selected) };
            System.Windows.Automation.AutomationProperties.SetName(combo, title);
            combo.SelectionChanged += (_, _) => { if (combo.SelectedIndex >= 0) Save(property, values[combo.SelectedIndex]); };
            field.Children.Add(combo);
            panel.Children.Add(field);
        }
        void Toggle(string property, string label, bool value)
        {
            var box = new CheckBox { Content = label, IsChecked = value, Margin = new Thickness(0, 5, 0, 5) };
            box.Click += (_, _) => Save(property, box.IsChecked == true);
            panel.Children.Add(box);
        }
        if (!host.AgendaData.CanNotify)
            panel.Children.Add(new TextBlock { Text = T("启用通知插件和动态通知后可接收日程提醒。", "Enable the notifications plugin and dynamic notices to receive event reminders."), TextWrapping = TextWrapping.Wrap });
        Choice(nameof(settings.AgendaStripMode), T("收起时显示", "On the island"), settings.AgendaStripMode, Enum.GetValues<AgendaStripMode>(),
            v => v == AgendaStripMode.Auto ? T("自动", "Auto") : T("全部", "All"));
        Toggle(nameof(settings.AgendaStripEvents), T("显示日程", "Show events"), settings.AgendaStripEvents);
        Choice(nameof(settings.AgendaStripEventForm), T("日程形式", "Event details"), settings.AgendaStripEventForm, Enum.GetValues<AgendaStripEventForm>(),
            v => v == AgendaStripEventForm.Title ? T("时间和标题", "Time and title") : T("只显示时间", "Time only"));
        Toggle(nameof(settings.AgendaStripTodos), T("显示待办", "Show to-dos"), settings.AgendaStripTodos);
        Choice(nameof(settings.AgendaStripTodoForm), T("待办形式", "To-do details"), settings.AgendaStripTodoForm, Enum.GetValues<AgendaStripTodoForm>(),
            v => v == AgendaStripTodoForm.Count ? T("未完成数量", "Number unfinished") : T("第一条的文字", "First one's words"));
        Toggle(nameof(settings.AgendaStripNote), T("显示便签", "Show note"), settings.AgendaStripNote);
        Choice(nameof(settings.AgendaWeekStart), T("每周第一天", "Week starts on"), settings.AgendaWeekStart, Enum.GetValues<AgendaWeekStart>(),
            v => v == AgendaWeekStart.Monday ? T("周一", "Monday") : T("周日", "Sunday"));
        Choice(nameof(settings.AgendaEventMinutes), T("新日程的默认时长", "A new event lasts"), settings.AgendaEventMinutes, AgendaCalendar.EventLengths,
            v => T($"{v} 分钟", Loc.Count(v, "minute", "minutes")));
        foreach (bool allDay in new[] { false, true })
            Choice<int?>(allDay ? nameof(settings.AgendaRemindAllDay) : nameof(settings.AgendaRemindTimed),
                allDay ? T("全天日程的默认提醒", "A new all-day event reminds") : T("新日程的默认提醒", "A new event reminds"),
                settings.AgendaRemind(allDay), new int?[] { null }.Concat(AgendaReminders.Choices(allDay).Select(v => (int?)v)), v => AgendaReminders.Text(v, allDay));
        Choice(nameof(settings.AgendaSnoozeMinutes), T("稍后提醒", "Remind again after"), settings.AgendaSnoozeMinutes, AgendaReminders.SnoozeChoices, AgendaReminders.SnoozeText);
        Choice(nameof(settings.AgendaLeftTodos), T("未完成的待办", "Unfinished to-dos"), settings.AgendaLeftTodos, Enum.GetValues<AgendaLeftTodos>(),
            v => v == AgendaLeftTodos.Move ? T("移到今天", "Move to today") : T("询问", "Ask"));
        Choice(nameof(settings.AgendaDoneTodos), T("已完成的待办", "Completed to-dos"), settings.AgendaDoneTodos, Enum.GetValues<AgendaDoneTodos>(),
            v => v switch { AgendaDoneTodos.Stay => T("原位", "In place"), AgendaDoneTodos.Last => T("最后", "At the end"), _ => T("隐藏", "Hidden") });
        Toggle(nameof(settings.AgendaFromNotices), T("从通知识别日程", "Find events in notices"), settings.AgendaFromNotices);
        var data = host.AgendaData;
        panel.Children.Add(new TextBlock { Text = data.FilePath, TextWrapping = TextWrapping.Wrap });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        void Button(string label, Action action)
        {
            var button = new Button { Content = label, Margin = new Thickness(2) };
            button.Click += (_, _) =>
            {
                try { action(); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or FormatException or ArgumentException)
                { result.Text = ex.Message; }
            };
            buttons.Children.Add(button);
        }
        Button(T("导出…", "Export…"), () =>
        {
            var dialog = new SaveFileDialog { DefaultExt = ".json", Filter = "JSON (*.json)|*.json", FileName = $"BrimDeck-agenda-{DateTime.Today:yyyyMMdd}.json" };
            if (dialog.ShowDialog() != true) return;
            File.WriteAllText(dialog.FileName, AgendaStore.Serialize(data.Book.Snapshot()));
            result.Text = T("已导出", "Exported");
        });
        Button(T("导入…", "Import…"), () =>
        {
            var dialog = new OpenFileDialog { Filter = "JSON (*.json)|*.json", CheckFileExists = true };
            if (dialog.ShowDialog() != true) return;
            var added = data.Book.Import(AgendaStore.Parse(File.ReadAllText(dialog.FileName)));
            result.Text = T($"已导入 {added.Events} 个日程、{added.Todos} 条待办、{added.Notes} 天的便签", $"Imported {added.Events} events, {added.Todos} to-dos and notes for {added.Notes} days");
        });
        panel.Children.Add(buttons); panel.Children.Add(result);
        return panel;
    }
}
