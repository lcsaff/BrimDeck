using BrimDeck.Core;

// Baseline: dev6b1be (same interaction implementation as 30900738).
// MainWindow.xaml.cs: TrackPointer, PointerChanged, CheckPointerExit and Island_MouseLeftButtonDown/Up.
// MainWindow.Peek.cs: BeginPeek/EndPeek/PointerOnPeek; MainWindow.Hotkeys.cs: HotkeyPinned.
// MainWindow.OutsidePress.cs: OutsidePressed; Resize.cs: FinishResize and hold-release resampling.
// Tests assert those source invariants rather than RegisteredPanelWindow's former simplified event behavior.
internal static class PanelInteractionTests
{
    internal static void Run(Action<string, bool> check)
    {
        var hover = new PanelInteractionOptions(OpenDelay: 100, CloseDelay: 200);
        var inside = new PanelPointerSample(InsideCompact: true);
        var outside = new PanelPointerSample();
        var state = new PanelInteraction();
        check("Hover starts its delay on true entry", state.Sample(0, inside, hover) == PanelInteractionAction.None);
        state.Sample(80, inside, hover);
        check("Repeated inside samples do not restart hover delay", state.Sample(100, inside, hover) == PanelInteractionAction.OpenPanel);
        check("Hover opening commits expanded state", state.Expanded);
        state.Sample(110, new(InsideOpen: true), hover);
        state.Sample(120, outside, hover);
        check("Leaving waits the configured close delay", state.Sample(319, outside, hover) == PanelInteractionAction.None);
        check("Hover-opened panel closes on real exit", state.Sample(320, outside, hover) == PanelInteractionAction.ClosePanel);

        foreach (var source in new[] { PanelOpenSource.Click, PanelOpenSource.Programmatic })
        {
            state = new(); state.Open(source);
            state.Sample(0, new(InsideOpen: true), hover);
            state.Sample(10, outside, hover);
            check($"{source} opening uses the same leave rules", state.Sample(210, outside, hover) == PanelInteractionAction.ClosePanel);
        }
        state = new(); state.Open(PanelOpenSource.Hotkey);
        check("Hotkey remains pinned before any pointer entry", state.Sample(10000, outside, hover) == PanelInteractionAction.None && state.HotkeyPinned);
        state.Sample(10010, new(InsideCompact: true), hover);
        check("A true entry in compact sensing bridge releases hotkey pin", !state.HotkeyPinned);
        state.Sample(10020, outside, hover);
        check("Hotkey-opened panel closes after first visit and exit", state.Sample(10220, outside, hover) == PanelInteractionAction.ClosePanel);
        state = new(); state.Open(PanelOpenSource.Hotkey);
        state.Sample(0, new(InsideOpen: true, Covered: true), hover);
        check("An obscured panel is not a first hotkey visit", state.HotkeyPinned);

        var click = hover with { ClickToExpand = true };
        state = new(); state.Sample(0, inside, click);
        check("Click-only mode never hover-opens", state.Sample(500, inside, click) == PanelInteractionAction.None);
        check("Release from a press elsewhere does not open", state.ReleaseCompact(501, inside, click) == PanelInteractionAction.None);
        state.PressCompact();
        check("A click starting on compact opens", state.ReleaseCompact(502, inside, click) == PanelInteractionAction.OpenPanel);
        check("A consumed compact press cannot open again", state.ReleaseCompact(503, inside, click) == PanelInteractionAction.None);
        state = new(); state.PressCompact();
        check("A press released outside is cancelled", state.ReleaseCompact(0, outside, click) == PanelInteractionAction.None);
        state = new(); state.PressCompact();
        check("Normal hover mode does not invent click-only opening", state.ReleaseCompact(0, inside, hover) == PanelInteractionAction.None);

        var peek = hover with { LineOpensPeek = true };
        state = new(); state.Sample(0, inside, peek);
        check("Line hover opens peek before the panel", state.Sample(100, inside, peek) == PanelInteractionAction.OpenPeek && state.PeekActive && !state.Expanded);
        check("Peek never hover-opens its panel", state.Sample(1000, inside, peek) == PanelInteractionAction.None);
        state.Sample(1100, new(OnPeekBridge: true), peek);
        check("The line-to-peek bridge keeps peek open", state.Sample(1400, new(OnPeekBridge: true), peek) == PanelInteractionAction.None);
        state.PressCompact();
        check("Clicking active peek opens its panel in hover mode", state.ReleaseCompact(1500, new(OnPeekBridge: true), peek) == PanelInteractionAction.OpenPanel);
        check("Closing a peek panel returns to the indicator and rests", state.Close() == (PanelInteractionAction.ClosePanel | PanelInteractionAction.EndPeek) && state.PeekResting);
        state.Sample(1510, inside, peek);
        check("Resting indicator does not reopen under a stationary pointer", state.Sample(2000, inside, peek) == PanelInteractionAction.None);
        state.Sample(2010, outside, peek); state.Sample(2020, inside, peek);
        check("Real exit rearms the indicator", state.Sample(2120, inside, peek) == PanelInteractionAction.OpenPeek);
        state.Sample(2200, outside, peek);
        check("Leaving peek uses close delay", state.Sample(2400, outside, peek) == PanelInteractionAction.EndPeek);

        state = new(); state.Sample(0, inside with { WindowDrag = true }, hover);
        state.Sample(100, inside, hover);
        check("Window drag release on the island is not a fresh entry", state.Sample(500, inside, hover) == PanelInteractionAction.None);
        state.Sample(510, outside, hover); state.Sample(520, inside, hover);
        check("Leaving then reentering after a drag rearms hover", state.Sample(620, inside, hover) == PanelInteractionAction.OpenPanel);

        foreach (bool resize in new[] { false, true })
        {
            state = new(); state.Open(PanelOpenSource.Click);
            var held = new PanelPointerSample(PopupHold: !resize, ResizeHold: resize);
            state.Sample(0, held, hover); state.Sample(1000, held, hover);
            check($"{(resize ? "Resize" : "Popup")} hold prevents timeout", state.Expanded);
            check("Hold release resamples rather than firing an old deadline", state.Sample(1010, outside, hover) == PanelInteractionAction.None);
            check("Hold release outside starts normal leave delay", state.Sample(1210, outside, hover) == PanelInteractionAction.ClosePanel);
        }
        state = new(); state.Open(PanelOpenSource.Click);
        check("External press bypasses the ordinary leave delay", state.OutsidePress(outside) == PanelInteractionAction.ClosePanel);
        state = new(); state.Open(PanelOpenSource.Click);
        check("External press respects an active popup hold", state.OutsidePress(new(PopupHold: true)) == PanelInteractionAction.None && state.Expanded);
        check("Releasing an outside-press hold closes immediately", state.Sample(0, outside, hover) == PanelInteractionAction.ClosePanel);
        state = new(); state.Open(PanelOpenSource.Click); state.Sample(0, outside, hover);
        state.Sample(150, new(InsideOpen: true), hover);
        check("Fast pointer return cancels the previous close", state.Sample(500, new(InsideOpen: true), hover) == PanelInteractionAction.None && state.Expanded);
        state.Sample(510, outside, hover);
        check("A second exit gets its own complete delay", state.Sample(710, outside, hover) == PanelInteractionAction.ClosePanel);
        state = new(); state.Sample(0, inside, hover); state.Sample(90, inside with { IgnorePointer = true }, hover);
        check("Pass-through cancels pending hover", state.Sample(200, inside with { IgnorePointer = true }, hover) == PanelInteractionAction.None);
        state.Sample(210, inside, hover);
        check("Leaving pass-through starts a fresh hover delay", state.Sample(310, inside, hover) == PanelInteractionAction.OpenPanel);
        state = new(); state.Sample(0, inside, hover);
        state.Sample(50, inside with { ResizeHold = true }, hover);
        state.Sample(1000, inside with { ResizeHold = true }, hover);
        state.Sample(1010, inside, hover);
        check("Releasing resize over compact restarts a fresh hover delay", state.Sample(1110, inside, hover) == PanelInteractionAction.OpenPanel);
        state = new(); state.Open(PanelOpenSource.Hotkey);
        state.Sample(0, new(InsideOpen: true, PopupHold: true), hover);
        check("A genuine panel entry releases hotkey pin even while a popup holds it", !state.HotkeyPinned);
        state = new(); state.Sample(0, inside, hover); state.Sample(99, outside, hover); state.Sample(100, inside, hover);
        check("A compact exit cancels its pending open", state.Sample(199, inside, hover) == PanelInteractionAction.None);
        check("Reentry receives a complete open delay", state.Sample(200, inside, hover) == PanelInteractionAction.OpenPanel);
        state.Sample(210, inside, hover); state.Close();
        check("Closing beneath a stationary compact pointer does not reopen", state.Sample(1000, inside, hover) == PanelInteractionAction.None);
        state = new(); state.PressCompact();
        check("Click-only indicator first opens peek", state.ReleaseCompact(0, inside, click with { LineOpensPeek = true }) == PanelInteractionAction.OpenPeek);
        state.PressCompact();
        check("The second indicator click opens the full panel", state.ReleaseCompact(1, inside, click with { LineOpensPeek = true }) == PanelInteractionAction.OpenPanel);
        state.Close();
        state.Sample(2, inside with { Covered = true }, peek); state.Sample(3, inside, peek);
        check("Covering a resting indicator does not count as a real geometric exit", state.Sample(1000, inside, peek) == PanelInteractionAction.None && state.PeekResting);
        state = new(); state.PressCompact(); state.CancelCompactPress();
        check("Losing compact press ownership cancels its later release", state.ReleaseCompact(0, inside, click) == PanelInteractionAction.None);
        state = new(); state.Open(PanelOpenSource.Click); state.OutsidePress(new(PopupHold: true));
        state.Sample(0, new(InsideOpen: true, PopupHold: true), hover);
        check("Returning to the panel cancels an outside press pending behind a popup", state.Sample(1000, new(InsideOpen: true), hover) == PanelInteractionAction.None && state.Expanded);
        var grace = new PanelPointerSample(ExitGrace: true);
        state = new(); state.Open(PanelOpenSource.Click);
        state.Sample(0, new(InsideOpen: true), hover);
        state.Sample(100, grace, hover);
        check("Near-grip grace keeps an overdue exit open", state.Sample(300, grace, hover) == PanelInteractionAction.None && state.Expanded);
        check("Repeated grace samples preserve the original leave clock", state.Sample(1499, grace, hover) == PanelInteractionAction.None);
        check("Ending near-grip grace closes immediately after the original delay", state.Sample(1500, outside, hover) == PanelInteractionAction.ClosePanel);
        state = new(); state.Open(PanelOpenSource.Click); state.Sample(100, grace, hover);
        check("Grace ending before the close deadline does not close early", state.Sample(150, outside, hover) == PanelInteractionAction.None);
        check("A short grace preserves the remaining normal delay", state.Sample(300, outside, hover) == PanelInteractionAction.ClosePanel);
        state = new(); state.Open(PanelOpenSource.Click); state.Sample(0, grace, hover);
        check("An outside press bypasses exit grace", state.OutsidePress(grace) == PanelInteractionAction.ClosePanel);
        state = new(); state.Open(PanelOpenSource.Click);
        state.Sample(0, new(ResizeHold: true), hover);
        var linger = hover with { CloseDelay = 0 };
        state.Sample(100, grace, linger);
        check("Resize linger stays open through its full grace window", state.Sample(1299, grace, linger) == PanelInteractionAction.None);
        check("Resize linger ends without adding the user's close delay", state.Sample(1300, outside, linger) == PanelInteractionAction.ClosePanel);
        state = new(); state.Open(PanelOpenSource.Click); state.Sample(0, grace, hover);
        state.Sample(300, new(PopupHold: true, ExitGrace: true), hover);
        check("Popup hold still suspends the ordinary exit clock", state.Sample(1000, outside, hover) == PanelInteractionAction.None);
        check("Popup release still receives its normal close delay", state.Sample(1200, outside, hover) == PanelInteractionAction.ClosePanel);
        state = new(); state.Open(PanelOpenSource.Hotkey);
        check("Exit grace cannot release an unvisited hotkey pin", state.Sample(5000, grace, hover) == PanelInteractionAction.None && state.HotkeyPinned);
        state = new(); state.Open(PanelOpenSource.Click); state.Sample(0, grace, hover);
        state.Sample(300, new(InsideOpen: true, ExitGrace: true), hover); state.Sample(500, grace, hover);
        check("Real reentry cancels the overdue grace exit", state.Sample(699, outside, hover) == PanelInteractionAction.None);
        check("An exit after returning starts a new leave clock", state.Sample(700, outside, hover) == PanelInteractionAction.ClosePanel);
        state.Reset();
        check("Reset clears expansion, peek and pin", !state.Expanded && !state.PeekActive && !state.PeekResting && !state.HotkeyPinned);
    }
}
