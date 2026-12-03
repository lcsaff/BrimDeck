using System.Windows.Threading;
using BrimDeck.Core;

namespace BrimDeck.Music;

public sealed partial class MusicPlugin
{
    private AppleMusicTransport? _appleTransport;
    private AppleMusicTransport.State? _appleState;
    private CancellationTokenSource? _appleLifetime;
    private DispatcherTimer? _appleRefresh;
    private Task? _appleRead;

    private bool AppleEnabled => _environment?.Settings().AppleMusicFullControl == true;

    private bool AppleControlsAvailable(Source source) => _appleState != null && AppleEnabled && MediaRouting.IsAppleMusic(source.App);

    private MediaTrack DisplayTrack(Source source)
    {
        var track = source.Track!;
        if (!AppleControlsAvailable(source) || _appleState is not { } controls) return track;
        return track with
        {
            CanShuffle = true, CanRepeat = true, CanSeek = track.CanSeek || track.HasTimeline && controls.CanSeek,
            Shuffle = controls.Shuffle, Repeat = controls.Repeat, SeparateModes = true
        };
    }

    private void UpdateAppleTransport()
    {
        if (_lifetime == null || !AppleEnabled || !_sources.Values.Any(s => MediaRouting.IsAppleMusic(s.App)))
        {
            if (StopAppleTransport()) Changed?.Invoke();
            return;
        }
        if (_appleTransport != null) return;
        _appleTransport = new();
        _appleLifetime = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _appleRefresh = new DispatcherTimer(DispatcherPriority.Background, _environment!.Dispatcher) { Interval = TimeSpan.FromSeconds(1) };
        _appleRefresh.Tick += AppleRefreshTick;
        _appleRefresh.Start();
        AppleRefreshTick(null, EventArgs.Empty);
    }

    private void AppleRefreshTick(object? sender, EventArgs args)
    {
        if (!AppleEnabled) { UpdateAppleTransport(); return; }
        if (_appleTransport is not { } transport || _appleLifetime is not { } lifetime || _appleRead?.IsCompleted == false) return;
        _appleRead = RefreshAppleAsync(transport, lifetime.Token);
        _context.Track(_appleRead);
    }

    private async Task RefreshAppleAsync(AppleMusicTransport transport, CancellationToken token)
    {
        AppleMusicTransport.State? next;
        try { next = await transport.ReadAsync(token); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
        catch (Exception) { next = null; }
        if (!token.IsCancellationRequested && next != _appleState)
        {
            _appleState = next;
            Changed?.Invoke();
        }
    }

    private async Task<bool> RunAppleCommand(Func<AppleMusicTransport, CancellationToken, Task<bool>> command)
    {
        if (_appleTransport is not { } transport || _appleLifetime is not { } lifetime) return false;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(3));
        var operation = command(transport, timeout.Token);
        _context.Track(operation);
        return await operation.WaitAsync(timeout.Token);
    }

    private bool StopAppleTransport()
    {
        if (_appleRefresh != null) { _appleRefresh.Stop(); _appleRefresh.Tick -= AppleRefreshTick; }
        _appleLifetime?.Cancel();
        _appleLifetime?.Dispose();
        _appleRefresh = null;
        _appleLifetime = null;
        _appleTransport = null;
        _appleRead = null;
        bool hadControls = _appleState != null;
        _appleState = null;
        return hadControls;
    }
}
