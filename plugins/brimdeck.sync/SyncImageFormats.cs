using System.IO;
using System.Windows.Media.Imaging;

namespace BrimDeck.Sync;

internal static class SyncImageFormats
{
    public static BitmapSource DecodeRemoteImage(BrimDeck.Core.ClipboardSync.LanPng png)
    {
        using var bytes = new MemoryStream(png.Bytes, writable: false);
        var frame = BitmapFrame.Create(bytes, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        if (frame.PixelWidth != png.Width || frame.PixelHeight != png.Height)
            throw new InvalidDataException("PNG dimensions do not match the frame.");
        frame.Freeze();
        return frame;
    }

    // What another device copied is marked, as it is put on this clipboard, as not for clipboard monitors: an input method
    // installed here and syncing by itself would otherwise take it for a copy made here and send it on, and with the same
    // on the other computer the content went round between the two without end (seen on 2026-11-16: WeType to here, Doubao
    // back). Windows' own clipboard history leaves it out as well; BrimDeck's history takes it directly.
    public static (BrimDeck.Core.ClipboardSync.LanPng Png, BitmapSource Image) DecodeRemotePicture(byte[] encoded)
    {
        const int maxBytes = 32 * 1024 * 1024;
        BitmapSource picture;
        using (var input = new MemoryStream(encoded, writable: false))
        {
            // The size is read from the header before any pixel is decoded.
            var frame = BitmapDecoder.Create(input, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.None).Frames[0];
            if (frame.PixelWidth is <= 0 or > BrimDeck.Core.ClipboardSync.LanPng.MaxSide || frame.PixelHeight is <= 0 or > BrimDeck.Core.ClipboardSync.LanPng.MaxSide ||
                (long)frame.PixelWidth * frame.PixelHeight > BrimDeck.Core.ClipboardSync.LanPng.MaxPixels)
                throw new InvalidDataException("The picture is too large.");
            ushort orientation = 1;
            try { if ((frame.Metadata as BitmapMetadata)?.GetQuery("/app1/ifd/{ushort=274}") is ushort value) orientation = value; }
            catch (Exception error) when (error is NotSupportedException or InvalidOperationException or ArgumentException) { }
            double angle = orientation switch { 3 => 180, 6 => 90, 8 => 270, _ => 0 };
            picture = angle == 0 ? frame : new TransformedBitmap(frame, new System.Windows.Media.RotateTransform(angle));
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(picture));
            using var output = new MemoryStream(); encoder.Save(output);
            if (output.Length > maxBytes) throw new InvalidDataException("The picture is too large.");
            var png = new BrimDeck.Core.ClipboardSync.LanPng(output.ToArray(), picture.PixelWidth, picture.PixelHeight);
            return (png, DecodeRemoteImage(png));
        }
    }

    // A copied picture for an input method's service: the PNG itself, or a JPEG when the PNG is larger than the service takes;
    // null when that is too large as well.
    public static byte[]? EncodeForSync(byte[] png, int limit)
    {
        if (png.Length <= limit) return png;
        using var input = new MemoryStream(png, writable: false);
        var frame = BitmapDecoder.Create(input, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
        var encoder = new JpegBitmapEncoder { QualityLevel = 90 };
        encoder.Frames.Add(BitmapFrame.Create(new FormatConvertedBitmap(frame, System.Windows.Media.PixelFormats.Bgr24, null, 0)));
        using var output = new MemoryStream(); encoder.Save(output);
        return output.Length <= limit ? output.ToArray() : null;
    }

}
