using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using BrimDeck.Core;
using BrimDeck.Core.Notices;
using BrimDeck.Protocol;
using BrimDeck.DesktopContracts;

namespace BrimDeck.Notices;

// The questions of one notice and what the user picked and typed for each.
internal sealed class NoticeQuestionForm : StackPanel
{
    private readonly IPanelControls _ui;
    private readonly List<Item> _items = [];
    private readonly Button _submit;
    private readonly Border _submitFace;
    private readonly Action<List<NoticeAnswer>> _submitted;

    private sealed class Item(NoticeQuestion question)
    {
        public NoticeQuestion Question { get; } = question;
        public HashSet<string> Picked { get; } = new(StringComparer.Ordinal);
        public List<(string Key, Border Row, Border Mark)> Options { get; } = [];
        public TextBox? Typed { get; set; }
        public bool Answered => Picked.Count > 0 || Typed is { Text.Length: > 0 } box && box.Text.Trim().Length > 0;
    }

    public NoticeQuestionForm(Notice notice, IPanelControls ui, Action<List<NoticeAnswer>> submitted)
    {
        _ui = ui;
        _submitted = submitted;
        foreach (var question in notice.Questions)
        {
            var item = new Item(question);
            _items.Add(item);
            if (Children.Count > 0) Children.Add(new Border { Height = 1, Background = _ui.Brush(_ui.Hairline), Margin = new Thickness(0, 10, 0, 10) });
            if (question.Header is { Length: > 0 } header && notice.Questions.Count > 1)
                Children.Add(_ui.Words(header, 11, 16, _ui.Tertiary, FontWeights.SemiBold));
            Children.Add(new TextBlock { Text = question.Question, FontFamily = _ui.PanelFont, FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = _ui.Brush(_ui.Primary), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 6) });
            if (question.MultiSelect == true) Children.Add(_ui.Words(Loc.T("可多选", "Pick any"), 11, 16, _ui.Tertiary));
            foreach (var option in question.Options ?? []) Children.Add(OptionRow(item, option));
            if (question.AllowOther == true) Children.Add(OtherBox(item, question.Options is { Count: > 0 }));
        }
        _submitFace = new Border { CornerRadius = new CornerRadius(_ui.Corner(16)), Background = _ui.Brush(_ui.Primary), Padding = new Thickness(18, 0, 18, 0), Height = 32 };
        var label = InkCentered(Loc.T("提交", "Submit"), 12.5, 32, _ui.Primary, FontWeights.SemiBold);
        label.Foreground = _ui.Brush(_ui.Hex("surface"));
        _submitFace.Child = label;
        _submit = new Button
        {
            Content = _submitFace, Cursor = Cursors.Hand, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 4),
            FocusVisualStyle = (Style)Application.Current.FindResource("PanelPillKeyboardFocus"), Template = new ControlTemplate(typeof(Button)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) }
        };
        AutomationProperties.SetName(_submit, Loc.T("提交回答", "Submit the answers"));
        _submit.Click += (_, _) => Submit();
        Children.Add(_submit);
        Update();
    }

    private TextBlock InkCentered(string text,double size,double height,string color,FontWeight weight)
    { var block=_ui.Words(text,size,height,color,weight);block.TextAlignment=TextAlignment.Center;return block; }

    // An option: a round mark (a square one for several picks), its label and its description under it.
    private Border OptionRow(Item item, NoticeOption option)
    {
        bool multi = item.Question.MultiSelect == true;
        var mark = new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(multi ? 3 : 7), BorderThickness = new Thickness(1.5), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 10, 0) };
        var words = new StackPanel();
        words.Children.Add(new TextBlock { Text = option.Label, FontFamily = _ui.PanelFont, FontSize = 13, Foreground = _ui.Brush(_ui.Primary), TextWrapping = TextWrapping.Wrap });
        if (option.Description is { Length: > 0 } description)
            words.Children.Add(new TextBlock { Text = description, FontFamily = _ui.PanelFont, FontSize = 11.5, Foreground = _ui.Brush(_ui.Secondary), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 0) });
        var line = new DockPanel();
        DockPanel.SetDock(mark, Dock.Left); line.Children.Add(mark); line.Children.Add(words);
        var row = new Border { Child = line, Padding = new Thickness(10, 7, 10, 7), CornerRadius = new CornerRadius(_ui.Corner(10)), Background = Brushes.Transparent, Cursor = Cursors.Hand, Margin = new Thickness(0, 0, 0, 2) };
        item.Options.Add((option.Key, row, mark));
        row.MouseEnter += (_, _) => Paint(item);
        row.MouseLeave += (_, _) => Paint(item);
        row.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            if (multi) { if (!item.Picked.Remove(option.Key)) item.Picked.Add(option.Key); }
            else
            {
                bool again = item.Picked.Contains(option.Key);
                item.Picked.Clear();
                if (!again) item.Picked.Add(option.Key);
                // One answer to a single-choice question: an option picked takes the place of words typed.
                if (item.Typed is { } typed) typed.Text = "";
            }
            Update();
        };
        AutomationProperties.SetName(row, option.Label + (option.Description is { Length: > 0 } d ? "，" + d : ""));
        return row;
    }

    // The box for words of the user's own, with a hint while it is empty. Enter submits once every question is answered.
    private FrameworkElement OtherBox(Item item, bool besideOptions)
    {
        var box = NoticeTextField.Box(_ui, 12.5);
        box.AcceptsReturn = false; box.TextWrapping = TextWrapping.Wrap; box.MinHeight = 32; box.Padding = new Thickness(9, 6, 9, 6);
        box.Background = _ui.Brush(_ui.Fill);
        item.Typed = box;
        string hint = besideOptions ? Loc.T("其他：输入你的回答", "Other: type your answer") : Loc.T("输入你的回答", "Type your answer");
        AutomationProperties.SetName(box, hint);
        var shown = NoticeTextField.Hint(box, hint, _ui);
        box.TextChanged += (_, _) =>
        {
            shown.Visibility = box.Text.Length > 0 ? Visibility.Collapsed : Visibility.Visible;
            // Words typed for a single-choice question are its answer in place of an option.
            if (box.Text.Trim().Length > 0 && item.Question.MultiSelect != true) item.Picked.Clear();
            Update();
        };
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; if (_items.All(i => i.Answered)) Submit(); } };
        var holder = new Grid { Margin = new Thickness(0, 6, 0, 0) };
        holder.Children.Add(box); holder.Children.Add(shown);
        return holder;
    }

    private void Paint(Item item)
    {
        foreach (var (key, row, mark) in item.Options)
        {
            bool on = item.Picked.Contains(key);
            mark.BorderBrush = _ui.Brush(on ? _ui.Hex("accent") : _ui.Tertiary);
            mark.Background = on ? _ui.Brush(_ui.Hex("accent")) : Brushes.Transparent;
            row.Background = _ui.Brush(on ? _ui.FillSelected : row.IsMouseOver ? _ui.Fill : "#00000000");
        }
    }

    private void Update()
    {
        foreach (var item in _items) Paint(item);
        bool ready = _items.All(i => i.Answered);
        _submit.IsEnabled = ready;
        _submitFace.Opacity = ready ? 1 : .4;
    }

    private void Submit()
    {
        if (!_items.All(i => i.Answered)) return;
        _submitted([.. _items.Select(item => new NoticeAnswer
        {
            Id = item.Question.Id, Keys = [.. item.Picked], Text = item.Typed is { } box && box.Text.Trim().Length > 0 ? box.Text.Trim() : null
        })]);
    }
}
