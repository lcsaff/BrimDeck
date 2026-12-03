using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.Core.Notices;

namespace BrimDeck.Notices;

public sealed partial class NoticesPlugin
{
    private sealed partial class NoticePageView
    {
        private const string SearchPath = "M 10.5,3.5 A 7,7 0 1 1 10.5,17.5 A 7,7 0 0 1 10.5,3.5 M 15.6,15.6 L 21,21";
        private const string ClearPath = "M 6.5,6.5 L 13.5,13.5 M 13.5,6.5 L 6.5,13.5";
        private const int SearchGrow = 200, SearchShrink = 160;
        private const double BoxFilterGap = 4;
        private static readonly IEasingFunction SearchEase = FreezeEase();
        private Grid? _toolbar, _searchHost;
        private TextBox? _search;
        private TextBlock? _searchHint;
        private Button? _searchClear, _searchButton;
        private Border? _sourceFilter;
        private Window? _searchWindow;
        private string _query = "", _filterKey = "";
        private bool _searching, _searchClosing, _searchQueued;
        private int _searchMotion;
        private NoticeFamily? _familyDrawn;
        private (int Generation, Brush Fill)? _markFill;

        internal FrameworkElement BuildToolbar()
        {
            if (_toolbar is null)
            {
                _toolbar = new Grid { Margin = new Thickness(0, 0, NoticeToolbarFit.GearGap, 0), VerticalAlignment = VerticalAlignment.Center };
                if (_request.Scale != 1) _toolbar.LayoutTransform = new ScaleTransform(_request.Scale, _request.Scale);
            }
            PaintToolbar();
            return _toolbar;
        }

        private void PaintToolbar(bool opening = false)
        {
            if (_toolbar is not { } toolbar) return;
            bool any = Inbox.Notices.Count > 0 || _agents?.All.Count > 0;
            toolbar.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
            if (!any) { ResetSearch(); return; }
            var families = Families();
            var plan = NoticeToolbarFit.Fit(_width, 34, _width - _header.RightMargin - PanelHeader.SettingsWidth,
                families.Select(family => _ui.Width(NoticeFamilies.Label(family), 11.5, null)).ToArray());
            var host = SearchHost(toolbar);
            if (plan.Form == NoticeFilterForm.None)
            {
                if (_sourceFilter is not null) _sourceFilter.Visibility = Visibility.Collapsed;
            }
            else
            {
                string key = string.Join('|', plan.Form, string.Join(',', families), _family, _header.ButtonHeight, _ui.Generation, Loc.Language);
                if (_sourceFilter is null || key != _filterKey)
                {
                    if (_sourceFilter is not null) toolbar.Children.Remove(_sourceFilter);
                    _sourceFilter = FamilyFilter(families, plan.Form);
                    _sourceFilter.SizeChanged += (_, _) => ClipFilter();
                    toolbar.Children.Insert(0, _sourceFilter);
                    _filterKey = key;
                }
                _sourceFilter.Visibility = Visibility.Visible;
                _sourceFilter.Margin = new Thickness(0, 0, NoticeToolbarFit.SearchButton + NoticeToolbarFit.FilterGap, 0);
            }
            _searchButton!.Height = _header.SwitchHeight;
            _searchButton.Visibility = _searching || _searchClosing ? Visibility.Collapsed : Visibility.Visible;
            if (_searching)
            {
                bool wasShown = host.Visibility == Visibility.Visible;
                host.Visibility = Visibility.Visible;
                host.Height = _header.SwitchHeight;
                _searchClear!.Visibility = Visibility.Visible;
                string name = SearchHint();
                _searchHint!.Text = name;
                AutomationProperties.SetName(_search!, name);
                if (opening && !wasShown)
                {
                    host.BeginAnimation(WidthProperty, null);
                    host.Width = NoticeToolbarFit.SearchButton;
                }
                if (opening || (double)host.GetAnimationBaseValue(WidthProperty) != plan.BoxWidth)
                    GlideSearch(host, plan.BoxWidth, SearchGrow, opening && SearchAnimates);
            }
            else if (!_searchClosing) host.Visibility = Visibility.Collapsed;
            ClipFilter();
        }

        private Border FamilyFilter(IReadOnlyList<NoticeFamily> families, NoticeFilterForm form)
        {
            var segments = new List<Button>();
            double height = _header.ButtonHeight;
            foreach (var family in families)
            {
                bool on = family == _family;
                string name = NoticeFamilies.Label(family);
                string ink = on ? _ui.Primary : _ui.Secondary;
                Button segment;
                if (form == NoticeFilterForm.Text || family == NoticeFamily.All)
                {
                    double pad = (form == NoticeFilterForm.Text ? NoticeToolbarFit.WordPadding : NoticeToolbarFit.AllPadding) / 2;
                    var label = Words(name, 11.5, 17, ink);
                    segment = _ui.Segment(label, name, on, () => ChooseFamily(family),
                        bright => label.Foreground = _ui.Brush(bright ? _ui.Primary : _ui.Secondary), height, new Thickness(pad, 0, pad, 0));
                }
                else
                {
                    var glyph = (Viewbox)Glyph(FamilyIcon(family), 24, 15, 2);
                    var path = ((Grid)glyph.Child).Children.OfType<System.Windows.Shapes.Path>().Single();
                    path.Stroke = _ui.Brush(ink);
                    glyph.UseLayoutRounding = false;
                    var box = new Grid { Width = NoticeToolbarFit.IconWidth, Children = { glyph } };
                    segment = _ui.Segment(box, name, on, () => ChooseFamily(family),
                        bright => path.Stroke = _ui.Brush(bright ? _ui.Primary : _ui.Secondary), height, new Thickness(0));
                    segment.ToolTip = name;
                }
                if (on) AutomationProperties.SetItemStatus(segment, Loc.T("已选中", "Selected"));
                segments.Add(segment);
            }
            int selected = Array.IndexOf(families.ToArray(), _family);
            int previous = _familyDrawn is { } old && old != _family ? Array.IndexOf(families.ToArray(), old) : -1;
            _familyDrawn = _family;
            var group = _ui.Segments(segments, selected, previous >= 0 ? previous : null, SearchAnimates);
            group.HorizontalAlignment = HorizontalAlignment.Right;
            AutomationProperties.SetName(group, Loc.T("通知来源", "Notice source"));
            return group;
        }

        private void ChooseFamily(NoticeFamily family)
        {
            if (_family == family) return;
            _family = family;
            ChangeSearchList();
            PaintToolbar();
        }

        private string SearchHint()
        {
            if (_family == NoticeFamily.All) return Loc.T("搜索通知", "Search notices");
            string label = NoticeFamilies.Label(_family);
            return Loc.T("在" + (label.All(char.IsAscii) ? " " + label + " " : label) + "中搜索", "Search in " + label);
        }

        private Grid SearchHost(Grid toolbar)
        {
            if (_searchHost is not null) return _searchHost;
            _searchButton = _ui.Face(Glyph(SearchPath, 24, 15, 2), Loc.T("搜索通知", "Search notices"), OpenSearch,
                _header.SwitchHeight, PanelHeader.SwitchRadius, new Thickness(0));
            _searchButton.Width = NoticeToolbarFit.SearchButton;
            _searchButton.HorizontalAlignment = HorizontalAlignment.Right;
            AutomationProperties.SetAutomationId(_searchButton, "notices.search");
            toolbar.Children.Add(_searchButton);

            var box = Application.Current.TryFindResource("ShelfTextBox") is Style style ? new TextBox { Style = style } : NoticeTextField.Box(_ui);
            box.FontFamily = _ui.PanelFont;
            box.FontSize = 12.5;
            box.Padding = new Thickness(26, 0, 28, 0);
            box.VerticalContentAlignment = VerticalAlignment.Center;
            InputMethod.SetIsInputMethodEnabled(box, true);
            AutomationProperties.SetAutomationId(box, "notices.search.query");
            var host = new Grid { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
                Visibility = Visibility.Collapsed, Width = NoticeToolbarFit.SearchButton, ClipToBounds = true, Children = { box } };
            var hint = Words("", 12.5, 18, _ui.Tertiary);
            hint.IsHitTestVisible = false;
            hint.Margin = new Thickness(30, 0, 24, 0);
            hint.VerticalAlignment = VerticalAlignment.Center;
            host.Children.Add(hint);
            var glass = Glyph(SearchPath, 24, 12, 2);
            glass.HorizontalAlignment = HorizontalAlignment.Left;
            glass.Margin = new Thickness(9, 0, 0, 0);
            host.Children.Add(glass);
            var cross = (Viewbox)Glyph(ClearPath, 20, 20, 1.4);
            var crossPath = ((Grid)cross.Child).Children.OfType<System.Windows.Shapes.Path>().Single();
            var clear = _ui.Bare(cross, Loc.T("清空搜索", "Clear search"), () =>
            {
                if (box.Text.Length == 0) { CloseSearch(); return; }
                box.Clear();
                _desktop.BeginTextInput(box);
            }, (over, _) => crossPath.Stroke = _ui.Brush(over ? _ui.Primary : _ui.Tertiary));
            clear.Width = clear.Height = 20;
            clear.Focusable = false;
            clear.HorizontalAlignment = HorizontalAlignment.Right;
            clear.VerticalAlignment = VerticalAlignment.Center;
            clear.Margin = new Thickness(0, 0, 4, 0);
            AutomationProperties.SetAutomationId(clear, "notices.search.clear");
            host.Children.Add(clear);
            box.TextChanged += (_, _) =>
            {
                hint.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                if (!_searching || _query == box.Text) return;
                _query = box.Text;
                QueueSearchList();
            };
            box.PreviewKeyDown += (_, args) =>
            {
                if (args.Key == Key.Escape && _searching)
                {
                    args.Handled = true;
                    CloseSearch();
                    return;
                }
                if (args.Key != Key.Enter) return;
                args.Handled = true;
                if (_searchQueued) { _searchQueued = false; ChangeSearchList(); }
                if (_list.Items.OfType<NoticeListItem>().FirstOrDefault() is { } first)
                {
                    _picked = first.Notice.Id;
                    Refresh();
                }
            };
            host.PreviewMouseLeftButtonDown += (_, _) => { if (_searchClosing) OpenSearch(); };
            host.SizeChanged += (_, _) => ClipFilter();
            toolbar.Children.Add(host);
            _search = box;
            _searchHint = hint;
            _searchClear = clear;
            return _searchHost = host;
        }

        private void OpenSearch()
        {
            if (_searching) return;
            _searchMotion++;
            _searching = true;
            _searchClosing = false;
            _query = "";
            PaintToolbar(opening: true);
            if (_search is not { } box) return;
            box.Clear();
            _desktop.BeginTextInput(box);
        }

        private void CloseSearch()
        {
            if (!_searching) return;
            bool queried = !string.IsNullOrWhiteSpace(_query);
            _searching = false;
            _query = "";
            _searchQueued = false;
            _search?.Clear();
            _desktop.EndTextInput(this);
            int generation = ++_searchMotion;
            _searchClosing = false;
            if (_searchHost is { Visibility: Visibility.Visible } host && SearchAnimates && host.ActualWidth > NoticeToolbarFit.SearchButton + .5)
            {
                _searchClosing = true;
                _searchClear!.Visibility = Visibility.Hidden;
                GlideSearch(host, NoticeToolbarFit.SearchButton, SearchShrink, true, () =>
                {
                    if (!_searchClosing || generation != _searchMotion) return;
                    _searchClosing = false;
                    PaintToolbar();
                });
            }
            PaintToolbar();
            if (queried) ChangeSearchList();
        }

        private void ResetSearch()
        {
            bool typing = _search?.IsKeyboardFocusWithin == true;
            _searchMotion++;
            _searching = _searchClosing = _searchQueued = false;
            _query = "";
            _search?.Clear();
            if (_searchHost is { } host)
            {
                host.BeginAnimation(WidthProperty, null);
                host.Visibility = Visibility.Collapsed;
            }
            if (typing) _desktop.EndTextInput(this);
        }

        private void WatchSearchWindow()
        {
            _searchWindow = Window.GetWindow(this);
            if (_searchWindow is { } window) window.Deactivated += SearchDeactivated;
        }

        private void UnwatchSearchWindow()
        {
            if (_searchWindow is { } window) window.Deactivated -= SearchDeactivated;
            _searchWindow = null;
        }

        private void SearchDeactivated(object? sender, EventArgs e)
        {
            if (_searching && string.IsNullOrWhiteSpace(_query)) CloseSearch();
        }

        private void SearchPressed(object? source)
        {
            if (!_searching || _searchHost is not { } host || _search is not { } box) return;
            if (source is Visual visual && (ReferenceEquals(host, visual) || host.IsAncestorOf(visual))) return;
            if (string.IsNullOrWhiteSpace(box.Text)) { CloseSearch(); return; }
            if (box.IsKeyboardFocusWithin && _request.KeyboardHeld?.Invoke(this) != true) _desktop.EndTextInput(this);
        }

        private void QueueSearchList()
        {
            if (_searchQueued) return;
            _searchQueued = true;
            Dispatcher.BeginInvoke(() =>
            {
                if (!_searchQueued) return;
                _searchQueued = false;
                if (IsLoaded) ChangeSearchList();
            }, DispatcherPriority.Background);
        }

        private void ChangeSearchList()
        {
            if (_updating || _focusNoticeId is not { } id) return;
            var sessions = PageSessions();
            var focus = Inbox.Find(id) ?? (sessions.TryGetValue(id, out var session) ? SessionNotice(session) : null);
            if (focus is null) { Refresh(); return; }
            if (_turnsOf is not null)
            {
                _turnsOf = null;
                _turnShown = 0;
                _sessionLayoutRevision++;
                Refresh();
                return;
            }
            _updating = true;
            try
            {
                var scroll = FindScroll(_list);
                scroll?.ScrollToTop();
                BuildList(Inbox.Notices, focus, DateTimeOffset.UtcNow, Settings, sessions);
            }
            finally { _updating = false; }
        }

        private static ScrollViewer? FindScroll(DependencyObject root)
        {
            if (root is ScrollViewer scroll) return scroll;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
                if (FindScroll(VisualTreeHelper.GetChild(root, i)) is { } found) return found;
            return null;
        }

        private void ClipFilter()
        {
            if (_sourceFilter is not { } filter) return;
            if (!_searching && !_searchClosing || _searchHost is not { Visibility: Visibility.Visible } host)
            { filter.Clip = null; return; }
            double covered = host.ActualWidth - NoticeToolbarFit.SearchButton - NoticeToolbarFit.FilterGap + BoxFilterGap;
            filter.Clip = new RectangleGeometry(new Rect(0, 0, Math.Clamp(filter.ActualWidth - Math.Max(0, covered), 0, filter.ActualWidth),
                Math.Max(1, filter.ActualHeight)));
        }

        private bool SearchAnimates => _desktop.Presentation.Animates(Settings) && (_request.PageInputEnabled?.Invoke(this) ?? true);

        private static void GlideSearch(Grid host, double to, int duration, bool animate, Action? complete = null)
        {
            double from = host.Width;
            host.BeginAnimation(WidthProperty, null);
            host.Width = to;
            if (!animate || !double.IsFinite(from) || Math.Abs(from - to) <= .01) { complete?.Invoke(); return; }
            var animation = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(duration)) { EasingFunction = SearchEase, FillBehavior = FillBehavior.Stop };
            if (complete is not null) animation.Completed += (_, _) => complete();
            host.BeginAnimation(WidthProperty, animation);
        }

        private static IEasingFunction FreezeEase()
        {
            var ease = new SearchFollowEase { EasingMode = EasingMode.EaseIn };
            ease.Freeze();
            return ease;
        }

        private sealed class SearchFollowEase : EasingFunctionBase
        {
            protected override Freezable CreateInstanceCore() => new SearchFollowEase();
            protected override double EaseInCore(double normalizedTime) => Curves.Follow(normalizedTime);
        }

        private double PreviewRoom()
        {
            double total = _width - Margin.Left / _request.Scale - Margin.Right / _request.Scale;
            double list = Math.Max(ListMinimum, Math.Min(total - FocusMinimum, total * 308 / 760));
            return list - 1 - 14 + 8 - 16 - 34 - 8;
        }

        private void MarkMatches(TextBlock target, string text, IReadOnlyList<TextMark> marks)
        {
            if (marks.Count == 0) { target.Inlines.Add(new Run(text)); return; }
            if (_markFill is not { } cached || cached.Generation != _ui.Generation)
                _markFill = (_ui.Generation, _ui.Brush(NoticeSearch.MarkFill(_ui.Current).ToString()));
            var fill = _markFill.Value.Fill;
            int at = 0;
            foreach (var mark in marks)
            {
                if (mark.Start < at || mark.Start + mark.Length > text.Length) continue;
                if (mark.Start > at) target.Inlines.Add(new Run(text[at..mark.Start]));
                target.Inlines.Add(new Run(text.Substring(mark.Start, mark.Length)) { Background = fill, Foreground = _ui.Brush(_ui.Primary) });
                at = mark.Start + mark.Length;
            }
            if (at < text.Length) target.Inlines.Add(new Run(text[at..]));
        }
    }
}
