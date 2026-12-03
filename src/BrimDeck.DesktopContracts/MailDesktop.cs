using BrimDeck.Core.Mail;
using BrimDeck.Core.Notices;
using System.Windows.Threading;

namespace BrimDeck.DesktopContracts;

public sealed record MailEnvironment(Dispatcher Dispatcher, Func<IReadOnlyList<MailAccount>> Accounts,
    Func<bool> CanNotify, Action<NoticeInput> Post, Func<Guid, string> ReadSecret,
    Action<Guid, string> WriteSecret, Action<Exception> Log)
{
    public Func<string, bool>? OpenUrl { get; init; }
    public Action<MailAccount>? ForgetAccount { get; init; }
}

public interface IMailDesktop
{
    IMailConnections? Connections { get; }
    IMailConnections Bind(MailEnvironment environment);
    byte[]? ReadIcon(string name);
}

public interface IMailConnections
{
    event Action? Changed;
    bool CanNotify { get; }
    MailStatus? Status(Guid id);
    void ApplySettings();
    void Retry(Guid id);
    Task<MicrosoftTokens?> SignInMicrosoftAsync(string? address, Func<string, bool> open, CancellationToken stop);
}
