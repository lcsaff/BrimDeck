using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using BrimDeck.Core;

namespace BrimDeck.Music;

// Apple Music publishes play, pause and skipping through Windows media sessions. Its window
// exposes the other controls through Windows UI Automation while the transport bar is available.
internal sealed class AppleMusicTransport
{
    internal sealed record State(bool Shuffle, MediaRepeat Repeat, bool CanSeek);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly AppleMusicRepeat _repeatNames = new();
    private AutomationElement? _bar, _shuffle, _repeat, _scrubber;
    private DateTimeOffset _retryAt;

    public Task<State?> ReadAsync(CancellationToken token) => RunAsync(() =>
    {
        bool shuffle = ((TogglePattern)_shuffle!.GetCurrentPattern(TogglePattern.Pattern)).Current.ToggleState == ToggleState.On;
        string glyph = TreeWalker.RawViewWalker.GetFirstChild(_repeat!)?.Current.Name ?? "";
        var repeat = _repeatNames.Observe(glyph, _repeat!.Current.Name) ?? MediaRepeat.None;
        bool canSeek = _scrubber?.TryGetCurrentPattern(RangeValuePattern.Pattern, out var pattern) == true &&
            pattern is RangeValuePattern range && !range.Current.IsReadOnly;
        return new State(shuffle, repeat, canSeek);
    }, token, false);

    public async Task<bool> SendAsync(MediaCommand command, CancellationToken token) => await RunAsync(() =>
    {
        if (command == MediaCommand.Shuffle) ((TogglePattern)_shuffle!.GetCurrentPattern(TogglePattern.Pattern)).Toggle();
        else ((InvokePattern)_repeat!.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
        return true;
    }, token, true);

    public Task<bool> SeekAsync(TimeSpan position, CancellationToken token) => RunAsync(() =>
    {
        if (_scrubber?.TryGetCurrentPattern(RangeValuePattern.Pattern, out var pattern) != true ||
            pattern is not RangeValuePattern range || range.Current.IsReadOnly) return false;
        range.SetValue(Math.Clamp(Math.Round(position.TotalSeconds), range.Current.Minimum, range.Current.Maximum));
        return true;
    }, token, true);

    private async Task<T?> RunAsync<T>(Func<T> operation, CancellationToken token, bool immediate)
    {
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            return await Task.Run(() =>
            {
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    token.ThrowIfCancellationRequested();
                    try
                    {
                        if (!Find(immediate)) return default;
                        token.ThrowIfCancellationRequested();
                        return operation();
                    }
                    catch (Exception error) when (error is ElementNotAvailableException or ElementNotEnabledException or InvalidOperationException or COMException)
                    {
                        _bar = _shuffle = _repeat = _scrubber = null;
                        _retryAt = default;
                    }
                }
                return default;
            }, token).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    private bool Find(bool immediate)
    {
        if (_bar == null)
        {
            var now = DateTimeOffset.UtcNow;
            if (!immediate && now < _retryAt) return false;
            _retryAt = now.AddSeconds(10);
            if (FindTransportBar() is not { } bar || ById(bar, "ShuffleButton") is not { } shuffle || ById(bar, "RepeatButton") is not { } repeat)
                return false;
            _bar = bar;
            _shuffle = shuffle;
            _repeat = repeat;
        }
        // The scrubber is absent before the app has loaded a song.
        _scrubber ??= ById(_bar, "LCDScrubber");
        return true;
    }

    private static AutomationElement? FindTransportBar()
    {
        var processes = Process.GetProcessesByName("AppleMusic");
        try
        {
            foreach (var process in processes)
            foreach (AutomationElement window in AutomationElement.RootElement.FindAll(TreeScope.Children,
                new PropertyCondition(AutomationElement.ProcessIdProperty, process.Id)))
                if (ById(window, "TransportBar") is { } bar) return bar;
            return null;
        }
        finally { foreach (var process in processes) process.Dispose(); }
    }

    private static AutomationElement? ById(AutomationElement root, string id) =>
        root.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, id));
}
