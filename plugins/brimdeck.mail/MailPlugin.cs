using BrimDeck.Core;
using BrimDeck.Core.Mail;
using BrimDeck.DesktopContracts;
using BrimDeck.PluginContracts;
using System.Text.Json.Nodes;

namespace BrimDeck.Mail;

public sealed partial class MailPlugin : IOfficialPlugin, IDesktopSettingsValidator, IPluginImportNotes, IDesktopBinding, IMailDesktop, IDesktopViewFactory, IDisposable
{
    void IDesktopSettingsValidator.Validate(BrimDeck.Core.DeckSettings settings)
    {
        settings.MailAccounts = [.. (settings.MailAccounts ?? []).OfType<BrimDeck.Core.Mail.MailAccount>()];
    }

    private MailCenter? _center;
    private MailEnvironment? _environment;
    private IPluginContext? _context;
    private Func<INoticesDesktop?>? _notices;
    private Func<IDesktopNoticeSettingsData?>? _noticeSettings;
    private bool? _settingsNoticesEnabled;

    public IMailConnections? Connections => _center;
    public IEnumerable<ImportNote> AfterImport(BackupPackage package, DeckSettings settings)
    {
        if (_environment is not { } environment) yield break;
        var mailboxes = settings.MailAccounts.Where(account => account.Enabled && !HasCredential(account.Id))
            .Select(account => account.Address).Distinct().ToList();
        bool HasCredential(Guid id)
        {
            try { return environment.ReadSecret(id).Length > 0; }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or FormatException or
                System.Text.Json.JsonException or System.Security.Cryptography.CryptographicException) { return false; }
        }
        if (mailboxes.Count > 0) yield return new(Loc.T("这些邮箱需要在“邮箱”中重新填写授权码或重新登录：", "Enter the code again, or sign in again, in Mailboxes for:"), mailboxes);
    }

    public void Attach(IDesktopPlatform desktop)
    {
        INoticesDesktop? Notices() => desktop.Provider<INoticesDesktop>();
        _notices = Notices; _noticeSettings = () => desktop.Provider<IDesktopNoticeSettingsData>();
        Bind(new(desktop.Dispatcher, () => desktop.Settings.MailAccounts, () => Notices()?.Enabled == true,
            input => Notices()?.Post(input), desktop.Credentials.Read, desktop.Credentials.Write, desktop.Log)
        {
            OpenUrl = desktop.Open,
            ForgetAccount = account =>
            {
                desktop.Credentials.Delete(account.Id);
                desktop.Settings.NoticeApps.RemoveAll(rule => rule.Key == account.AppKey);
            }
        });
    }

    void IDesktopBinding.Changed(DesktopChange change)
    {
        if (change == DesktopChange.Displays) return;
        _center?.ApplySettings();
        bool? enabled = _notices?.Invoke()?.Enabled;
        if (enabled == _settingsNoticesEnabled) return;
        _settingsNoticesEnabled = enabled;
        _context?.Publish("brimdeck.mail.settings", new JsonObject { ["noticesEnabled"] = enabled });
    }

    public void Activate(IPluginContext context)
    {
        _context = context;
        context.Register(new("brimdeck.mail.settings", ContributionKind.Settings, "邮箱", "Mailboxes"));
        context.Register(new("brimdeck.mail.background", ContributionKind.Background, "邮箱连接", "Mailbox connections"));
    }

    public IMailConnections Bind(MailEnvironment environment)
    {
        if (_center is null)
        {
            var saved = environment.Accounts;
            environment = environment with { Accounts = () => MailAccounts.Normalize(saved()) };
            _environment = environment;
            _center = new MailCenter(environment, _context ?? throw new InvalidOperationException("Activate the mail plugin before binding it."));
            _center.ApplySettings();
        }
        return _center;
    }

    public byte[]? ReadIcon(string name)
    {
        if (!BrimDeck.Core.Mail.MailProviders.Listed.Any(provider => name == "mail-" + provider.Id)) return null;
        using var stream = typeof(MailPlugin).Assembly.GetManifestResourceStream("BrimDeck.Mail." + name[5..] + ".png");
        if (stream is null) return null;
        using var content = new System.IO.MemoryStream();
        stream.CopyTo(content);
        return content.ToArray();
    }

    public void Dispose()
    {
        _center?.Dispose();
        _environment = null; _notices = null; _noticeSettings = null;
        _context = null;
    }
}
