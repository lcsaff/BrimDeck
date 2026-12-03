using System.IO;
using BrimDeck.Core.Notices;

namespace BrimDeck.Native;

internal static class NoticePictures
{
    public static byte[]? ReadLocal(string path)
    {
        if (!NoticeIntake.IsLocalWindowsPath(path)) return null;
        try
        {
            if (new DriveInfo(path[..1]).DriveType is not (DriveType.Fixed or DriveType.Removable)) return null;
            string fullPath = Path.GetFullPath(path);
            string extension = Path.GetExtension(fullPath).ToLowerInvariant();
            if (extension is not ("" or ".png" or ".ico" or ".jpg" or ".jpeg" or ".bmp")) return null;
            for (string? part = fullPath; part is not null; part = Path.GetDirectoryName(part))
                if ((File.GetAttributes(part) & FileAttributes.ReparsePoint) != 0) return null;
            using var input = File.OpenRead(fullPath);
            if (input.Length is <= 0 or > 2_000_000) return null;
            var bytes = new byte[input.Length];
            input.ReadExactly(bytes);
            return extension.Length > 0 || IsPicture(bytes) ? bytes : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return null; }
    }

    private static bool IsPicture(byte[] bytes) => bytes is [0x89, (byte)'P', (byte)'N', (byte)'G', ..] or [0xFF, 0xD8, 0xFF, ..]
        or [(byte)'G', (byte)'I', (byte)'F', (byte)'8', ..] or [(byte)'B', (byte)'M', ..];
}
