using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using BrimDeck.DesktopContracts;
using ShelfPasteResult = BrimDeck.DesktopContracts.PasteResult;

namespace BrimDeck.Transfer;

internal sealed class ShelfPlatform(Dispatcher dispatcher, IPasteTarget input) : IShelfPlatform
{
    private readonly Dispatcher _dispatcher = dispatcher;
    private readonly HashSet<DispatcherTimer> _pending = [];
    private bool _disposed;

    public bool ReleaseFileIcons() => ShelfFiles.Rest();
    public bool Put(DataObject data)
    {
        try { Clipboard.SetDataObject(data, true); return true; }
        catch (ExternalException) { return false; }
    }
    public void Paste(nint typingTarget, Action<ShelfPasteResult> done)
    {
        var target = input.IsOther(input.Foreground) ? input.Foreground : typingTarget;
        // A click on a capturable panel can leave no window, or the panel itself, in front (WindowsHost.ForegroundForRules): the paste
        // goes to the window that was in front before.
        if (!input.IsOther(target)) target = input.PreviousForeground;
        if (!input.IsOther(target)) { done(ShelfPasteResult.Copied); return; }
        bool helped = input.HasMoreRights(target);
        void Tried(bool sent) => done(input.HasMoreRights(target) ? ShelfPasteResult.Elevated : sent ? ShelfPasteResult.Pasted : ShelfPasteResult.Copied);
        long started = Environment.TickCount64;
        bool asked = false;
        var wait = new DispatcherTimer(DispatcherPriority.Input, _dispatcher) { Interval = TimeSpan.FromMilliseconds(20) };
        _pending.Add(wait);
        void Stop() { wait.Stop(); _pending.Remove(wait); }
        wait.Tick += (_, _) =>
        {
            bool late = Environment.TickCount64 - started > 1000;
            if (input.Foreground != target)
            {
                if (!asked) { asked = true; input.Activate(target); }
                if (late) { Stop(); Tried(false); }
                return;
            }
            if (input.ModifiersDown) { if (late) { Stop(); Tried(false); } return; }
            Stop();
            if (helped) PasteThroughHelper(target, done);
            else Tried(input.SendPaste());
        };
        wait.Start();
    }

    private async void PasteThroughHelper(IntPtr target, Action<ShelfPasteResult> done)
    {
        bool pasted = await input.PasteElevatedAsync(target);
        if (!_disposed) _ = _dispatcher.BeginInvoke(() => { if (!_disposed) done(pasted ? ShelfPasteResult.Pasted : ShelfPasteResult.Elevated); });
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var timer in _pending) timer.Stop();
        _pending.Clear();
        input.Dispose();
    }
}
