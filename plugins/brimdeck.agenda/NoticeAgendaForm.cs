using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using BrimDeck.Core;
using BrimDeck.Core.Agenda;
using BrimDeck.Core.Notices;

namespace BrimDeck;

internal sealed class NoticeAgendaForm : StackPanel
{
    private readonly PanelLook _look;
    private readonly Border _eventSwitch, _todoSwitch;
    private readonly StackPanel _todoForm;
    private readonly AgendaEventForm _event;
    private readonly AgendaTextField _words;
    private readonly AgendaDateField _day;
    private readonly Button _todoSubmit;
    private bool _todo;
    // The choice the switch was last drawn for: drawn for the other, its fill glides from it.
    private bool? _switchDrawn;
    public event Action? Submitted, Cancelled;

    public NoticeAgendaForm(PanelLook look, Action<TextBox> keyboard, bool existing, bool todo)
    {
        _look = look; _todo = todo;
        _eventSwitch = Holder(); _todoSwitch = Holder();

        _event = new AgendaEventForm(look, keyboard, existing ? Loc.T("保存", "Save") : Loc.T("加入日程", "Add event"), showStartDay: true, compact: true) { Lead = _eventSwitch };
        _event.Submitted += Submit;
        _event.Cancelled += () => Cancelled?.Invoke();
        Children.Add(_event);

        _words = AgendaFields.Text(look, keyboard, Loc.T("待办内容", "To-do"));
        _day = AgendaFields.Date(look, Loc.T("日期", "Date"));
        _day.VerticalAlignment = VerticalAlignment.Center;
        var cancel = AgendaDraw.Pill(look, Loc.T("取消", "Cancel"), () => Cancelled?.Invoke());
        cancel.Margin = new Thickness(0, 0, 6, 0);
        _todoSubmit = AgendaDraw.Pill(look, existing ? Loc.T("保存", "Save") : Loc.T("加入待办", "Add to-do"), Submit);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Children = { cancel, _todoSubmit } };
        var foot = new AgendaSplitRow { Margin = new Thickness(0, 6, 0, 0), Children = { _day, buttons } };
        _todoForm = new StackPanel { Children = { new AgendaLeadRow { Children = { _todoSwitch, _words } }, foot } };
        Children.Add(_todoForm);

        _words.Changed += CheckTodo;
        _words.Box.PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Submit(); } };
        Kind(todo);
    }

    public Func<DateOnly> Today { set { _event.Today = value; _day.Today = value; } }

    public bool PopupOpen => _event.PopupOpen || _day.Popup.IsOpen;
    public void ClosePopups() { _event.ClosePopups(); _day.Popup.Close(); }

    // The values to start from: the words (an event's title, a to-do's text), the times of an event and how it repeats, the day of a
    // to-do.
    public void Fill(string text, DateTime start, DateTime end, bool allDay, DateOnly day, AgendaRepeat repeat, int? remind)
    {
        _event.Fill(text, start, end, allDay, repeat, remind);
        _words.Text = text;
        _day.Date = day;
        CheckTodo();
    }

    // What the form describes: a to-do (its words and day) or an event (its times, how it repeats and its reminder); null while it
    // is neither.
    public (bool Todo, string Text, DateOnly Day, DateTime Start, DateTime End, bool AllDay, AgendaRepeat Repeat, int? Remind)? Value
    {
        get
        {
            if (_todo)
            {
                string words = _words.Text.Trim();
                return words.Length == 0 ? null : (true, words, _day.Date, default, default, false, AgendaRepeat.None, null);
            }
            if (_event.Value is not { } item || !_event.Remind.Valid) return null;
            return (false, item.Title, DateOnly.FromDateTime(item.Start), item.Start, item.End, item.AllDay, _event.Repeat.Repeat, _event.Remind.Remind);
        }
    }

    // The words take the keyboard with their text selected.
    public void FocusText(Action<Control> begin)
    {
        if (!_todo) { _event.FocusTitle(begin); return; }
        begin(_words.Box);
        _words.Box.Dispatcher.BeginInvoke(() => _words.Box.SelectAll(), System.Windows.Threading.DispatcherPriority.Input);
    }

    // Switches between a to-do and an event; the words and the day go along, an event keeping the number of days it runs over.
    private void Kind(bool todo)
    {
        if (todo != _todo)
        {
            if (todo) { _words.Text = _event.Title.Text; _day.Date = _event.StartDay.Date; }
            else
            {
                _event.Title.Text = _words.Text;
                _event.StartDay.Date = _day.Date;
            }
        }
        _todo = todo;
        _event.Visibility = todo ? Visibility.Collapsed : Visibility.Visible;
        _todoForm.Visibility = todo ? Visibility.Visible : Visibility.Collapsed;
        var group = Switch(todo);
        (todo ? _todoSwitch : _eventSwitch).Child = group;
        (todo ? _eventSwitch : _todoSwitch).Child = null;
        CheckTodo();
    }

    // Where the switch goes: before the title or before the to-do's words, whichever is shown.
    private static Border Holder() => new() { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };

    // "待办"/"日程": the panel's segmented switch (AgendaDraw.Segments), as the notices list's "全部"/"未读" and the planner page. One
    // fill on the track marks the chosen half and glides to the other on a choice; the other half takes no fill under the pointer,
    // only its words brighten. Its words are centred by their letters as drawn.
    private Border Switch(bool todo)
    {
        string[] names = [Loc.T("待办", "To-do"), Loc.T("日程", "Event")];
        var segments = new List<Button>();
        for (int i = 0; i < names.Length; i++)
        {
            bool toTodo = i == 0, on = toTodo == todo;
            var words = AgendaDraw.Label(names[i], 11, on ? _look.Primary : _look.Secondary);
            var button = AgendaDraw.Segment(_look, words, names[i], on, () => Kind(toTodo), bright => words.Text.Foreground = UI.Brush(bright ? _look.Primary : _look.Secondary),
                SwitchHeight, new Thickness(9, 0, 9, 0));
            AgendaDraw.Fit(button, words, SwitchHeight, names);
            if (on) AutomationProperties.SetItemStatus(button, Loc.T("已选中", "Selected"));
            segments.Add(button);
        }
        int? from = _switchDrawn is { } drawn && drawn != todo ? (drawn ? 0 : 1) : null;
        _switchDrawn = todo;
        return AgendaDraw.Segments(_look, segments, todo ? 0 : 1, from, Soft.At(this));
    }
    private const double SwitchHeight = 18;

    private void CheckTodo() => _todoSubmit.IsEnabled = _words.Text.Trim().Length > 0;

    private void Submit() { if (Value is not null) Submitted?.Invoke(); }
}
