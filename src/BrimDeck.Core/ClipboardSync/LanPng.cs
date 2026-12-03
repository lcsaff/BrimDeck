namespace BrimDeck.Core.ClipboardSync;

public sealed record LanPng(byte[] Bytes, int Width, int Height)
{
    public const int MaxBytes = 8 * 1024 * 1024;
    public const int MaxSide = 8192;
    public const int MaxPixels = 16_777_216;
}
