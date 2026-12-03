namespace BrimDeck.Core;

[Flags]
public enum PanelInteractionAction { None = 0, OpenPeek = 1, OpenPanel = 2, ClosePanel = 4, EndPeek = 8 }
public enum PanelOpenSource { Pointer, Click, Hotkey, Programmatic }

// Coordinates, popup ownership, resize grips and window rules are resolved by the desktop host.
// These are real screen-pointer samples, not WPF IsMouseOver or synthetic enter events.
public readonly record struct PanelPointerSample(bool InsideCompact = false, bool InsideOpen = false,
    bool OnPeekBridge = false, bool ResizeHold = false, bool PopupHold = false,
    bool WindowDrag = false, bool Covered = false, bool IgnorePointer = false, bool ExitGrace = false);

public readonly record struct PanelInteractionOptions(bool ClickToExpand = false, bool LineOpensPeek = false,
    int OpenDelay = 0, int CloseDelay = 0);

// Interaction extracted from MainWindow.TrackPointer/PointerChanged/CheckPointerExit, Peek and Hotkeys.
// All timestamps come from one monotonic clock. Actions commit this state before the host changes its visual tree.
// Explicit Open/Close requests bypass pointer holds; ordinary leave always uses the same rules, for every open source.
public sealed class PanelInteraction
{
    private bool _compactInside, _compactPressed, _dragHold, _outsidePressed;
    private long? _enteredAt, _leftAt;
    public bool Expanded { get; private set; }
    public bool PeekActive { get; private set; }
    public bool PeekResting { get; private set; }
    public bool HotkeyPinned { get; private set; }

    public PanelInteractionAction Sample(long now, PanelPointerSample pointer, PanelInteractionOptions options)
    {
        var action = PanelInteractionAction.None;
        if (!options.LineOpensPeek && (PeekActive || PeekResting))
        {
            if (PeekActive) action |= PanelInteractionAction.EndPeek;
            PeekActive = PeekResting = false;
        }
        if (pointer.IgnorePointer)
        {
            _enteredAt = _leftAt = null;
            _compactInside = _compactPressed = _outsidePressed = false;
            return action;
        }
        bool inside = !pointer.Covered && (pointer.InsideCompact || PeekActive && pointer.OnPeekBridge);
        if (pointer.ResizeHold || pointer.PopupHold)
        {
            // Popup ownership prevents exit, not a genuine first visit to a hotkey-opened panel.
            // Resize capture, like the original TrackPointer early return, ignores those samples.
            if (!pointer.ResizeHold && Expanded && !pointer.Covered && (pointer.InsideOpen || inside))
            {
                HotkeyPinned = false; _outsidePressed = false;
                _compactInside = inside;
            }
            // Releasing a hold must start from the new sample, not an expired deadline.
            if (!Expanded && !PeekActive) _compactInside = false;
            _enteredAt = _leftAt = null; _compactPressed = false;
            return action;
        }
        if (Expanded)
        {
            // Keep this current during expansion: closing under the cursor is not a fresh compact entry.
            _compactInside = inside;
            bool inPanel = !pointer.Covered && (pointer.InsideOpen || inside);
            if (inPanel)
            {
                HotkeyPinned = false;
                _outsidePressed = false; _leftAt = null;
                return action;
            }
            if (_outsidePressed) return action | Close();
            if (HotkeyPinned) { _leftAt = null; return action; }
            _leftAt ??= now;
            // Resize grip slack delays the close action while the normal leave clock
            // continues. Ending grace must not add another complete CloseDelay.
            if (Due(now, _leftAt.Value, options.CloseDelay) && !pointer.ExitGrace) return action | Close();
            return action;
        }
        if (PeekActive)
        {
            _compactInside = inside;
            if (inside) { _leftAt = null; return action; }
            _leftAt ??= now;
            if (Due(now, _leftAt.Value, options.CloseDelay)) return action | EndPeek();
            return action;
        }
        // Ending peek while still over the line must not immediately start it again.
        // Only a real geometric exit rearms it; another window covering it is not an exit.
        if (PeekResting)
        {
            _compactInside = inside;
            if (!pointer.InsideCompact && !pointer.OnPeekBridge) PeekResting = false;
            _enteredAt = null;
            return action;
        }
        // A window dragged into Snap at the screen edge, including its release there,
        // does not count as an entry. Leave the sensing area and enter again first.
        _dragHold = pointer.WindowDrag || _dragHold && (pointer.InsideCompact || pointer.OnPeekBridge);
        if (_dragHold)
        {
            _compactInside = inside; _enteredAt = null; _compactPressed = false;
            return action;
        }
        if (!inside)
        {
            _compactInside = false; _enteredAt = null;
            return action;
        }
        if (!_compactInside)
        {
            _compactInside = true;
            _enteredAt = options.ClickToExpand ? null : now;
        }
        if (options.ClickToExpand) { _enteredAt = null; return action; }
        if (_enteredAt is { } entry && Due(now, entry, options.OpenDelay))
            return action | (options.LineOpensPeek ? BeginPeek() : Open(PanelOpenSource.Pointer));
        return action;
    }

    // The host calls this only for a left-button press beginning on the collapsed sensing surface.
    public void PressCompact() => _compactPressed = !Expanded;
    public void CancelCompactPress() => _compactPressed = false;

    public PanelInteractionAction ReleaseCompact(long now, PanelPointerSample pointer, PanelInteractionOptions options)
    {
        bool pressed = _compactPressed;
        _compactPressed = false;
        if (!pressed || Expanded || pointer.IgnorePointer || pointer.Covered || pointer.ResizeHold || pointer.PopupHold ||
            pointer.WindowDrag || _dragHold || !(pointer.InsideCompact || PeekActive && pointer.OnPeekBridge)) return PanelInteractionAction.None;
        if (PeekActive) return Open(PanelOpenSource.Click);
        if (!options.ClickToExpand || PeekResting) return PanelInteractionAction.None;
        _compactInside = true;
        return options.LineOpensPeek ? BeginPeek() : Open(PanelOpenSource.Click);
    }

    public PanelInteractionAction Open(PanelOpenSource source)
    {
        if (Expanded) return PanelInteractionAction.None;
        Expanded = true;
        HotkeyPinned = source == PanelOpenSource.Hotkey;
        _enteredAt = _leftAt = null; _outsidePressed = _compactPressed = false;
        return PanelInteractionAction.OpenPanel;
    }

    public PanelInteractionAction Close()
    {
        var action = Expanded ? PanelInteractionAction.ClosePanel : PanelInteractionAction.None;
        Expanded = HotkeyPinned = false;
        _enteredAt = _leftAt = null; _outsidePressed = _compactPressed = false;
        if (PeekActive) action |= EndPeek();
        return action;
    }

    // Call only after excluding own windows, menus and the complete open-panel sensing area.
    // An external press bypasses leave delay, not an active drag/resize/popup hold.
    public PanelInteractionAction OutsidePress(PanelPointerSample pointer)
    {
        if (!Expanded || pointer.IgnorePointer || !pointer.Covered && (pointer.InsideOpen || pointer.InsideCompact || PeekActive && pointer.OnPeekBridge))
            return PanelInteractionAction.None;
        _outsidePressed = true;
        return pointer.ResizeHold || pointer.PopupHold ? PanelInteractionAction.None : Close();
    }

    public void Reset()
    {
        Expanded = PeekActive = PeekResting = HotkeyPinned = false;
        _compactInside = _compactPressed = _dragHold = _outsidePressed = false;
        _enteredAt = _leftAt = null;
    }

    private PanelInteractionAction BeginPeek()
    {
        if (PeekActive || PeekResting) return PanelInteractionAction.None;
        PeekActive = true;
        _enteredAt = _leftAt = null;
        return PanelInteractionAction.OpenPeek;
    }
    private PanelInteractionAction EndPeek()
    {
        if (!PeekActive) return PanelInteractionAction.None;
        PeekActive = false; PeekResting = true;
        _enteredAt = _leftAt = null;
        return PanelInteractionAction.EndPeek;
    }
    private static bool Due(long now, long started, int delay) => now >= started && now - started >= Math.Max(1, delay);
}
