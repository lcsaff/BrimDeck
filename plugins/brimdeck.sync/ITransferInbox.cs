using System.Windows;
using BrimDeck.Core.ClipboardSync;

namespace BrimDeck.Sync;

internal interface ITransferInbox
{
    Window Window { get; }
    bool Finished { get; }
    bool CanContinue(WeTypeFileInvite invite);
    bool Offer(WeTypeFileInvite invite);
    bool OfferLink(WeTypeRelayLink link, string sender);
}
