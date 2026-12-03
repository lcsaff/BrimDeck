using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.Core.Agents;
using BrimDeck.Core.Notices;
using BrimDeck.DesktopContracts;
using BrimDeck.Protocol;
using Path = System.Windows.Shapes.Path;

namespace BrimDeck.Notices;

public sealed partial class NoticesPlugin
{
    private sealed partial class NoticePageView : Grid, IDesktopPageLayout, IDesktopPageInteraction
    {
        private const double FocusMinimum = 170, ListMinimum = 228, FootFade = 36;
        private const string BellPath = "M 2,12.5 H 14 M 3.5,12.5 V 6 A 4.5,4.5 0 0 1 12.5,6 V 12.5 M 6.5,13 A 1.5,1.5 0 0 0 9.5,13";
        private static readonly TimeSpan CallFocus = TimeSpan.FromMinutes(2);
        private readonly NoticesPlugin _owner;
        private readonly IDesktopPlatform _desktop;
        private readonly DesktopViewRequest _request;
        private readonly IPanelControls _ui;
        private readonly NoticeHub _inbox;
        private readonly IWindowsNoticeSource _windows;
        private IDesktopIconSource? _icons;
        private readonly Grid _body = new();
        private readonly ListBox _list;
        private readonly Border _focus = new() { Margin = new Thickness(0, 4, 20, 0) };
        private readonly DockPanel _history = new() { Margin = new Thickness(0, 4, 0, 0) };
        private readonly Border _historyFrame;
        private readonly TextBlock _count;
        private readonly HashSet<string> _fresh = new(StringComparer.Ordinal);
        private readonly Dictionary<string, (Waiter Wait, FrameworkElement View)> _questions = new(StringComparer.Ordinal);
        private FrameworkElement? _empty;
        private string? _picked, _focusKey, _focusNoticeId;
        private NoticeFamily _family;
        private bool _unread, _updating, _queued;
        private double _width = 460;
        private PanelHeader _header = PanelHeader.ForPanel(280);
        private DeckSettings Settings => _desktop.Profile(_request.ProfileId);
        private NoticeHub Inbox => _inbox;

        internal NoticePageView(NoticesPlugin owner, IDesktopPlatform desktop, DesktopViewRequest request)
        {
            _owner = owner; _desktop = desktop; _request = request; _ui = desktop.Controls(request.ProfileId);
            _inbox = owner.Hub; _windows = owner.WindowsSource;
            _historyFrame = new Border { Child = _history, BorderBrush = _ui.Brush(_ui.Hairline), BorderThickness = new Thickness(1, 0, 0, 0), Padding = new Thickness(14, 0, 0, 0) };
            SetColumn(_historyFrame, 1);
            if (request.Scale != 1) _body.LayoutTransform = new ScaleTransform(request.Scale, request.Scale);
            Children.Add(_body);
            _count = Words("", 11.5, 16, _ui.Tertiary);
            _count.VerticalAlignment = VerticalAlignment.Center;
            _list = HistoryList();
            _list.SelectionChanged += (_, _) =>
            {
                if (_updating) return;
                if (_list.SelectedItem is NoticeListItem item) { _picked = item.Notice.Id; Refresh(); }
                else if (_list.SelectedItem is HistoryAction action) action.Run();
            };
            BuildHistory();
            if (owner.DescribePage("brimdeck.notices.page", Settings) is { } p) ArrangePage(p.Width, p.Height, p.HeaderRow);
            Loaded += (_, _) =>
            {
                _pageOpen = true;
                Inbox.Changed += QueueRefresh; owner.WaitChanged += QueueRefresh; owner.ChatChanged += QueueRefresh;
                _windows.StateChanged += QueueRefresh; owner.ShowNoticeOnPage += Reveal;
                _icons = desktop.Provider<IDesktopIconSource>();
                if (_icons is not null) _icons.IconLoaded += IconLoaded;
                owner.NoticeIconLoaded += IconLoaded;
                BindAddon();
                AttachSessions();
                WatchSearchWindow();
                _fresh.Clear(); _focusKey = null;
                OpenHistory();
                Refresh();
            };
            Unloaded += (_, _) =>
            {
                Inbox.Changed -= QueueRefresh; owner.WaitChanged -= QueueRefresh; owner.ChatChanged -= QueueRefresh;
                _windows.StateChanged -= QueueRefresh; owner.ShowNoticeOnPage -= Reveal;
                if (_icons is not null) _icons.IconLoaded -= IconLoaded;
                owner.NoticeIconLoaded -= IconLoaded;
                _icons = null;
                Closed();
                DetachSessions();
                UnwatchSearchWindow();
            };
            PreviewKeyDown += (_, args) =>
            {
                if (args.Key != Key.F || !Keyboard.Modifiers.HasFlag(ModifierKeys.Control) || _toolbar?.IsVisible != true) return;
                args.Handled = true;
                OpenSearch();
            };
            Refresh();
        }

        public void ArrangePage(double width, double height, double bodyTop)
        {
            width = Math.Max(1, width);
            var oldHeader = _header;
            bool widthChanged = _width != width;
            _width = width;
            _height = height;
            _header = PanelHeader.ForPanel(height);
            double scale = _request.Scale, side = _header.ContentSide;
            Margin = new Thickness(side * scale, 0, Math.Max(0, side - 6) * scale, 14 * scale);
            if (_empty is not null) _empty.MaxWidth = Math.Max(200, width - 60);
            if (widthChanged || _header != oldHeader) PaintToolbar();
            if (BindAddon()) QueueRefresh();
        }

        public bool Holds(bool active) => ActiveReply?.Sending == true || _addon?.Holds(active) == true
            || active && (_search?.IsKeyboardFocusWithin == true || _focus.IsKeyboardFocusWithin && Keyboard.FocusedElement is TextBox);
        public bool Escape()
        {
            if (_addon?.Escape() == true) return true;
            if (_turnsOf is not null) { ShowTurns(null); return true; }
            if (!_searching) return false;
            CloseSearch();
            return true;
        }
        public void PressedAt(object? source)
        {
            SearchPressed(source);
            _addon?.PressedAt(source);
        }
        public void Released() { }
        public void Flush() { }
        public void Opened(bool fromCompact)
        {
            _pageOpen = true;
            if (IsLoaded) OpenHistory();
            BindAddon();
            Refresh();
            UpdateLiveLines();
        }
        public void Closed()
        {
            _pageOpen = false;
            WatchPageLive();
            ReleaseAddon();
            _focusWordsGeneration++;
            _wordBatches = null;
            _focusTimes.Clear();
            _focusWords.Clear();
            _focusGlow = null;
            _replyChat = null;
            _focusNoticeId = null;
            ResetSessionPlaces();
            ResetSearch();
            _focusKey = null;
        }

        private void Reveal(string id)
        {
            if (!_pageOpen || !IsVisible || Inbox.Find(id) is not { } notice) return;
            _picked = HookSession(notice) is { } belonging && PageSessions().ContainsKey(belonging) ? belonging : id;
            var filter = new NoticeListFilter(_unread, _family, _query, Settings.CodesHidden);
            var settled = NoticePageFocus.Settle(Inbox.Notices, id, id, filter, _fresh, _ => -1);
            _unread = settled.Filter.UnreadOnly; _family = settled.Filter.Family;
            _query = settled.Filter.Query;
            if (_search is not null && _search.Text != _query) _search.Text = _query;
            Refresh();
            if (_list.SelectedItem is { } selected) _list.ScrollIntoView(selected);
        }

        private void QueueRefresh()
        {
            if (_queued || !IsLoaded || !_pageOpen) return;
            _queued = true;
            Dispatcher.BeginInvoke(() =>
            {
                _queued = false;
                if (!IsLoaded || !_pageOpen) return;
                var focus = FocusNotice(Inbox.Notices, DateTimeOffset.UtcNow, PageSessions());
                if (ReplyKeepsPage() && WeChatRows.ChatOf(focus) == _replyChat) return;
                if (_addon?.EditorOpen == true && focus?.Id == _focusNoticeId) return;
                Refresh();
            }, DispatcherPriority.Background);
        }

        private void Refresh()
        {
            if (_updating || _owner._disposed || !_pageOpen) return;
            _updating = true;
            try
            {
                var notices = Inbox.Notices;
                var now = DateTimeOffset.UtcNow;
                var settings = Settings;
                foreach (var notice in notices.Where(item => !item.Viewed)) _fresh.Add(notice.Id);
                _fresh.IntersectWith(notices.Select(notice => notice.Id));
                PruneReplies(notices);
                foreach (var id in _questions.Keys.Where(id => !_owner._waiting.ContainsKey(id)).ToArray()) _questions.Remove(id);
                _family = NoticeFamilies.Settle(_family, Families());
                var sessions = PageSessions();
                var focus = FocusNotice(notices, now, sessions);
                _focusNoticeId = focus?.Id;
                var session = focus is not null ? sessions.GetValueOrDefault(focus.Id) : null;
                _addon?.FocusChanged(session is null ? focus : null);
                PaintToolbar();
                if (focus is null)
                {
                    _replyChat = null;
                    _focusWordsGeneration++;
                    _focusTimes.Clear();
                    _focusWords.Clear();
                    _focusGlow = null;
                    WatchPageLive();
                    _body.ColumnDefinitions.Clear(); _body.Children.Clear(); _focusKey = null;
                    _body.Children.Add(_empty = Empty());
                    return;
                }
                if (_body.ColumnDefinitions.Count != 2)
                {
                    _empty = null;
                    _body.Children.Clear(); _body.ColumnDefinitions.Clear();
                    _body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(452, GridUnitType.Star), MinWidth = FocusMinimum });
                    _body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(308, GridUnitType.Star), MinWidth = ListMinimum });
                    _body.Children.Add(_focus);
                    _body.Children.Add(_historyFrame);
                }
                var conversation = session is null
                    ? notices.Where(n => NoticeConversations.Key(n) == NoticeConversations.Key(focus)).ToArray()
                    : notices.Where(n => HookSession(n) == focus.Id).ToArray();
                string? ask = session is not null ? AskOf(session, conversation)?.Id : null;
                string key = $"{focus.Id}|{focus.Revision}|{settings.CodesHidden}|{settings.NoticeCodeCopy}|{_owner.CanReply(focus)}|{_addonRevision}|{_sessionLayoutRevision}|{_owner._waiting.GetValueOrDefault(ask ?? focus.Id)}|" +
                    string.Join("|", conversation.Select(n => $"{n.Id}:{n.Revision}:{n.SourcePresent}:{n.Progress}"));
                if (_focusKey != key && (!_focus.IsKeyboardFocusWithin || Keyboard.FocusedElement is not TextBox || _focusKey is null || !_focusKey.StartsWith(focus.Id + "|", StringComparison.Ordinal)))
                {
                    _focusKey = key;
                    _focus.Child = session is null ? Focus(focus, conversation, now, settings) : SessionColumn(focus, session, conversation, now, settings);
                    WatchPageLive();
                }
                if (IsVisible && IsLoaded)
                {
                    var read = conversation.Where(n => !n.Viewed).Select(n => n.Id).ToArray();
                    if (read.Length > 0) Inbox.MarkViewed(read);
                }
                BuildList(notices, focus, now, settings, sessions);
            }
            finally { _updating = false; }
        }

        private Notice? FocusNotice(IReadOnlyList<Notice> notices, DateTimeOffset now, Dictionary<string, AgentSession> sessions)
        {
            if (notices.FirstOrDefault(n => n.Call && n.SourcePresent && now - n.ReceivedAt < CallFocus) is { } call) return call;
            if (_picked is { } picked && sessions.TryGetValue(picked, out var chosen)) return SessionNotice(chosen);
            var focus = notices.FirstOrDefault(n => n.Id == _picked) ??
                notices.FirstOrDefault(n => n.Awaited && _owner._waiting.ContainsKey(n.Id));
            if (focus is not null)
                return HookSession(focus) is { } key && sessions.TryGetValue(key, out var session) ? SessionNotice(session) : focus;
            if (_family == NoticeFamily.Agents && sessions.Values.OrderBy(SessionRank).ThenByDescending(item => item.UpdatedAt).FirstOrDefault() is { } agent)
                return SessionNotice(agent);
            var newestNotice = notices.FirstOrDefault(n => HookSession(n) is not { } key || !sessions.ContainsKey(key));
            var newestSession = sessions.Values.OrderByDescending(item => item.UpdatedAt).FirstOrDefault();
            return newestSession is not null && (newestNotice is null || newestNotice.ReceivedAt < newestSession.UpdatedAt)
                ? SessionNotice(newestSession) : newestNotice;
        }

        private List<NoticeListItem> HistoryRows(IReadOnlyList<Notice> notices, DateTimeOffset now, DeckSettings settings,
            Dictionary<string, AgentSession> sessions, NoticeListFilter filter, out Notice[] distinct, out int found)
        {
            var terms = filter.Terms;
            distinct = notices.Where(n => HookSession(n) is not { } key || !sessions.ContainsKey(key)).ToArray();
            var listed = distinct.Where(n => NoticePageFocus.Listed(n, filter, _fresh, terms)).ToArray();
            var rows = listed.GroupBy(NoticeConversations.Key, StringComparer.Ordinal).Select(group =>
            {
                var first = group.First();
                int messages = group.Count();
                bool unread = group.Any(n => !n.Viewed);
                return new NoticeListItem(first, () => Row(first, messages, unread, now, settings, terms));
            }).ToList();
            var represented = SessionRows(sessions, notices, filter, terms, now);
            if (_family == NoticeFamily.Agents) rows.InsertRange(0, represented.Select(row => row.Item));
            else if (represented.Count > 0)
            {
                var names = represented.ToDictionary(row => row.Item.Notice.Id, row => row.Time);
                rows.AddRange(represented.Select(row => row.Item));
                rows = rows.OrderByDescending(row => names.GetValueOrDefault(row.Notice.Id, row.Notice.ReceivedAt.UtcTicks)).ToList();
            }
            found = listed.Length + represented.Count;
            return rows;
        }

        private void OpenHistory()
        {
            _shownNoticeRows = NoticePageFocus.PageRows;
            _shownRowsFilter = null;
            FindScroll(_list)?.ScrollToTop();
            _fresh.Clear();
            foreach (var unreadNotice in Inbox.Notices.Where(item => !item.Viewed)) _fresh.Add(unreadNotice.Id);
            var sessions = PageSessions();
            var filter = new NoticeListFilter(_unread, _family, _query, Settings.CodesHidden);
            var rows = HistoryRows(Inbox.Notices, DateTimeOffset.UtcNow, Settings, sessions, filter, out _, out _);
            if (_picked is not { } picked) return;
            var notice = Inbox.Find(picked);
            if (notice is not null && !NoticePageFocus.Listed(notice, filter, _fresh)) { _picked = null; return; }
            string key = notice is null ? picked : HookSession(notice) is { } belonging && sessions.ContainsKey(belonging)
                ? belonging : NoticeConversations.Key(notice);
            int index = rows.FindIndex(row => row.Notice.Id == key || NoticeConversations.Key(row.Notice) == key);
            if (index < 0 || index >= NoticePageFocus.PageRows) _picked = null;
        }

        private void BuildList(IReadOnlyList<Notice> notices, Notice focus, DateTimeOffset now, DeckSettings settings,
            Dictionary<string, AgentSession> sessions)
        {
            if (_turnsOf == focus.Id && sessions.TryGetValue(focus.Id, out var turnSession))
            {
                _historyFrame.Child = TurnsColumn(turnSession, now);
                return;
            }
            _historyFrame.Child = _history;
            if (_turnsOf is not null) { _turnsOf = null; _turnShown = 0; }
            var filter = new NoticeListFilter(_unread, _family, _query, settings.CodesHidden);
            var terms = filter.Terms;
            var rows = HistoryRows(notices, now, settings, sessions, filter, out var distinct, out int found);
            bool sessionsHead = _family == NoticeFamily.Agents;
            int today = distinct.Count(n => Today(n) && NoticeFamilies.In(n, _family)) +
                (_family is NoticeFamily.All or NoticeFamily.Agents ? sessions.Count : 0);
            string count = terms.Count > 0 ? Loc.T($"找到 {found} 条", $"{found} found")
                : sessionsHead ? Loc.T($"{sessions.Count} 个", Loc.Count(sessions.Count, "session", "sessions"))
                : Loc.T($"今天 {today} 条", $"{today} today");
            if (_owner.Paused && Settings.NoticesPausedUntil is { } until)
                count += Loc.T($" · 暂停至 {until.ToLocalTime():HH:mm}", $" · paused until {until.ToLocalTime():HH:mm}");
            else if (_owner._holding) count += Loc.T(" · 安静中", " · quiet");
            _count.Text = count;
            UpdateHistoryHead(sessionsHead);
            SetSessionSummary(sessionsHead ? sessions.Values : []);
            var items = new List<object>(rows);
            if (rows.Count == 0) items.Add(new HistoryLabel(terms.Count > 0 ? Loc.T("没有符合条件的通知", "No matching notices")
                : _unread ? Loc.T("没有未读的通知", "No unread notices") : Loc.T("没有通知", "No notices"), _ui));
            if (terms.Count > 0 && _family != NoticeFamily.All && rows.Count == 0)
                items.Add(new HistoryAction(Loc.T("在全部通知中搜索", "Search all notices"), () => { _family = NoticeFamily.All; Refresh(); }, _ui));
            SetHistoryPage(items, rows.FirstOrDefault(row => sessions.ContainsKey(focus.Id)
                ? row.Notice.Id == focus.Id : NoticeConversations.Key(row.Notice) == NoticeConversations.Key(focus)), filter);
        }

        private FrameworkElement Row(Notice notice, int count, bool unread, DateTimeOffset now, DeckSettings settings, IReadOnlyList<string> terms)
        {
            var line = new Grid { Margin = new Thickness(8, 7, 8, 7) };
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            line.ColumnDefinitions.Add(new ColumnDefinition());
            var icon = new Grid { Width = 24, Height = 24, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
            icon.Children.Add(Plate(notice, 24));
            if (unread) icon.Children.Add(new Ellipse { Width = 7, Height = 7, HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, -2, -2, 0), Fill = _ui.Brush(notice.Call ? _ui.Hex("success") : _ui.Accent) });
            line.Children.Add(icon);
            var text = new NoticeRowTexts { Opacity = notice.SourcePresent ? 1 : .78 };
            var words = NoticeCodes.Words(notice, settings.CodesHidden);
            var time = Words((count > 1 ? count + " · " : "") + NoticeText.Relative(notice.ReceivedAt, now), 11, 17, _ui.Tertiary);
            var title = Words("", 12.5, 17, _ui.Primary, FontWeights.SemiBold);
            var hit = terms.Count == 0 ? null : NoticeSearch.Hit(words.Title, words.Body, notice.AppName, notice.Context, terms,
                text => _ui.Width(text, 12, null) <= PreviewRoom());
            if (hit is not null) MarkMatches(title, hit.Title, hit.TitleMarks);
            else title.Text = words.Title.Length > 0 ? words.Title : notice.AppName;
            if (words.HasCode) AutomationProperties.SetName(title, words.SpokenTitle);
            text.Children.Add(title);
            text.Children.Add(time);
            string preview = words.Body.Length > 0 ? NoticeText.Summary(words.Body) : notice.AppName;
            if (preview.Length > 160) preview = preview[..(char.IsHighSurrogate(preview[159]) ? 159 : 160)];
            var detail = Words("", 12, 16, _ui.Secondary);
            if (notice.Call || notice.Category is NoticeCategory.Error or NoticeCategory.Warning)
            {
                string status = notice.Call ? Loc.T("来电", "Call") : NoticeText.CategoryName(notice.Category);
                string color = _ui.Hex(notice.Call ? "success" : notice.Category == NoticeCategory.Error ? "danger" : "caution");
                detail.Inlines.Add(new Run(status + " · ") { Foreground = _ui.Brush(color) });
            }
            PrefixLiveTime(detail, notice, now);
            var badge = NoticeCodes.Code(notice, settings.NoticeCodeCopy) is not null
                ? new DesktopNoticePageRowMark(Loc.T("验证码", "Code"), _ui.Accent) : _addon?.RowMark(notice);
            if (badge is not null)
            {
                detail.Inlines.Add(new Run(badge.Text + " · ") { Foreground = _ui.Brush(badge.Color) });
                if (badge.Then is { } then) detail.Inlines.Add(new Run(then + " · "));
            }
            if (hit is not null) MarkMatches(detail, hit.Preview, hit.PreviewMarks);
            else detail.Inlines.Add(new Run(preview));
            if (words.HasCode) AutomationProperties.SetName(detail, NoticeText.Summary(words.SpokenBody));
            text.Children.Add(detail);
            SetColumn(text, 1); line.Children.Add(text);
            AutomationProperties.SetAutomationId(line, notice.Id);
            return line;
        }

        private FrameworkElement Focus(Notice notice, IReadOnlyList<Notice> conversation, DateTimeOffset now, DeckSettings settings, AgentSession? session = null)
            => FocusColumn(notice, conversation, now, settings, session);

        private FrameworkElement Empty()
        {
            var empty = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                MaxWidth = Math.Max(200, _width - 60), Margin = new Thickness(0, 0, 0, 14) };
            var bell = Glyph(BellPath, 16, 20, 1);
            empty.Children.Add(new Border { Width = 36, Height = 36, HorizontalAlignment = HorizontalAlignment.Center,
                CornerRadius = new CornerRadius(_ui.Corner(10)), Background = _ui.Brush(_ui.Fill), Child = bell });
            var title = Words(Loc.T("没有通知", "No notices"), 19, 26, _ui.Primary, FontWeights.SemiBold);
            title.HorizontalAlignment = HorizontalAlignment.Center; title.Margin = new Thickness(0, 16, 0, 0); empty.Children.Add(title);
            string where = Settings.Style switch { CompactStyle.Notch => Loc.T("刘海", "the notch"), CompactStyle.Capsule => Loc.T("胶囊", "the capsule"), _ => Loc.T("指示条", "the indicator") };
            var hint = Words(Loc.T($"新通知到达时{where}会闪动，鼠标移上去即可在这里查看", $"When a notice arrives, {where} flashes; rest the pointer on it to see it here"),
                12.5, 18, _ui.Tertiary, wrap: true);
            hint.TextAlignment = TextAlignment.Center; hint.Margin = new Thickness(0, 5, 0, 0); empty.Children.Add(hint);
            var state = _windows.State;
            var (status, color) = state switch
            {
                NoticeSourceState.NeedsAccess => (Loc.T("尚未允许读取 Windows 通知", "Access to Windows notifications is not allowed yet"), _ui.Hex("danger")),
                NoticeSourceState.Denied => (Loc.T("Windows 已拒绝通知访问，可在系统隐私设置中开启", "Windows denies access to notifications; it can be allowed in Windows' privacy settings"), _ui.Hex("danger")),
                NoticeSourceState.Off => (Loc.T("未接收 Windows 应用通知", "Not receiving Windows notifications"), _ui.Tertiary),
                _ => (Loc.T("正在接收 Windows 应用通知", "Receiving Windows notifications"), _ui.Hex("success"))
            };
            var indicator = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 14, 0, 0) };
            indicator.Children.Add(new Ellipse { Width = 6, Height = 6, Fill = _ui.Brush(color), Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
            indicator.Children.Add(Words(status, 11.5, 16, _ui.Tertiary)); empty.Children.Add(indicator);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 18, 0, 0) };
            if (state != NoticeSourceState.Off) buttons.Children.Add(Pill(Loc.T("同步 Windows 通知", "Sync Windows notifications"), Loc.T("同步 Windows 通知", "Sync Windows notifications"), Sync, 32));
            buttons.Children.Add(Pill(Loc.T("通知设置", "Notice settings"), Loc.T("通知设置", "Notice settings"), () => _desktop.OpenSettings(SettingsId + ".general", null), 32));
            empty.Children.Add(buttons);
            return empty;
        }

        private IReadOnlyList<NoticeFamily> Families() => NoticeFamilies.Shown(Inbox.Notices,
            _owner._environment?.Agent?.Invoke()?.All.Count > 0, Settings.MailAccounts.Count > 0);

        private static string FamilyIcon(NoticeFamily family) => family switch
        {
            NoticeFamily.Agents => "M12 8V4H8 M6 8h12a2 2 0 0 1 2 2v8a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2v-8a2 2 0 0 1 2-2z M2 14h2 M20 14h2 M15 13v2 M9 13v2",
            NoticeFamily.Mail => "M4 4h16a2 2 0 0 1 2 2v12a2 2 0 0 1-2 2H4a2 2 0 0 1-2-2V6a2 2 0 0 1 2-2z M22 7l-8.97 5.7a1.94 1.94 0 0 1-2.06 0L2 7",
            _ => "M4 4 H10 V10 H4Z M4 14 H10 V20 H4Z M14 14 H20 V20 H14Z M14 7H20 M17 4V10"
        };

        private ListBox HistoryList()
        {
            var list = new ListBox { Margin = new Thickness(-8, 10, 0, 0), BorderThickness = new Thickness(0),
                Background = Brushes.Transparent, HorizontalContentAlignment = HorizontalAlignment.Stretch };
            ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
            ScrollViewer.SetVerticalScrollBarVisibility(list, ScrollBarVisibility.Auto);
            ScrollViewer.SetCanContentScroll(list, true);
            VirtualizingPanel.SetIsVirtualizing(list, true);
            VirtualizingPanel.SetVirtualizationMode(list, VirtualizationMode.Recycling);
            VirtualizingPanel.SetScrollUnit(list, ScrollUnit.Pixel);
            list.ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(VirtualizingStackPanel)));
            list.ItemTemplate = new DataTemplate { VisualTree = new FrameworkElementFactory(typeof(HistoryCell)) };
            var style = new Style(typeof(ListBoxItem));
            style.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
            style.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
            var chrome = new FrameworkElementFactory(typeof(Border), "Chrome");
            chrome.SetValue(Border.CornerRadiusProperty, new CornerRadius(_ui.Corner(10)));
            chrome.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            chrome.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
            var template = new ControlTemplate(typeof(ListBoxItem)) { VisualTree = chrome };
            foreach (var (property, fill) in new[] { (IsMouseOverProperty, "hover"), (ListBoxItem.IsSelectedProperty, "fillSelected") })
            {
                var trigger = new Trigger { Property = property, Value = true };
                trigger.Setters.Add(new Setter(Border.BackgroundProperty, _ui.Brush(_ui.Hex(fill)), "Chrome"));
                template.Triggers.Add(trigger);
            }
            style.Setters.Add(new Setter(Control.TemplateProperty, template)); list.ItemContainerStyle = style;
            list.SizeChanged += (_, _) =>
            {
                double extent = list.ActualHeight;
                if (extent <= FootFade) return;
                list.OpacityMask = new LinearGradientBrush(new GradientStopCollection
                { new(Colors.Black, 0), new(Colors.Black, 1 - FootFade / extent), new(Colors.Transparent, 1) }, 90);
            };
            AutomationProperties.SetName(list, Loc.T("最近通知", "Recent notices"));
            return list;
        }

        private Button Pill(string words, string name, Action action, double height)
        {
            var label = Words(words, 12, 18, _ui.Primary, FontWeights.SemiBold);
            label.VerticalAlignment = VerticalAlignment.Center; label.HorizontalAlignment = HorizontalAlignment.Center;
            var face = new Border { Height = height, CornerRadius = new CornerRadius(_ui.Corner(height / 2)), Child = label,
                Background = _ui.Brush(_ui.Fill), Padding = new Thickness(height == 24 ? 8 : 14, 0, height == 24 ? 8 : 14, 0) };
            return _ui.Bare(face, name, action, (over, down) => face.Background = _ui.Brush(down ? _ui.Hex("pressed") : over ? _ui.FillSelected : _ui.Fill));
        }

        private FrameworkElement Plate(Notice notice, double size)
        {
            if (_owner.NoticeMark(notice, Settings, _ui, size, DesktopNoticeMarkSlot.Page) is { } mark) return mark;
            if (notice.IconRef is { } icon)
            {
                ImageSource? image = _icons?.Handles(icon) == true ? _icons.GetIcon(icon, out _) : _owner.ReadNoticeIcon(icon);
                if (image is not null) return new Image { Source = image, Width = size, Height = size, Stretch = Stretch.Uniform };
            }
            var accent = NoticeAccent(notice, Settings);
            return _desktop.IconPlate(notice.AppName, NoticeIconPath(notice.IconRef), size, _request.Readable(accent, PanelThemes.GraphicContrast));
        }

        private void IconLoaded(string reference)
        {
            if (_focusGlow is { } focus && (focus.Notice.IconRef == reference || focus.Notice.Picture == reference))
                PaintGlow(focus.Glow, focus.Notice);
            if (!Inbox.Notices.Any(notice => notice.IconRef == reference) &&
                !(_agents?.All.Any(session => "agent:" + session.Harness == reference) ?? false)) return;
            if (ReplyKeepsPage() || _addon?.EditorOpen == true || _focusWords.Any(box => box.IsKeyboardFocusWithin))
            {
                ChangeSearchList();
                return;
            }
            _focusKey = null;
            QueueRefresh();
        }

        private FrameworkElement Glyph(string data, double units, double size, double stroke) => new Viewbox
        {
            Width = size, Height = size, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false, Child = new Grid { Width = units, Height = units, Children =
                { new Path { Data = Geometry.Parse(data), Stretch = Stretch.None, Stroke = _ui.Brush(_ui.Secondary), StrokeThickness = stroke } } }
        };

        private TextBlock Words(string words, double size, double line, string color, FontWeight? weight = null, bool wrap = false) =>
            _ui.Words(words, size, line, color, weight, wrap);
        private static bool Today(Notice notice) => notice.ReceivedAt.ToLocalTime().Date == DateTime.Today;
        private static void Detach(FrameworkElement element) { if (element.Parent is Panel parent) parent.Children.Remove(element); }
        private void Sync() { if (!_owner._disposed) _windows.Refresh(); }
        private void ClearCompleted()
        {
            if (_owner._disposed || MessageBox.Show(Loc.T("清除最近通知并保留运行中的计时和计划提醒？", "Clear recent notices and keep running timers and scheduled reminders?"),
                Loc.T("通知", "Notices"), MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
            Inbox.ClearDone(DateTimeOffset.UtcNow);
            foreach (string id in _owner._waiting.Keys.Where(id => Inbox.Find(id) is null).ToArray()) _owner.EndWait(id, NoticeWaits.Dismissed);
        }
    }

    private sealed record NoticeListItem(Notice Notice, Func<FrameworkElement> Create);
    private sealed record HistoryLabel(string Text, IPanelControls Controls);
    private sealed record HistoryAction(string Text, Action Run, IPanelControls Controls);

    public sealed class HistoryCell : Decorator
    {
        public HistoryCell() => DataContextChanged += (_, args) => Child = args.NewValue switch
        {
            NoticeListItem row => row.Create(),
            HistoryLabel label => Text(label.Text, label.Controls),
            HistoryAction action => Text(action.Text, action.Controls),
            _ => null
        };

        private static FrameworkElement Text(string words, IPanelControls controls)
        {
            var text = controls.Words(words, 12, 18, controls.Tertiary);
            text.Margin = new Thickness(8, 5, 0, 8);
            return text;
        }
    }
}
