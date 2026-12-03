using BrimDeck.DesktopContracts;
using BrimDeck.Native;
using BrimDeck.Protocol;

namespace BrimDeck;

public partial class App
{
    private readonly SharedNoticePipe _noticePipe;
    internal bool NoticePipeListening => _noticePipe.Listening;
    internal string? NoticePipeError => _noticePipe.Error;
    internal void DisposeNoticePipe() => _noticePipe.Dispose();

}
