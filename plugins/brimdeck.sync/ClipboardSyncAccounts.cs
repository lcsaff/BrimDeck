using BrimDeck.Core;
using BrimDeck.Core.ClipboardSync;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Threading;

namespace BrimDeck.Sync;

internal sealed class ClipboardSyncAccounts
{
    public string DeviceName { get; set; } = "BrimDeck " + Environment.MachineName;
    public WeTypeIdentity WeType { get; set; } = new();
    public DoubaoIdentity? Doubao { get; set; }
    public LanClipboardPeer? Lan { get; set; }
    public string DoubaoDeviceId { get; set; } = (1_000_000_000_000_000L + RandomNumberGenerator.GetInt32(1_000_000_000) * 1_000_000L + RandomNumberGenerator.GetInt32(1_000_000)).ToString();
}
