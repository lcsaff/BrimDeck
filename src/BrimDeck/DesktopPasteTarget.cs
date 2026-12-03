using BrimDeck.DesktopContracts;
using BrimDeck.Native;

namespace BrimDeck;

internal sealed class DesktopPasteTarget : IPasteTarget
{
    private PasteHelper? _helper;
    public nint Foreground => PasteInput.Foreground;
    public nint PreviousForeground => WindowsHost.LastForeground;
    public bool IsOther(nint window) => PasteInput.IsOther(window);
    public bool HasMoreRights(nint window) => PasteInput.HasMoreRights(window);
    public bool Activate(nint window) => PasteInput.Activate(window);
    public bool ModifiersDown => PasteInput.ModifiersDown;
    public bool SendPaste() => PasteInput.SendPaste();
    public Task<bool> PasteElevatedAsync(nint window) => (_helper ??= new PasteHelper()).PasteAsync(window);
    public void Dispose() => _helper?.Dispose();
}
