using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BrimDeck.Core;
using BrimDeck.Core.Agents;
using BrimDeck.Core.Agenda;
using BrimDeck.Core.Notices;
using BrimDeck.DesktopContracts;
namespace BrimDeck.Notices;
public sealed partial class NoticesPlugin
{
    private sealed partial class NoticePageView
    {
    private FrameworkElement FocusColumn(Notice notice, IReadOnlyList<Notice> conversation, DateTimeOffset now, DeckSettings settings, BrimDeck.Core.Agents.AgentSession? asSession = null)
    {
        _focusWordsGeneration++;
        _wordBatches = null;
        if (asSession is null) _focusTimes.Clear();
        _focusScroll = null;
        var accent = FocusAccent(notice);
        _focusWords.Clear();
        var column = new Grid { ClipToBounds = false };
        AutomationProperties.SetAutomationId(column, notice.Id);
        // A faint glow in the color of the picture in front (the sender's avatar, or the application's icon) behind the column, as
        // the music page takes its color from the cover. As wide as the column (and 60 beyond it to the left), not a fixed 420: a glow
        // wider than its column is cut at the column's edge where it is still visible.
        var glow = new Border
        {
            Height = 300, Margin = new Thickness(-60, -64, 0, 0), HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false
        };
        PaintGlow(glow, notice);
        _focusGlow = (glow, notice);
        column.Children.Add(glow);
        var stack = new DockPanel { LastChildFill = true };
        column.Children.Add(stack);

        // The status line: what kind of notice is in front, and how many of the same conversation it stands for.
        var group = conversation.ToList();
        var meta = new DockPanel { Height = 20 };
        DockPanel.SetDock(meta, System.Windows.Controls.Dock.Top); stack.Children.Add(meta);
        var (status, color) = asSession is not null ? SessionWord(asSession.PageState) : FocusStatus(notice);
        // A dot and the words centred together by the letters as drawn (DotWords).
        if (color is not null) meta.Children.Add(FocusDotWords(status, 12, 20, color, color, 6, FontWeights.SemiBold));
        else meta.Children.Add(FocusUI.Fixed(status, 12, 20, FocusUI.Secondary, FontWeights.SemiBold));
        string aside = asSession is not null ? SessionMeta(asSession, now)
            : group.Count > 1 ? Loc.T($"{group.Count} 条合并", $"{group.Count} merged") : NoticeText.OriginName(notice.Origin, notice.Distro);
        var asideText = FocusUI.Fixed(aside, 11.5, 20, FocusUI.Tertiary); asideText.HorizontalAlignment = HorizontalAlignment.Right;
        meta.Children.Add(asideText);

        // The hero: the icon as the cover, the application and when, the title, and where it came from.
        var hero = new Grid { Margin = new Thickness(0, 12, 0, 0) };
        hero.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        hero.ColumnDefinitions.Add(new ColumnDefinition());
        DockPanel.SetDock(hero, System.Windows.Controls.Dock.Top); stack.Children.Add(hero);
        // The cover is drawn at 56 and shown smaller on a narrow column (HeroNarrow), leaving the words more room.
        var plate = FocusPlate(notice, 56);
        var cover = new Viewbox { Width = 56, Height = 56, Stretch = Stretch.Uniform, Child = plate };
        var coverBox = new Border { Child = cover, VerticalAlignment = VerticalAlignment.Center };
        hero.Children.Add(coverBox);
        // Only the icon opens what the main button opens: the application, or else the mailbox ("打开邮箱"). The words beside it are
        // for selecting and copying, and a press between them does nothing. The hero takes a right click anywhere (OfferCopy).
        hero.Background = Brushes.Transparent;
        Func<Task>? openFromIcon = CanOpenFromPage(notice) ? () => OpenFromPage(notice)
            : _addon?.OwnsNotice(notice)!=true && PageMainAction(notice) is { Kind: NoticeActionKind.Open } mailbox
                ? async () => { await _owner.RunAsync(notice, mailbox); Refresh(); } : null;
        if (openFromIcon is not null)
        {
            coverBox.Background = Brushes.Transparent; coverBox.Cursor = Cursors.Hand;
            coverBox.MouseLeftButtonUp += (_, e) => { e.Handled = true; _ = openFromIcon(); };
        }
        var who = new StackPanel { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(who, 1); hero.Children.Add(who);
        // The sender's second line (a project, a branch, a session) stands between the source and the time.
        // A session's approval or question names the session; what it asks ("请求运行命令") is the third line.
        string SourceWords(DateTimeOffset at) => notice.AppName + (notice.Context.Length > 0 ? " · " + notice.Context : "") + " · " + NoticeText.Relative(notice.ReceivedAt, at);
        var source = SelectableWords(asSession is not null ? asSession.Name + (asSession.Project.Length > 0 ? " · " + asSession.Project : "") : SourceWords(now), 12, 17, FocusUI.Secondary, line: true);
        who.Children.Add(TrimmedLine(source));
        // A selection in the line is kept while its time has not moved on: setting its text clears it.
        if (asSession is null) _focusTimes.Add(at => { if (SourceWords(at) is var words && source.Text != words) source.Text = words; });
        // A verification code is hidden wherever the notice shows its words, and a screen reader is told so instead of hearing dots.
        var shown = NoticeCodes.Words(notice, Settings.CodesHidden);
        var title = SelectableWords(asSession?.Shown ?? (shown.Title.Length > 0 ? shown.Title : notice.AppName), 19, 25, FocusUI.Primary, line: true, FontWeights.SemiBold);
        title.Margin = new Thickness(0, 2, 0, 0);
        if (asSession is null && shown.HasCode && notice.Title.Length > 0) AutomationProperties.SetName(title, shown.SpokenTitle);
        who.Children.Add(TrimmedLine(title));
        string context = asSession is not null ? shown.Title
            : _addon?.EditorOpen == true && NoticeText.Summary(shown.Body) is { Length: > 0 } summary ? summary : ShownPresent(notice) ? NoticeText.CategoryName(notice.Category) : Loc.T("来源已关闭这条通知", "Closed at the source");
        Grid? contextLine = null;
        if (context.Length > 0) { var ctx = SelectableWords(context, 12, 17, FocusUI.Tertiary, line: true); ctx.Margin = new Thickness(0, 2, 0, 0); contextLine = TrimmedLine(ctx); who.Children.Add(contextLine); }
        // On a narrow column the cover is smaller, and the third line is left out where it does not fit whole: cut, it says too
        // little to keep. The title and the line above it end in "…" (TrimmedLine).
        hero.SizeChanged += (_, e) =>
        {
            if (!e.WidthChanged) return;
            bool narrow = e.NewSize.Width < HeroNarrow;
            cover.Width = cover.Height = narrow ? 40 : 56;
            who.Margin = new Thickness(narrow ? 10 : 14, 0, 0, 0);
        };
        // The line's whole width is kept (FitLineBox): measuring it again at each new width of a drag cost a layout of its words per frame.
        if (contextLine is not null && contextLine.Children[1] is FitLineBox whole)
            who.SizeChanged += (_, e) =>
            {
                if (e.WidthChanged) contextLine.Visibility = whole.Natural <= e.NewSize.Width ? Visibility.Visible : Visibility.Collapsed;
            };

        // The buttons, at the foot of the column.
        var buttons = Actions(notice, settings, conversation, asSession);
        DockPanel.SetDock(buttons, System.Windows.Controls.Dock.Bottom); stack.Children.Add(buttons);
        // The form adding the notice to the planner, or changing what it added, takes the place of the strip and the words.
        if (_addon?.Editor(notice, _height) is { } form) { if (_height < 300) meta.Visibility = hero.Visibility = Visibility.Collapsed; stack.Children.Remove(buttons); stack.Children.Add(form); return column; }
        // A sender's questions take the place of the strip and the words: the questions are the words.
        if (_owner._waiting.TryGetValue(notice.Id, out var pending) && notice.Questions.Count > 0)
        {
            if (!_questions.TryGetValue(notice.Id, out var saved) || saved.Wait != pending)
                _questions[notice.Id] = saved = (pending, _owner.Questions(notice, _ui));
            Detach(saved.View); stack.Children.Add(saved.View); return column;
        }
        // Above them, what BrimDeck read from the notice: a time to add to the planner, what was added, a verification code.
        // A WeChat chat can be answered here, right above the buttons.
        // A session's approval offers neither (its session's focus shows what it asks and the answers only).
        if (asSession is null && ReplyStrip(notice) is { } reply) { DockPanel.SetDock(reply, System.Windows.Controls.Dock.Bottom); stack.Children.Add(reply); }
        var verification = NoticeCodes.Code(notice, settings.NoticeCodeCopy);
        var strip = verification is not null ? CodeStrip(notice, verification, settings.CodesHidden) : _addon?.Strip(notice);
        if (asSession is null && strip is not null) { DockPanel.SetDock(strip, Dock.Bottom); stack.Children.Add(strip); }

        // The words, scrolling within the column when they are long; the other messages of the same conversation under them. Only
        // the messages in view are laid out again for each width of a drag (ViewportStack).
        var words = new ViewportStack { Margin = new Thickness(0, 0, 0, WordsFadeHeight) };
        if (NoticeTimeLine(notice, now) is { } timeLine) { timeLine.FontSize = 13; timeLine.FontWeight = FontWeights.SemiBold; timeLine.Margin = new Thickness(0, 0, 0, 4); words.Children.Add(timeLine); }
        if (notice.Body.Length > 0)
        {
            var body = SelectableWords(shown.Body, group.Count > 1 ? 14 : 13, group.Count > 1 ? 22 : 21, FocusUI.Primary, line: false);
            if (shown.HasCode) AutomationProperties.SetName(body, shown.SpokenBody);
            if (group.Count > 1)
            {
                // Among the messages of a conversation the newest carries its time on the right as the others do.
                var newest = new DockPanel();
                var when = FocusUI.Fixed(NoticeText.Relative(notice.ReceivedAt, now), 11, 22, FocusUI.Tertiary);
                DockPanel.SetDock(when, System.Windows.Controls.Dock.Right); when.Margin = new Thickness(8, 0, 0, 0); when.VerticalAlignment = VerticalAlignment.Top;
                newest.Children.Add(when);
                _focusTimes.Add(at => SetTime(when, notice, at));
                newest.Children.Add(body);
                words.Children.Add(newest);
            }
            else words.Children.Add(body);
        }
        if (notice.Code.Length > 0) words.Children.Add(NoticeCodeBlock(notice.Code));
        if (notice.Progress is { } progress) words.Children.Add(ProgressTrack(progress, accent));
        if (group.Count > 1)
        {
            // The other messages in full, wrapped and selectable like the newest: a chat's messages are put together here, so cutting
            // them to a line would leave the rest of what was said nowhere to read. Up to twenty, the first few at once and the rest
            // from queued passes: built all at once, their text boxes held the panel's opening for well over a frame.
            words.Children.Add(new Border { Height = 1, Background = FocusUI.Brush(FocusUI.Hairline), Margin = new Thickness(0, 8, 0, 2) });
            var others = group.Where(n => !ReferenceEquals(n, notice)).Take(20).ToList();
            _wordBatches = new RowBatches<Notice>(others, (_, other) => AddOtherWords(words, other, now),
                PostFocusWords, OtherWordsBatch);
            _wordBatches.Start(InitialOtherWords);
        }
        var scroll = new ScrollViewer { Content = words, Margin = new Thickness(0, 14, 0, 0), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, PanningMode = PanningMode.VerticalOnly,
            Background = Brushes.Transparent };
        _focusScroll = scroll;
        // A right click on the words or on the lines beside the icon offers to copy what is selected, the whole text and the title.
        // Also after a text box has marked the click handled, and marking it handled here keeps the text box's own menu away.
        void OfferCopy(object sender, MouseButtonEventArgs e)
        {
            string selected = WordsBox(e.OriginalSource) is { SelectionLength: > 0 } picked ? picked.SelectedText : "";
            var text = CopyText(notice, group.Count > 0 ? group : [notice]);
            if (selected.Length == 0 && text is not { Length: > 0 }) return;
            e.Handled = true;
            var menu = NewFocusMenu();
            if (selected.Length > 0) menu.Items.Add(FocusMenuItem(Loc.T("复制所选文字", "Copy selection"), () => CopyWords(selected)));
            if (text is { Length: > 0 }) menu.Items.Add(FocusMenuItem(Loc.T("复制内容", "Copy text"), () => CopyWords(text)));
            if (shown.Title.Length > 0) menu.Items.Add(FocusMenuItem(Loc.T("复制标题", "Copy title"), () => CopyWords(shown.Title)));
            _ui.ShowContextMenu((FrameworkElement)sender, menu);
        }
        scroll.AddHandler(MouseRightButtonUpEvent, new MouseButtonEventHandler(OfferCopy), true);
        hero.AddHandler(MouseRightButtonUpEvent, new MouseButtonEventHandler(OfferCopy), true);
        // A long text fades at the column's foot rather than being cut mid line.
        NoticeFade.Foot(scroll, WordsFadeHeight);
        _desktop.Presentation.Scroll(scroll);
        stack.Children.Add(scroll);
        AutomationProperties.SetAutomationId(column, notice.Id);
        return column;
    }

    // The earlier messages of the focus's conversation built at once, and per queued pass afterwards.
    private const int InitialOtherWords = 4, OtherWordsBatch = 3;
    // The focus column's words, while it shows them.
    private ScrollViewer? _focusScroll;
    private RowBatches<Notice>? _wordBatches;

    // One earlier message of the focus's conversation under its newest: its words, wrapped, and when it came on the right.
    private void AddOtherWords(Panel words, Notice other, DateTimeOffset now)
    {
        var otherWords = NoticeCodes.Words(other, Settings.CodesHidden);
        if (otherWords.Body.Length == 0) return;
        var line = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
        var when = FocusUI.Fixed(NoticeText.Relative(other.ReceivedAt, now), 11, 20, FocusUI.Tertiary);
        DockPanel.SetDock(when, System.Windows.Controls.Dock.Right); when.Margin = new Thickness(8, 0, 0, 0); when.VerticalAlignment = VerticalAlignment.Top;
        line.Children.Add(when);
        _focusTimes.Add(at => SetTime(when, other, at));
        var text = SelectableWords(otherWords.Body, 13, 20, FocusUI.Secondary, line: false);
        if (otherWords.HasCode) AutomationProperties.SetName(text, otherWords.SpokenBody);
        line.Children.Add(text);
        words.Children.Add(line);
    }

    // Words of the focus that the pointer can select (PanelSelectableText), drawn as the text they replace. line: one line of the
    // given height, cut at the column's edge (TrimmedLine gives it an ellipsis; a drag along it brings the rest into view); otherwise
    // wrapped. A press on them gives the panel the keyboard, so Ctrl+C copies the selection.
    private TextBox SelectableWords(string text, double size, double lineHeight, string color, bool line, FontWeight? weight = null)
    {
        var box = new TextBox
        {
            Style = FocusTextStyle(), Text = text, FontFamily = FocusUI.PanelFont, FontSize = size, FontWeight = weight ?? FontWeights.Normal,
            Foreground = FocusUI.Brush(color), TextWrapping = line ? TextWrapping.NoWrap : TextWrapping.Wrap,
            FlowDirection = NoticeText.RightToLeft(text) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight
        };
        TextBlock.SetLineHeight(box, lineHeight); TextBlock.SetLineStackingStrategy(box, LineStackingStrategy.BlockLineHeight);
        if (line) { box.Height = lineHeight; box.VerticalContentAlignment = VerticalAlignment.Center; }
        box.PreviewMouseLeftButtonDown += (_, _) => _desktop.BeginTextInput(box);
        WatchWords(box);
        return box;
    }

    // Selectable words of the focus column. Each text box keeps its selection, and shows it after losing the keyboard
    // (PanelSelectableText), so a left press anywhere on the panel other than in a box clears the selections of every other box,
    // as a press beside selected text does in a browser.
    private void WatchWords(TextBox box)
    {
        _focusWords.Add(box);
        if (_wordsPressWatched) return;
        _wordsPressWatched = true;
        PreviewMouseLeftButtonDown += (_, e) =>
        {
            var pressed = WordsBox(e.OriginalSource);
            foreach (var other in _focusWords) if (!ReferenceEquals(other, pressed) && other.SelectionLength > 0) other.Select(0, 0);
        };
    }
    private bool _wordsPressWatched;

    // Below this width (DIP) the hero shows its cover at 40 instead of 56.
    private const double HeroNarrow = 260;

    // A line of SelectableWords that ends in "…" where the column cuts it. A text box has no ellipsis, so while its words are cut
    // and nothing in them is selected or pressed, the same words in a TextBlock that trims them are shown in its place. The box
    // stays under the pointer (it is only made transparent), so a press shows it again, and a drag selects and brings the rest into view.
    private static Grid TrimmedLine(TextBox box)
    {
        var shown = new TextBlock
        {
            Text = box.Text, FontFamily = box.FontFamily, FontSize = box.FontSize, FontWeight = box.FontWeight, Foreground = box.Foreground, FlowDirection = box.FlowDirection,
            TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Top,
            LineHeight = TextBlock.GetLineHeight(box), LineStackingStrategy = LineStackingStrategy.BlockLineHeight, Opacity = 0
        };
        // The trimmed words are laid out again only while they are cut (FitLineBox), not at every width of a drag.
        var fit = new FitLineBox { Child = shown, IsHitTestVisible = false };
        var host = new Grid { Margin = box.Margin, Children = { box, fit } };
        box.Margin = new Thickness(0);
        bool pressed = false, placed = false;
        void Update()
        {
            // The trimmed words start where the box's first letter does, which a text box sets in from its edge by itself. Left to
            // right that place does not change with the width, so it is asked for once.
            if ((!placed || box.FlowDirection == FlowDirection.RightToLeft) && box.IsLoaded && box.Text.Length > 0
                && box.GetRectFromCharacterIndex(0) is { IsEmpty: false } first && double.IsFinite(first.Left) && double.IsFinite(first.Top))
            {
                var margin = new Thickness(first.Left, first.Top, first.Left, -first.Top);
                if (shown.Margin != margin) shown.Margin = margin;
                placed = true;
            }
            bool trimmed = !pressed && box.SelectionLength == 0 && !box.IsKeyboardFocusWithin && fit.Cut;
            if (trimmed && shown.Opacity == 0) box.ScrollToHome();
            shown.Opacity = trimmed ? 1 : 0;
            box.Opacity = trimmed ? 0 : 1;
        }
        host.SizeChanged += (_, _) => host.Dispatcher.BeginInvoke(Update, System.Windows.Threading.DispatcherPriority.Loaded);
        box.PreviewMouseLeftButtonDown += (_, _) => { pressed = true; Update(); };
        box.PreviewMouseLeftButtonUp += (_, _) => { pressed = false; Update(); };
        box.LostMouseCapture += (_, _) => { pressed = false; Update(); };
        box.SelectionChanged += (_, _) => { if (!pressed) Update(); };
        box.LostKeyboardFocus += (_, _) => Update();
        // New words (a relative time moved on, RetimeFocus): the trimmed copy takes them, and the line's whole width is measured again.
        box.TextChanged += (_, _) =>
        {
            shown.Text = box.Text; fit.Reset(); placed = false;
            host.Dispatcher.BeginInvoke(Update, System.Windows.Threading.DispatcherPriority.Loaded);
        };
        return host;
    }

    // The focus column's selectable words (SelectableWords), from the column built last.
    private readonly List<TextBox> _focusWords = [];

    // The panel opens without the keyboard (PanelKeyboard). A press on the words takes it, before the text box handles the press,
    // so the selection can be copied with Ctrl+C; the window that had it gets it back when the panel closes. Under mouse
    // pass-through without the keyboard (PanelTakesKeyboard) the panel keeps out of it, and the right-click menu still copies.
    // The text box of the focus's words that holds an element the pointer is on, or null.
    private static TextBox? WordsBox(object? source)
    {
        for (var element = source as DependencyObject; element is not null; element = element is Visual ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element))
            if (element is TextBox box) return box;
        return null;
    }

    // Whether the page shows a notice as still there at its source: a test notice, and one whose source never says it is gone
    // (NoticeKeys.NeverClosed: a taskbar flash, a Feishu banner, a DingTalk message popup), are never "closed at the source".
    private static bool ShownPresent(Notice notice) => notice.SourcePresent || notice.Origin == NoticeOrigin.Test || NoticeKeys.NeverClosed(notice.InstanceKey);

    // The status line's words and its dot's color (null for no dot).
    private (string Text, string? Color) FocusStatus(Notice notice)
    {
        if (notice.Call) return (Loc.T("来电", "Incoming call"), _ui.Hex("success"));
        if (notice.Awaited && notice.Questions.Count > 0) return (Loc.T("需要选择", "Needs a choice"), _ui.Accent);
        if (notice.Awaited && AgentKeys.Ask(notice.ReplaceKey) is not null) return (Loc.T("等待审批", "Waiting for approval"), _ui.Hex("caution"));
        if (notice.Category == NoticeCategory.Error) return (NoticeText.CategoryName(notice.Category), _ui.Hex("danger"));
        if (notice.Category == NoticeCategory.Warning) return (NoticeText.CategoryName(notice.Category), _ui.Hex("caution"));
        bool latest = Inbox.Notices.Count > 0 && ReferenceEquals(Inbox.Notices[0], notice);
        return (latest ? Loc.T("最新", "Latest") : Loc.T("通知", "Notice"), null);
    }

    private FrameworkElement ProgressTrack(double progress, Color accent)
    {
        double done = Math.Clamp(progress, 0, 1);
        var row = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        var label = FocusUI.Fixed(Loc.T($"{done:P0}", $"{done:P0}"), 11, 16, FocusUI.Tertiary); DockPanel.SetDock(label, System.Windows.Controls.Dock.Right); label.Margin = new Thickness(10, 0, 0, 0);
        row.Children.Add(label);
        var track = new Grid { Height = 3, VerticalAlignment = VerticalAlignment.Center };
        track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(done, GridUnitType.Star), MinWidth = 3 });
        track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1 - done, GridUnitType.Star) });
        var rail = new Border { Background = FocusUI.Brush(FocusUI.Track), CornerRadius = new CornerRadius(1.5) }; Grid.SetColumnSpan(rail, 2);
        track.Children.Add(rail);
        track.Children.Add(new Border { Background = new SolidColorBrush(accent), CornerRadius = new CornerRadius(1.5) });
        row.Children.Add(track);
        AutomationProperties.SetName(row, Loc.T($"进度 {done:P0}", $"Progress {done:P0}"));
        return row;
    }


    }
}
