using BrimDeck.Core.Notices;

namespace BrimDeck.Core.Mail;

public static class MailAccounts
{
    extension(MailAccount account)
    {
        // The source its notices come from, and the key of the user's rule for them ("提示等级").
        public string AppKey => NoticeKeys.Internal("mail:" + account.Id.ToString("N"));

        // Where it is reached and who signs in; null when it names no server (a mailbox with its own server and none given).
        public MailEndpoint? Endpoint()
        {
            var provider = MailProviders.Find(account.Provider);
            string host = provider.Id == MailProviders.Custom ? account.Host.Trim()
                : MailProviders.HostsFor(provider, account.Address) is var hosts && hosts.Contains(account.Host.Trim()) ? account.Host.Trim() : hosts[0];
            string user = account.UserName.Trim().Length > 0 ? account.UserName.Trim() : MailProviders.UserFor(provider, account.Address);
            return host.Length == 0 || user.Length == 0 ? null : new MailEndpoint(host, MailProviders.Port, user);
        }

        // What decides the connection: with another, the mailbox is connected anew.
        public string Signature => $"{account.Provider}|{account.Address}|{account.Host}|{account.UserName}|{account.Secret:N}";
    }

    public static List<MailAccount> Normalize(IEnumerable<MailAccount?>? accounts)
    {
        var kept = new List<MailAccount>();
        foreach (var saved in accounts ?? [])
        {
            if (saved is null) continue;
            var account = saved.Copy();
            account.Provider = MailProviders.Find(account.Provider).Id;
            account.Address = Clean(account.Address, 254); account.Host = MailProviders.Host(account.Host) ?? ""; account.UserName = Clean(account.UserName, 254);
            if (account.Id == Guid.Empty || account.Address.Length == 0 || kept.Any(other => other.Id == account.Id)) continue;
            kept.Add(account);
        }
        return kept;
    }

    private static string Clean(string? text, int max)
    {
        string clean = new([.. (text ?? "").Trim().Where(c => !char.IsControl(c))]);
        return clean.Length > max ? clean[..max] : clean;
    }
}

// A new message as a notice: who it is from as the title, the subject and the start of the text as the body. Messages from one
// sender merge into one conversation on the notices page, as a chat's do. Verification codes are found in it as in any notice.
// It comes under the service's name and icon; a mailbox with its own server under its domain and BrimDeck's envelope.
public static class MailNotices
{
    // Mail older than this when BrimDeck learns of it (the PC slept, the network was away) is listed unread but not shown as arriving.
    public static readonly TimeSpan Late = TimeSpan.FromMinutes(10);

    public static NoticeInput Notice(MailAccount account, MailMessage message, DateTimeOffset now)
    {
        var provider = MailProviders.Find(account.Provider);
        string from = message.FromName.Length > 0 ? message.FromName : message.FromAddress.Length > 0 ? message.FromAddress : Loc.T("未知发件人", "Unknown sender");
        string subject = message.Subject.Length > 0 ? message.Subject : Loc.T("（无主题）", "(No subject)");
        return new()
        {
            Origin = NoticeOrigin.Internal, AppKey = account.AppKey, AppName = MailProviders.SourceName(provider, account.Address), Context = account.Address,
            IconRef = MailProviders.IconRef(provider),
            InstanceKey = $"mail:{account.Id:N}:{message.UidValidity}:{message.Uid}",
            Title = from, Body = message.Preview.Length > 0 ? subject + "\n" + message.Preview : subject,
            CreatedAt = message.Date, Timing = new NoticeTiming { Kind = NoticeTimeKind.Mail },
            Missed = now - message.Date > Late,
            Actions = provider.WebMail.Length > 0 ? [new NoticeAction("open-mail", Loc.T("打开邮箱", "Open mailbox"), NoticeActionKind.Open, provider.WebMail)] : []
        };
    }
}
