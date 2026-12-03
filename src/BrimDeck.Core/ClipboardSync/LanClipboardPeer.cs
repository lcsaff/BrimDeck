namespace BrimDeck.Core.ClipboardSync;

public sealed record LanClipboardPeer(string Address, int Port, byte[] Fingerprint, byte[] Key, byte[]? HostCertificate)
{
    // Older pairing invitations contain secrets. The clipboard history must recognize them
    // even when the transport plugin is absent.
    public static bool ContainsInvitation(string text) => text.Contains("BD-LAN-1.", StringComparison.Ordinal);

    public bool IsHost => HostCertificate is not null;
    public string? DeviceName { get; init; }
}
