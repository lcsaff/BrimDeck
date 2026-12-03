using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;
using BrimDeck.Core;
using BrimDeck.Core.Agents;
using BrimDeck.Core.Notices;
using BrimDeck.DesktopContracts;

namespace BrimDeck.Notices;

public sealed partial class NoticesPlugin
{
    private sealed partial class NoticePageView
    {
        private const string SessionPrefix = "agent-session:";
        private readonly Dictionary<string, (Notice Notice, string Look)> _sessionNotices = new(StringComparer.Ordinal);
        private readonly Dictionary<string, (int Rank, long Time)> _sessionPlaces = new(StringComparer.Ordinal);
        private IAgentDesktop? _agents;
        private string? _turnsOf;
        private int _turnShown;
        private int _sessionLayoutRevision;
        private FrameworkElement? _sessionSummary;

        private void AttachSessions()
        {
            _agents = _desktop.Provider<IAgentDesktop>();
            if (_agents is not null) _agents.Changed += QueueRefresh;
            ResetSessionPlaces();
        }

        private void DetachSessions()
        {
            if (_agents is not null) _agents.Changed -= QueueRefresh;
            _agents = null;
            _sessionNotices.Clear();
            ResetSessionPlaces();
        }

        private void ResetSessionPlaces()
        {
            _sessionPlaces.Clear();
            _turnsOf = null;
            _turnShown = 0;
        }

        private static string SessionKey(string harness, string id) => SessionPrefix + harness + ":" + id;
        private static string SessionKey(AgentSession session) => SessionKey(session.Harness, session.Id);

        private Dictionary<string, AgentSession> PageSessions()
        {
            var sessions = (_agents?.All ?? []).ToDictionary(SessionKey, StringComparer.Ordinal);
            foreach (string gone in _sessionNotices.Keys.Where(key => !sessions.ContainsKey(key)).ToArray()) _sessionNotices.Remove(gone);
            foreach (string gone in _sessionPlaces.Keys.Where(key => !sessions.ContainsKey(key)).ToArray()) _sessionPlaces.Remove(gone);
            return sessions;
        }

        private static string? HookSession(Notice notice) => notice.Origin != NoticeOrigin.Test &&
            (AgentKeys.Ask(notice.ReplaceKey) ?? AgentKeys.Done(notice.ReplaceKey) ?? AgentKeys.Started(notice.ReplaceKey)) is var (harness, id)
                ? SessionKey(harness, id) : null;

        private Notice SessionNotice(AgentSession session)
        {
            string key = SessionKey(session);
            string look = string.Join('\u0001', session.Shown, session.Name, session.Project, session.PageState,
                session.UpdatedAt.UtcTicks, session.Since.UtcTicks, session.Prompt, session.Message,
                session.Turns.Count, session.Turns.Count > 0 ? session.Turns[^1].End : AgentTurnEnd.Running);
            if (_sessionNotices.TryGetValue(key, out var kept) && kept.Look == look) return kept.Notice;
            var notice = kept.Notice ?? new Notice
            {
                Id = key, ReplaceKey = key, InstanceKey = key, Origin = NoticeOrigin.Internal, Viewed = true, Category = NoticeCategory.Info
            };
            notice.AppKey = "cli:" + session.Name;
            notice.AppName = session.Name;
            notice.AppId = session.Harness;
            notice.Title = session.Shown;
            notice.Context = session.Project;
            notice.IconRef = "agent:" + session.Harness;
            notice.CreatedAt = session.StartedAt;
            notice.ReceivedAt = notice.UpdatedAt = session.UpdatedAt;
            notice.Revision++;
            _sessionNotices[key] = (notice, look);
            return notice;
        }

        private sealed record SessionRow(NoticeListItem Item, int Rank, long Time);

        private List<SessionRow> SessionRows(Dictionary<string, AgentSession> sessions, IReadOnlyList<Notice> notices,
            NoticeListFilter filter, IReadOnlyList<string> terms, DateTimeOffset now)
        {
            var rows = new List<SessionRow>();
            if (filter.Family is not (NoticeFamily.All or NoticeFamily.Agents)) return rows;
            var hooks = notices.Where(notice => HookSession(notice) is not null)
                .ToLookup(notice => HookSession(notice)!, StringComparer.Ordinal);
            foreach (var (key, session) in sessions)
            {
                if (filter.UnreadOnly && !hooks[key].Any(notice => _fresh.Contains(notice.Id) || !notice.Viewed)) continue;
                var row = SessionNotice(session);
                if (terms.Count > 0 && !NoticeSearch.Matches(row, terms, filter.CodesHidden)) continue;
                if (!_sessionPlaces.TryGetValue(key, out var rest))
                    _sessionPlaces[key] = rest = (SessionRank(session), session.UpdatedAt.UtcTicks);
                bool unread = hooks[key].Any(notice => !notice.Viewed);
                rows.Add(new(new NoticeListItem(row, () => SessionListRow(row, session, unread, now)), rest.Rank, rest.Time));
            }
            return filter.Family == NoticeFamily.Agents ? rows.OrderBy(row => row.Rank).ThenByDescending(row => row.Time).ToList() : rows;
        }

        private FrameworkElement SessionListRow(Notice notice, AgentSession session, bool unread, DateTimeOffset now)
        {
            var line = new Grid { Margin = new Thickness(8, 7, 8, 7) };
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            line.ColumnDefinitions.Add(new ColumnDefinition());
            var icon = new Grid { Width = 24, Height = 24, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
            icon.Children.Add(Plate(notice, 24));
            if (unread)
                icon.Children.Add(new Ellipse { Width = 7, Height = 7, Fill = _ui.Brush(_ui.Accent), Margin = new Thickness(0, -2, -2, 0),
                    HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top });
            line.Children.Add(icon);
            var texts = new StackPanel();
            SetColumn(texts, 1);
            line.Children.Add(texts);
            var first = new DockPanel();
            var when = Words(NoticeText.Relative(session.UpdatedAt, now), 11, 17, _ui.Tertiary);
            when.Margin = new Thickness(6, 0, 0, 0);
            DockPanel.SetDock(when, Dock.Right);
            first.Children.Add(when);
            first.Children.Add(Words(session.Shown, 12.5, 17, _ui.Primary, FontWeights.SemiBold));
            texts.Children.Add(first);
            var (word, color) = SessionWord(session.PageState);
            var second = Words("", 12, 16, _ui.Secondary);
            second.Inlines.Add(new Run(word + " · ") { Foreground = _ui.Brush(color) });
            second.Inlines.Add(new Run(session.Name + (session.Project.Length > 0 ? " · " + session.Project : "")));
            texts.Children.Add(second);
            AutomationProperties.SetAutomationId(line, notice.Id);
            return line;
        }

        private void SetSessionSummary(IEnumerable<AgentSession> sessions)
        {
            if (_sessionSummary is not null) _history.Children.Remove(_sessionSummary);
            _sessionSummary = null;
            var groups = sessions.GroupBy(SessionRank).OrderBy(group => group.Key).ToArray();
            if (groups.Length == 0) return;
            var summary = new WrapPanel { Margin = new Thickness(0, 3, 0, 0) };
            DockPanel.SetDock(summary, Dock.Top);
            var spoken = new List<string>();
            foreach (var group in groups)
            {
                var (text, color) = group.Key switch
                {
                    0 => (Loc.T("待处理", "waiting"), _ui.Hex("caution")),
                    1 => SessionWord(AgentState.Working), 2 => SessionWord(AgentState.Done), _ => SessionWord(AgentState.Idle)
                };
                var item = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 10, 0) };
                item.Children.Add(new Ellipse { Width = 6, Height = 6, VerticalAlignment = VerticalAlignment.Center,
                    Fill = _ui.Brush(color), Margin = new Thickness(0, 0, 4, 0) });
                string words = $"{group.Count()} {text}";
                item.Children.Add(Words(words, 11, 16, _ui.Secondary));
                summary.Children.Add(item);
                spoken.Add(words);
            }
            AutomationProperties.SetName(summary, string.Join(", ", spoken));
            _sessionSummary = summary;
            _history.Children.Insert(Math.Max(0, _history.Children.Count - 1), summary);
        }

        private static int SessionRank(AgentSession session) => session.PageState switch
        {
            AgentState.Approval or AgentState.Question => 0, AgentState.Working => 1, AgentState.Done => 2, _ => 3
        };

        private (string Text, string Color) SessionWord(AgentState state) => (AgentStateText(state), state switch
        {
            AgentState.Approval or AgentState.Question => _ui.Hex("caution"),
            AgentState.Working => _ui.Hex("working"),
            AgentState.Done => _ui.Hex("success"),
            _ => _ui.Tertiary
        });

        private static string AgentStateText(AgentState state) => state switch
        {
            AgentState.Approval => Loc.T("待批准", "Approval"), AgentState.Question => Loc.T("待回答", "Question"),
            AgentState.Working => Loc.T("运行中", "Working"), AgentState.Started => Loc.T("已启动", "Started"),
            AgentState.Done => Loc.T("已完成", "Done"), AgentState.Idle => Loc.T("空闲", "Idle"), _ => Loc.T("已结束", "Ended")
        };

        private (string Text, string Color) TurnWord(AgentTurn turn, AgentSession session) => turn.End switch
        {
            AgentTurnEnd.Done => SessionWord(AgentState.Done),
            AgentTurnEnd.Stopped => (Loc.T("已停止", "Stopped"), _ui.Tertiary),
            AgentTurnEnd.Unknown => (Loc.T("结果未知", "Ending unknown"), _ui.Tertiary),
            _ => SessionWord(session.PageState is AgentState.Done or AgentState.Idle ? AgentState.Working : session.PageState)
        };

        private static string Minutes(TimeSpan span)
        {
            if (span < TimeSpan.FromMinutes(1)) return Loc.T("不到 1 分钟", "under a minute");
            if (span < TimeSpan.FromHours(1)) return Loc.T($"{(int)span.TotalMinutes} 分钟", $"{(int)span.TotalMinutes} min");
            if (span < TimeSpan.FromDays(1)) return Loc.T($"{(int)span.TotalHours} 小时 {span.Minutes} 分钟", $"{(int)span.TotalHours} h {span.Minutes} min");
            return Loc.T($"{(int)span.TotalDays} 天 {span.Hours} 小时", $"{(int)span.TotalDays} d {span.Hours} h");
        }

        private static string SessionMeta(AgentSession session, DateTimeOffset now) => session.PageState switch
        {
            AgentState.Approval or AgentState.Question => Loc.T("已等待 ", "Waiting for ") + Minutes(now - session.UpdatedAt),
            AgentState.Working => Loc.T("已运行 ", "Running for ") + Minutes(now - session.Since),
            AgentState.Done when session.Turns.Count > 0 && session.Turns[^1].EndedAt is { } ended => Loc.T("用时 ", "Took ") + Minutes(ended - session.Turns[^1].StartedAt),
            _ => ""
        };

        private static string TurnTime(AgentTurn turn, DateTimeOffset now) =>
            turn.EndedAt is { } ended ? Loc.T("用时 ", "took ") + Minutes(ended - turn.StartedAt) : Loc.T("已运行 ", "running for ") + Minutes(now - turn.StartedAt);

        private static string Clock(DateTimeOffset time, DateTimeOffset now)
        {
            var local = time.ToLocalTime();
            return local.ToString(local.Date == now.ToLocalTime().Date ? "HH:mm" : "MM-dd HH:mm", CultureInfo.InvariantCulture);
        }

        private static Notice? AskOf(AgentSession session, IReadOnlyList<Notice> notices) =>
            session.State is AgentState.Approval or AgentState.Question
                ? notices.FirstOrDefault(n => AgentKeys.Ask(n.ReplaceKey) is var (harness, id) && harness == session.Harness && id == session.Id)
                : null;

        private static AgentTurn[] TurnsOf(AgentSession session) => session.Turns.Reverse().ToArray();

        private FrameworkElement SessionColumn(Notice notice, AgentSession session, IReadOnlyList<Notice> notices, DateTimeOffset now, DeckSettings settings)
        {
            var turns = TurnsOf(session);
            bool past = _turnsOf == notice.Id && _turnShown > 0 && _turnShown < turns.Length;
            if (!past && AskOf(session, notices) is { } ask)
                return Focus(ask, [ask], now, settings, session);

            var stack = new DockPanel();
            var turn = past ? turns[_turnShown] : null;
            var (status, color) = turn is null ? SessionWord(session.PageState) : TurnWord(turn, session);
            string aside = turn is null ? SessionMeta(session, now)
                : Loc.T($"{Clock(turn.StartedAt, now)} 开始 · ", $"Started {Clock(turn.StartedAt, now)} · ") + TurnTime(turn, now);
            stack.Children.Add(SessionStatus(status, color, aside));
            stack.Children.Add(SessionHero(notice, session));
            var buttons = SessionButtons(session);
            DockPanel.SetDock(buttons, Dock.Bottom);
            stack.Children.Add(buttons);

            var words = new StackPanel { Margin = new Thickness(0, 0, 0, FootFade) };
            void Add(string label, string text, double gap = 0)
            {
                var head = Words(label, 11.5, 16, _ui.Tertiary);
                head.Margin = new Thickness(0, gap, 0, 4);
                words.Children.Add(head);
                words.Children.Add(SessionText(text));
            }
            var shown = turn ?? turns.FirstOrDefault();
            string prompt = shown?.Prompt is { Length: > 0 } asked ? asked : turn is null ? session.Prompt : "";
            bool ended = turn is not null ? turn.End != AgentTurnEnd.Running : session.PageState is AgentState.Done or AgentState.Idle;
            string reply = shown?.Reply is { Length: > 0 } said ? said : turn is null && ended ? session.Message : "";
            if (turn is null && session.PageState == AgentState.Started && prompt.Length == 0)
                words.Children.Add(SessionText(Loc.T("会话已开始，尚未收到指令。", "The session started; no prompt yet.")));
            if (prompt.Length > 0) Add(Loc.T("指令", "Prompt"), prompt);
            if (ended)
            {
                bool stopped = shown?.End == AgentTurnEnd.Stopped;
                string label = stopped ? Loc.T("停止前的回复", "Last reply before it stopped") : Loc.T("回复", "Reply");
                Add(label, reply.Length > 0 ? reply : stopped ? Loc.T("这一轮在回复前被停止。", "The turn was stopped before any reply.")
                    : shown?.End == AgentTurnEnd.Unknown ? Loc.T("这一轮没有报告结束，结果未知。", "The turn never reported its end.")
                    : Loc.T("这一轮没有回复。", "No reply in this turn."), prompt.Length > 0 ? 12 : 0);
            }
            var scroll = new ScrollViewer { Content = words, Margin = new Thickness(0, 14, 0, 0), Focusable = false,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                PanningMode = PanningMode.VerticalOnly };
            _desktop.Presentation.Scroll(scroll);
            stack.Children.Add(scroll);
            AutomationProperties.SetAutomationId(stack, notice.Id);
            return stack;
        }

        private TextBox SessionText(string text) => new()
        {
            Text = text, FontSize = 13, FontFamily = _ui.PanelFont, Foreground = _ui.Brush(_ui.Primary),
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(0),
            IsReadOnly = true, TextWrapping = TextWrapping.Wrap, IsTabStop = false
        };

        private DockPanel SessionStatus(string status, string color, string aside)
        {
            var line = new DockPanel { Height = 20 };
            DockPanel.SetDock(line, Dock.Top);
            var state = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            state.Children.Add(new Ellipse { Width = 6, Height = 6, Fill = _ui.Brush(color),
                Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
            state.Children.Add(Words(status, 12, 20, color, FontWeights.SemiBold));
            line.Children.Add(state);
            var what = Words(aside, 11.5, 20, _ui.Tertiary);
            what.HorizontalAlignment = HorizontalAlignment.Right;
            line.Children.Add(what);
            return line;
        }

        private Grid SessionHero(Notice notice, AgentSession session, string? asks = null)
        {
            var hero = new Grid { Margin = new Thickness(0, 12, 0, 0), Background = Brushes.Transparent };
            DockPanel.SetDock(hero, Dock.Top);
            hero.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            hero.ColumnDefinitions.Add(new ColumnDefinition());
            var image = new Viewbox { Width = 56, Height = 56, Child = Plate(notice, 56), VerticalAlignment = VerticalAlignment.Center };
            hero.Children.Add(image);
            var who = new StackPanel { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            SetColumn(who, 1);
            hero.Children.Add(who);
            who.Children.Add(Words(session.Name + (session.Project.Length > 0 ? " · " + session.Project : ""), 12, 17, _ui.Secondary));
            var title = Words(session.Shown, 19, 25, _ui.Primary, FontWeights.SemiBold);
            title.Margin = new Thickness(0, 2, 0, 0);
            who.Children.Add(title);
            if (asks is { Length: > 0 }) who.Children.Add(Words(asks, 12, 17, _ui.Tertiary));
            hero.SizeChanged += (_, args) =>
            {
                bool narrow = args.NewSize.Width < 228;
                image.Width = image.Height = narrow ? 40 : 56;
                who.Margin = new Thickness(narrow ? 10 : 14, 0, 0, 0);
            };
            return hero;
        }

        private WrapPanel SessionButtons(AgentSession session)
        {
            var row = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
            row.Children.Add(SessionButton("\uE74D", Loc.T("从列表中删除这个会话", "Delete this session from the list"),
                "notices.session.delete", () => ForgetSession(session)));
            string key = SessionKey(session);
            bool on = _turnsOf == key;
            var turns = SessionButton("\uE81C", on ? Loc.T("返回列表", "Back to the list") : Loc.T("查看各轮记录", "Show the turns"),
                "notices.session.turns", () => ShowTurns(on ? null : key), on);
            if (on) AutomationProperties.SetItemStatus(turns, Loc.T("已打开", "On"));
            turns.Margin = new Thickness(8, 0, 0, 0);
            row.Children.Add(turns);
            return row;
        }

        private Button SessionButton(string glyph, string title, string id, Action click, bool selected = false)
        {
            var mark = new TextBlock { Text = glyph, FontFamily = new FontFamily(UiFonts.IconChain), FontSize = 13,
                Foreground = _ui.Brush(_ui.Primary), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var face = new Border { Width = 32, Height = 32, CornerRadius = new CornerRadius(_ui.Corner(16)),
                Background = _ui.Brush(selected ? _ui.FillSelected : _ui.Fill), Child = mark };
            var button = _ui.Bare(face, title, click, (over, down) => face.Background =
                _ui.Brush(down ? _ui.Hex("pressed") : over || selected ? _ui.FillSelected : _ui.Fill));
            button.Width = 32;
            button.ToolTip = title;
            AutomationProperties.SetAutomationId(button, id);
            return button;
        }

        private void ForgetSession(AgentSession session)
        {
            string key = SessionKey(session);
            _owner.CloseAsk(AgentKeys.For(session.Harness, session.Id));
            foreach (var notice in Inbox.Notices.Where(notice => HookSession(notice) == key).ToArray()) _owner.Delete(notice);
            _agents?.Forget(session);
            _picked = null;
            ShowTurns(null);
        }

        private void ShowTurns(string? key)
        {
            if (key is not null) _picked = key;
            _turnsOf = key;
            _turnShown = 0;
            _sessionLayoutRevision++;
            Refresh();
        }

        private FrameworkElement TurnsColumn(AgentSession session, DateTimeOffset now)
        {
            var turns = TurnsOf(session);
            var column = new DockPanel();
            var head = new StackPanel { Height = 24, Orientation = Orientation.Horizontal };
            DockPanel.SetDock(head, Dock.Top);
            var back = SessionButton("\uE76B", Loc.T("返回会话列表", "Back to the sessions"), "notices.session.turns.back", () => ShowTurns(null));
            back.Width = back.Height = 24;
            back.Margin = new Thickness(-6, 0, 2, 0);
            head.Children.Add(back);
            head.Children.Add(Words(Loc.T($"{turns.Length} 轮", Loc.Count(turns.Length, "turn", "turns")), 15, 20, _ui.Primary, FontWeights.SemiBold));
            var total = TimeSpan.FromTicks(turns.Sum(turn => ((turn.EndedAt ?? now) - turn.StartedAt).Ticks));
            var sum = Words(Loc.T("合计 ", "") + Minutes(total) + Loc.T("", " in all"), 11.5, 20, _ui.Tertiary);
            sum.Margin = new Thickness(8, 0, 0, 0);
            head.Children.Add(sum);
            column.Children.Add(head);
            var list = new StackPanel { Margin = new Thickness(0, 0, 0, FootFade) };
            for (int index = 0; index < turns.Length; index++) list.Children.Add(TurnRow(turns[index], session, index, now));
            if (turns.Length == 0)
                list.Children.Add(Words(Loc.T("还没有记录到完整的一轮", "No turn recorded yet"), 12, 18, _ui.Tertiary));
            var scroll = new ScrollViewer { Content = list, Margin = new Thickness(-8, 4, 0, 0), Focusable = false,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                PanningMode = PanningMode.VerticalOnly };
            _desktop.Presentation.Scroll(scroll);
            column.Children.Add(scroll);
            return column;
        }

        private Button TurnRow(AgentTurn turn, AgentSession session, int index, DateTimeOffset now)
        {
            bool selected = index == _turnShown;
            var texts = new StackPanel();
            var first = new DockPanel();
            var when = Words(Clock(turn.StartedAt, now), 11, 17, _ui.Tertiary);
            DockPanel.SetDock(when, Dock.Right);
            first.Children.Add(when);
            string prompt = turn.Prompt.Length > 0 ? turn.Prompt : Loc.T("（没有收到指令）", "(no prompt received)");
            first.Children.Add(Words(prompt, 12.5, 17, _ui.Primary, FontWeights.SemiBold));
            texts.Children.Add(first);
            var (word, color) = TurnWord(turn, session);
            var second = Words("", 12, 16, _ui.Secondary);
            second.Inlines.Add(new Run(word) { Foreground = _ui.Brush(color) });
            second.Inlines.Add(new Run(" · " + TurnTime(turn, now)));
            texts.Children.Add(second);
            var face = new Border { CornerRadius = new CornerRadius(_ui.Corner(10)), Padding = new Thickness(8, 7, 8, 7),
                Background = selected ? _ui.Brush(_ui.FillSelected) : Brushes.Transparent, Child = texts };
            var button = _ui.Bare(face, prompt + ", " + word + ", " + TurnTime(turn, now), () =>
            {
                if (_turnShown == index) return;
                _turnShown = index;
                _sessionLayoutRevision++;
                Refresh();
            }, (over, down) => face.Background = down ? _ui.Brush(_ui.Hex("pressed"))
                : selected ? _ui.Brush(_ui.FillSelected) : over ? _ui.Brush(_ui.Hex("hover")) : Brushes.Transparent);
            AutomationProperties.SetAutomationId(button, "notices.session.turn." + index);
            return button;
        }
    }
}
