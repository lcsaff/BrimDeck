using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using BrimDeck.Core;
using BrimDeck.Core.Notices;
using BrimDeck.DesktopContracts;

namespace BrimDeck.Notices;

public sealed partial class NoticesPlugin
{
    private sealed partial class NoticePageView
    {
        private const int NoticeRowsPerPage = NoticePageFocus.PageRows;
        private TextBlock? _historyTitle;
        private StackPanel? _historyTools;
        private string? _historyToolsKey;
        private NoticeListFilter? _shownRowsFilter;
        private int _shownNoticeRows = NoticeRowsPerPage;
        private ObservableCollection<object>? _visibleHistory;
        private IReadOnlyList<object> _pendingHistory = [];

        private void BuildHistory()
        {
            var head = new NoticeHead();
            _historyTitle = Words(Loc.T("通知", "Notices"), 15, 20, _ui.Primary, FontWeights.SemiBold);
            head.Children.Add(_historyTitle);
            _count.TextWrapping = TextWrapping.Wrap;
            _count.ClearValue(HeightProperty);
            head.Children.Add(_count);
            _historyTools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            head.Children.Add(_historyTools);
            DockPanel.SetDock(head, Dock.Top);
            _history.Children.Add(head);
            _history.Children.Add(_list);
            _list.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, args) =>
            {
                if (args.OriginalSource is ScrollViewer scroll && scroll.ViewportHeight > 0 &&
                    scroll.ScrollableHeight - scroll.VerticalOffset <= scroll.ViewportHeight) ExtendHistory();
            }));
            _list.GotKeyboardFocus += (_, args) =>
            {
                if (args.NewFocus is DependencyObject focused && ItemsControl.ContainerFromElement(_list, focused) is ListBoxItem row &&
                    _list.ItemContainerGenerator.IndexFromContainer(row) + 1 >= _shownNoticeRows)
                    ExtendHistory();
            };
        }

        private void UpdateHistoryHead(bool sessions)
        {
            if (_historyTitle is null || _historyTools is null) return;
            _historyTitle.Text = sessions ? Loc.T("会话", "Sessions") : Loc.T("通知", "Notices");
            string key = $"{sessions}/{_windows.State}/{_owner.Paused}/{_unread}/{_ui.Generation}/{Loc.Language}";
            if (_historyToolsKey == key) return;
            _historyToolsKey = key;
            _historyTools.Children.Clear();
            if (!sessions && _windows.State != NoticeSourceState.Off)
                _historyTools.Children.Add(HistoryIcon("\uE895", Loc.T("同步 Windows 通知", "Sync Windows notifications"), "notices.history.sync", Sync));
            bool paused = _owner.Paused;
            _historyTools.Children.Add(HistoryIcon(paused ? "\uE768" : "\uE769",
                paused ? Loc.T("恢复提醒", "Resume") : Loc.T("暂停提醒 1 小时", "Pause for 1 h"), "notices.history.pause", () =>
                {
                    _owner.Pause(paused ? null : TimeSpan.FromHours(1));
                    Refresh();
                }));
            if (!sessions) _historyTools.Children.Add(UnreadToggle());
        }

        private Button HistoryIcon(string glyph, string label, string id, Action click)
        {
            var words = new TextBlock { Text = glyph, FontFamily = new FontFamily(UiFonts.IconChain), FontSize = 12,
                Foreground = _ui.Brush(_ui.Secondary), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var face = new Border { CornerRadius = new CornerRadius(_ui.Corner(6)), Width = 24, Height = 20, Background = Brushes.Transparent, Child = words };
            var button = _ui.Bare(face, label, click, (over, down) => face.Background = down ? _ui.Brush(_ui.Hex("pressed"))
                : over ? _ui.Brush(_ui.Hex("hover")) : Brushes.Transparent);
            button.ToolTip = label;
            AutomationProperties.SetAutomationId(button, id);
            return button;
        }

        private Button UnreadToggle()
        {
            bool on = _unread;
            string name = Loc.T("未读", "Unread");
            string rest = _ui.Hex(on ? "fillSelected" : "switchFill");
            var words = Words(name, 11, 16, on ? _ui.Primary : _ui.Secondary);
            words.HorizontalAlignment = HorizontalAlignment.Center;
            words.VerticalAlignment = VerticalAlignment.Center;
            var face = new Border { CornerRadius = new CornerRadius(_ui.Corner(8)), Height = 22, Margin = new Thickness(6, 0, 0, 0),
                Padding = new Thickness(9, 0, 9, 0), Background = _ui.Brush(rest), Child = words };
            var button = _ui.Bare(face, name, () =>
            {
                _unread = !_unread;
                if (_unread) _fresh.IntersectWith(Inbox.Notices.Where(notice => !notice.Viewed).Select(notice => notice.Id));
                ChangeSearchList();
            }, (over, down) =>
            {
                face.Background = _ui.Brush(down ? _ui.Hex("pressed") : rest);
                words.Foreground = _ui.Brush(on || over ? _ui.Primary : _ui.Secondary);
            });
            AutomationProperties.SetAutomationId(button, "notices.history.unread");
            if (on) AutomationProperties.SetItemStatus(button, Loc.T("已打开", "On"));
            return button;
        }

        private void SetHistoryPage(IReadOnlyList<object> items, NoticeListItem? selected, NoticeListFilter filter)
        {
            bool newFilter = filter != _shownRowsFilter;
            if (newFilter)
            {
                _shownNoticeRows = NoticeRowsPerPage;
                _shownRowsFilter = filter;
            }
            if (selected is not null)
            {
                int index = items.ToList().IndexOf(selected);
                if (index >= _shownNoticeRows) _shownNoticeRows = index + 1;
            }

            var scroll = FindScroll(_list);
            double offset = newFilter ? 0 : scroll?.VerticalOffset ?? 0;
            _pendingHistory = items;
            _visibleHistory = new ObservableCollection<object>(items.Take(_shownNoticeRows));
            _list.ItemsSource = _visibleHistory;
            _list.SelectedItem = selected is not null && _visibleHistory.Contains(selected) ? selected : null;
            if (offset > 0) scroll?.ScrollToVerticalOffset(offset); else if (newFilter) scroll?.ScrollToTop();
        }

        private void ExtendHistory()
        {
            if (_visibleHistory is not { } visible || visible.Count >= _pendingHistory.Count) return;
            int end = Math.Min(_pendingHistory.Count, visible.Count + NoticeRowsPerPage);
            _shownNoticeRows = end;
            for (int offset = visible.Count; offset < end; offset++) visible.Add(_pendingHistory[offset]);
        }
    }
}
