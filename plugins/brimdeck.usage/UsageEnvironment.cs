using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.Core.Notices;

namespace BrimDeck.Usage;

public sealed record UsageEnvironment(string DataDirectory, Dispatcher Dispatcher, IProviderSecrets Secrets,
    Func<DeckSettings> Settings, Func<bool> AutoSync, Action<NoticeInput> PostNotice);
