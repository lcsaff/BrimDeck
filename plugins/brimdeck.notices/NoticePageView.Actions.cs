using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using BrimDeck.Core;
using BrimDeck.Core.Agents;
using BrimDeck.Core.Notices;

namespace BrimDeck.Notices;

public sealed partial class NoticesPlugin
{
    private sealed partial class NoticePageView
    {
        private const string OpenArrow = "M 7,18 L 18,7 M 8.5,7 H 18 V 16.5";

        private Panel Actions(Notice notice, DeckSettings settings, IReadOnlyList<Notice> conversation, AgentSession? session)
        {
            var row = new NoticeButtons { Margin = new Thickness(0, 12, 0, 0) };
            var buttons = row.Children;
            if (session is not null)
            {
                var actions = SessionButtons(session);
                while (actions.Children.Count > 0)
                {
                    var button = actions.Children[0];
                    actions.Children.RemoveAt(0);
                    buttons.Add(button);
                }
            }
            else
            {
                string deleteName = conversation.Count > 1 ? Loc.T("删除这一组通知", "Delete this conversation") : Loc.T("删除通知", "Delete notice");
                buttons.Add(SessionButton("\uE74D", deleteName, "notices.focus.delete", () =>
                {
                    foreach (var member in conversation.Count > 0 ? conversation : [notice]) _owner.Delete(member);
                    _picked = null;
                    Refresh();
                }));
                string words = CopyText(notice, conversation);
                if (words.Length > 0)
                {
                    const int restoreAfter = 1800;
                    string name = Loc.T("复制内容", "Copy text");
                    Button? copy = null;
                    copy = SessionButton("\uE8C8", name, "notices.focus.copy", () =>
                    {
                        bool done = CopyWords(words);
                        SayAction(copy!, done ? Loc.T("已复制", "Copied") : Loc.T("复制失败", "Copy failed"), name, restoreAfter);
                    });
                    buttons.Add(copy);
                    row.Optional = copy;
                }
                if (_addon is { } addon)
                    foreach (var action in addon.Actions(notice)) buttons.Add(action);
            }

            var own = OwnActions(notice);
            var main = PageMainAction(notice);
            var extra = AgentKeys.Ask(notice.ReplaceKey) is null ? []
                : own.Where(action => !ReferenceEquals(action, main)).Skip(1).ToArray();
            foreach (var action in own.Where(action => !extra.Contains(action) && !ReferenceEquals(action, main)))
                buttons.Add(ActionPill(action.Label, () => _ = RunPageAction(notice, action)));

            foreach (var action in NoticeClock.Actions(notice.Timing, DateTimeOffset.UtcNow).Take(2))
                buttons.Add(ActionPill(action.Label, () =>
                {
                    var now = DateTimeOffset.UtcNow;
                    if (action.Key == NoticeClock.SnoozeAction) Inbox.Snooze(notice.Id, NoticeClock.Snooze, now);
                    else Inbox.StopTimer(notice.Id, now);
                    Inbox.MarkViewed(notice.Id);
                }));
            if (_owner.CanAnswer(notice))
            {
                buttons.Add(AnswerButton(notice, Native.CallAnswer.Decline, Loc.T("挂断", "Decline"), "danger"));
                if (_owner.CanAnswer(notice, true))
                    buttons.Add(AnswerButton(notice, Native.CallAnswer.Voice, Loc.T("语音接听", "Answer with voice"), "success"));
                buttons.Add(AnswerButton(notice, Native.CallAnswer.Accept, Loc.T("接听", "Answer"), "success"));
                row.MainLast = true;
            }
            else if (CanOpenFromPage(notice))
            {
                var open = ActionPill(Loc.T("打开应用", "Open app"), () => _ = OpenFromPage(notice), primary: true);
                buttons.Add(open);
                CompactToOpenIcon(row, open);
            }
            else if (main is not null)
            {
                if (extra.Length > 0) buttons.Add(MoreAnswers(notice, extra));
                var primary = ActionPill(main.Label, () => _ = RunPageAction(notice, main), primary: true);
                buttons.Add(primary);
                row.MainLast = true;
                if (main.Kind == NoticeActionKind.Open) CompactToOpenIcon(row, primary);
            }
            foreach (var child in buttons.OfType<FrameworkElement>()) child.Margin = new Thickness(0);
            return row;
        }

        private NoticeAction[] OwnActions(Notice notice) => notice.Actions.Where(action => action.Key != "default" &&
            (action.Kind != NoticeActionKind.Reply || _owner._waiting.ContainsKey(notice.Id) || CanSendAction(notice)))
            .Take(NoticeIntake.ButtonLimit(notice.ReplaceKey)).ToArray();

        private NoticeAction? PageMainAction(Notice notice)
        {
            if (CanOpenFromPage(notice) || _owner.CanAnswer(notice)) return null;
            var actions = OwnActions(notice);
            return actions.FirstOrDefault(action => action.Primary) ?? actions.FirstOrDefault(action => action.Kind == NoticeActionKind.Open);
        }

        private static bool CanOpenFromPage(Notice notice) =>
            notice.AppKey is WeChatRows.AppKey or FeishuBanners.AppKey or DingTalkPopups.AppKey ||
            notice.Origin == NoticeOrigin.Windows && notice.Capabilities.HasFlag(NoticeCapabilities.OpenApp) ||
            CanSendAction(notice) && notice.Actions.Any(action => action.Key == "default");

        private async Task OpenFromPage(Notice notice)
        {
            if (await _owner.OpenSourceAsync(notice))
            {
                _request.ClosePanel?.Invoke(this);
                return;
            }
            if (FocusDock(_focus) is not { } column) return;
            var hint = Words(Loc.T("无法打开该应用；它可能不支持从通知启动。", "The application could not be opened; it may not support being started from a notice."),
                11, 16, _ui.Hex("danger"), wrap: true);
            hint.Margin = new Thickness(0, 6, 0, 0);
            DockPanel.SetDock(hint, Dock.Bottom);
            column.Children.Insert(0, hint);
        }

        private static DockPanel? FocusDock(DependencyObject root)
        {
            if (root is DockPanel dock) return dock;
            for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
                if (FocusDock(VisualTreeHelper.GetChild(root, index)) is { } found) return found;
            return null;
        }

        private async Task RunPageAction(Notice notice, NoticeAction action)
        {
            await _owner.RunAsync(notice, action);
            if (_pageOpen) Refresh();
        }

        private Button MoreAnswers(Notice notice, IReadOnlyList<NoticeAction> actions)
        {
            Button? button = null;
            button = ActionPill(Loc.T("更多 ▾", "More ▾"), () =>
            {
                var menu = new ContextMenu();
                _ui.PrepareMenu(menu);
                foreach (var action in actions)
                {
                    var item = new MenuItem { Header = action.Label };
                    item.Click += (_, _) => _ = RunPageAction(notice, action);
                    menu.Items.Add(item);
                }
                _ui.ShowMenu(button!, menu);
            });
            AutomationProperties.SetName(button, Loc.T("更多允许方式", "More ways to answer"));
            AutomationProperties.SetAutomationId(button, "notices.focus.more-answers");
            return button;
        }

        private Button AnswerButton(Notice notice, Native.CallAnswer answer, string title, string color) =>
            ActionPill(title, () => _ = _owner.AnswerAsync(notice, answer), fill: _ui.Hex(color));

        private Button ActionPill(string name, Action click, bool primary = false, string? fill = null)
        {
            string rest = fill ?? (primary ? _ui.Primary : _ui.Fill);
            bool solid = primary || fill is not null;
            var words = Words(name, 12.5, 18, solid ? _ui.Hex("surface") : _ui.Primary, FontWeights.SemiBold);
            words.HorizontalAlignment = HorizontalAlignment.Center;
            words.VerticalAlignment = VerticalAlignment.Center;
            var face = new Border { CornerRadius = new CornerRadius(_ui.Corner(16)), Height = 32, Child = words,
                Background = _ui.Brush(rest), Padding = new Thickness(16, 0, 16, 0) };
            return _ui.Bare(face, name, click, (over, down) =>
            {
                if (solid) face.Opacity = down ? .76 : over ? .88 : 1;
                else face.Background = _ui.Brush(down ? _ui.Hex("pressed") : over ? _ui.FillSelected : rest);
            });
        }

        private void CompactToOpenIcon(NoticeButtons row, Button main)
        {
            row.MainLast = true;
            var face = (Border)main.Content;
            var words = face.Child;
            var icon = (Viewbox)Glyph(OpenArrow, 24, 14, 2);
            var path = ((Grid)icon.Child).Children.OfType<System.Windows.Shapes.Path>().Single();
            path.Stroke = _ui.Brush(_ui.Hex("surface"));
            row.CompactMain = compact =>
            {
                face.Child = compact ? icon : words;
                face.Padding = compact ? new Thickness(0) : new Thickness(16, 0, 16, 0);
                main.Width = compact ? 32 : double.NaN;
            };
        }

        private static async void SayAction(Button button, string status, string before, int milliseconds)
        {
            AutomationProperties.SetName(button, status);
            button.ToolTip = status;
            await Task.Delay(milliseconds);
            if (AutomationProperties.GetName(button) != status) return;
            AutomationProperties.SetName(button, before);
            button.ToolTip = before;
        }
    }
}
