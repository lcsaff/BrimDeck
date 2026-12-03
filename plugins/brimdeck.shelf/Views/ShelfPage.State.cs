using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;
using BrimDeck.PluginContracts;

namespace BrimDeck.Transfer;

// A retained page may be replaced for a font, scale, theme or owned-option change. Only semantic
// values cross that boundary: controls, event handlers, mouse capture and popup windows never do.
internal sealed partial class ShelfPage : IDesktopViewState
{
    private bool _stateRetired, _restoringState;
    private long _fileClickUntil, _noticeUntil, _dropLeaveUntil, _prebuildUntil;
    private Guid _dragLease;
    private static readonly Dictionary<Guid, WeakReference<ShelfPage>> DragOwners = [];
    private ShelfPage? StateSuccessor => _dragLease != Guid.Empty && DragOwners.TryGetValue(_dragLease, out var owner)
        && owner.TryGetTarget(out var page) && !ReferenceEquals(page, this) && !page._stateRetired ? page : null;
    private ViewState? _resumeState;
    private sealed record TextState(string Text, int Start, int Length, double Vertical, double Horizontal, bool Focused)
    {
        internal static TextState? Of(TextBox? box) => box is null ? null : new(box.Text, box.SelectionStart,
            box.SelectionLength, box.VerticalOffset, box.HorizontalOffset, box.IsKeyboardFocusWithin);
        internal void Apply(TextBox box)
        {
            box.Text = Text; box.Select(Math.Min(Start, Text.Length), Math.Min(Length, Text.Length - Math.Min(Start, Text.Length)));
            box.ScrollToVerticalOffset(Vertical); box.ScrollToHorizontalOffset(Horizontal);
        }
    }
    private sealed record ViewState(IPluginContext Context, string? Profile, ShelfSide Front,
        string Query, bool Searching, (ShelfSide Side, Guid Id)? Detail, Guid? Edit,
        Guid[] Picked, Guid? ClipAnchor, Guid? PickAnchor, double ClipOffset, double FileOffset,
        TextState? Search, TextState? Editor, (Guid Id, string Text, long Until)? Flash,
        string? Notice, long NoticeUntil, Guid? PendingFile, long FileClickUntil,
        KeyValuePair<Guid, long>[] Moving, bool Dropping, bool DropOpened, long DropLeaveUntil,
        long PrebuildUntil, bool Stale, Guid DragLease);

    public object? CaptureViewState()
    {
        if (_stateRetired) return null;
        RememberShelfScroll();
        var state = new ViewState(_context, _request.ProfileId, _shelfFront, _shelfQuery, _shelfSearching,
            _shelfDetail, _shelfEdit, [.. _picked], _clipAnchor, _pickAnchor, _clipOffset, _fileOffset,
            TextState.Of(_searchBox), TextState.Of(_editBox), _flash,
            _shelfNotice is { Visibility: Visibility.Visible, Child: TextBlock text } ? text.Text : null,
            _shelfNoticeTimer?.IsEnabled == true ? _noticeUntil : 0,
            _fileClickWait?.IsEnabled == true ? _fileClickPending?.Id : null,
            _fileClickWait?.IsEnabled == true ? _fileClickUntil : 0, [.. _movingOut], _dropping, _dropOpened,
            _dropLeave?.IsEnabled == true ? _dropLeaveUntil : 0,
            _shelfPrebuild?.IsEnabled == true ? _prebuildUntil : 0, _shelfStale,
            _draggingOut ? _dragLease : Guid.Empty);
        _stateRetired = true;
        _viewRetirement.Dispose();
        _dropLeave?.Stop(); _movingTimer?.Stop(); _flashTimer?.Stop(); _fileClickWait?.Stop();
        _shareSettle?.Stop(); _shelfPrebuild?.Stop(); _shelfNoticeTimer?.Stop();
        CloseMenu();
        return state;
    }

    public void RestoreViewState(object? value)
    {
        if (_stateRetired || value is not ViewState state || !ReferenceEquals(state.Context, _context)
            || !StringComparer.Ordinal.Equals(state.Profile, _request.ProfileId)) return;
        _restoringState = true;
        try
        {
            _shelfFront = state.Front; _shelfQuery = state.Query; _shelfSearching = state.Searching;
            _shelfDetail = state.Detail; _shelfEdit = state.Edit;
            _picked.Clear(); _picked.UnionWith(state.Picked); _clipAnchor = state.ClipAnchor; _pickAnchor = state.PickAnchor;
            _clipOffset = state.ClipOffset; _fileOffset = state.FileOffset; _flash = state.Flash;
            _dropping = state.Dropping; _dropOpened = state.DropOpened; _shelfStale = state.Stale;
            _movingOut.Clear(); foreach (var pair in state.Moving) _movingOut[pair.Key] = pair.Value;
            if (state.Search is {} search) { _searchBox = NewSearchBox(); search.Apply(_searchBox); }
            if (state.Editor is {} editor) { _editBox = NewEditBox(); editor.Apply(_editBox); }
            if (state.DragLease != Guid.Empty && DragOwners.ContainsKey(state.DragLease))
            { _dragLease = state.DragLease; _draggingOut = true; DragOwners[_dragLease] = new(this); }
            _resumeState = state;
        }
        finally { _restoringState = false; }
        if (IsLoaded) { RenderShelf(); ResumeViewState(); }
    }

    private static TimeSpan Remaining(long deadline) => TimeSpan.FromMilliseconds(Math.Max(1, deadline - Environment.TickCount64));
    private void ResumeViewState()
    {
        if (_stateRetired || _resumeState is not {} state) return;
        _resumeState = null;
        if (state.Notice is {} notice && state.NoticeUntil > Environment.TickCount64)
        {
            ShowShelfNotice(notice); _noticeUntil = state.NoticeUntil;
            _shelfNoticeTimer!.Stop(); _shelfNoticeTimer.Interval = Remaining(_noticeUntil); _shelfNoticeTimer.Start();
        }
        if (state.PendingFile is {} id && ShelfData.Files.FirstOrDefault(file => file.Id == id) is {} pending)
        {
            WaitForSecondClick(pending); _fileClickUntil = state.FileClickUntil;
            _fileClickWait!.Stop(); _fileClickWait.Interval = Remaining(_fileClickUntil); _fileClickWait.Start();
        }
        if (_movingOut.Count > 0)
        {
            CheckMoved(null, EventArgs.Empty);
            if (_movingOut.Count > 0)
            {
                _movingTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromSeconds(1) };
                _movingTimer.Tick += CheckMoved; _movingTimer.Start();
            }
        }
        if (_flash is {} flash)
        {
            if (flash.Until <= Environment.TickCount64) FlashEnded(null, EventArgs.Empty);
            else
            {
                _flashTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = Remaining(flash.Until + 50) };
                _flashTimer.Tick += FlashEnded; _flashTimer.Start();
            }
        }
        if (state.DropLeaveUntil > 0 && _dropping) StartDropLeave(Remaining(state.DropLeaveUntil).TotalMilliseconds);
        if (state.PrebuildUntil > 0 && _shelfStale)
        {
            QueueShelfPrebuild();
            if (_shelfPrebuild is {} timer) { timer.Stop(); _prebuildUntil = state.PrebuildUntil; timer.Interval = Remaining(_prebuildUntil); timer.Start(); }
        }
        // Layout builds new controls and can clamp their offsets before they are measured. Apply once
        // more after loading; focus is restored only when the old editor actually held it.
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (_stateRetired || !IsLoaded) return;
            if (state.Search is {} search && _searchBox is {} searchBox) search.Apply(searchBox);
            if (state.Editor is {} editor && _editBox is {} editBox) editor.Apply(editBox);
            TextBox? focus = state.Editor?.Focused == true ? _editBox : state.Search?.Focused == true ? _searchBox : null;
            if (focus is not null) BeginTyping(focus);
        });
    }
}
