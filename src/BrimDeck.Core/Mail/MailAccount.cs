using BrimDeck.Core.Notices;

namespace BrimDeck.Core.Mail;

// A mailbox the user connected (DeckSettings.MailAccounts). What signs it in (the authorization code, or Microsoft's refresh
// token) is not here: it is kept encrypted for the Windows account in secrets.dat under Id.
public sealed class MailAccount
{
    public Guid Id { get; set; } = Guid.NewGuid();
    // A MailProviders id; an id this version does not know reads as the mailbox's own server (MailProviders.Custom).
    public string Provider { get; set; } = "";
    public string Address { get; set; } = "";
    // The IMAP server of a mailbox with its own server (MailProviders.Custom). The listed providers have theirs; for one with
    // several (MailProvider.OtherHosts), the one that let this mailbox in.
    public string Host { get; set; } = "";
    // The sign-in name where it is not the one the provider takes by rule (MailProviders.UserFor); empty follows the rule.
    public string UserName { get; set; } = "";
    public bool Enabled { get; set; } = true;
    // Changes whenever the saved code or sign-in is replaced, so that the mailbox is connected again with the new one.
    public Guid Secret { get; set; }

    public MailAccount Copy() => (MailAccount)MemberwiseClone();
}
