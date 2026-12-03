using System.Collections.Specialized;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;

namespace BrimDeck.DesktopContracts;

public static class ShelfFormats
{
    public static DataObject ImageData(byte[] png, BitmapSource image)
    {
        var data = new DataObject();
        data.SetData(DataFormats.Dib, new MemoryStream(Dib(image)), false);
        data.SetData("PNG", new MemoryStream(png, writable: false), false);
        return data;
    }
    // BITMAPINFOHEADER and 32-bit pixels, the rows from the bottom up.
    private static byte[] Dib(BitmapSource image)
    {
        var source = image.Format == System.Windows.Media.PixelFormats.Bgra32 ? image : new FormatConvertedBitmap(image, System.Windows.Media.PixelFormats.Bgra32, null, 0);
        int width = source.PixelWidth, height = source.PixelHeight, stride = width * 4;
        var dib = new byte[40 + stride * height];
        BitConverter.TryWriteBytes(dib.AsSpan(0), 40);
        BitConverter.TryWriteBytes(dib.AsSpan(4), width);
        BitConverter.TryWriteBytes(dib.AsSpan(8), height);
        BitConverter.TryWriteBytes(dib.AsSpan(12), (short)1);
        BitConverter.TryWriteBytes(dib.AsSpan(14), (short)32);
        BitConverter.TryWriteBytes(dib.AsSpan(20), stride * height);
        var row = new byte[stride];
        for (int y = 0; y < height; y++)
        {
            source.CopyPixels(new Int32Rect(0, y, width, 1), row, stride, 0);
            row.CopyTo(dib, 40 + (height - 1 - y) * stride);
        }
        return dib;
    }
    public static DataObject TextData(string text) { var data = new DataObject(); data.SetText(text, TextDataFormat.UnicodeText); return data; }
    // Files to paste or drop. Preferred DropEffect tells the Explorer to copy them (1), or, for a drag set to move, to move them (2)
    // even to another drive.
    public static DataObject FileData(IEnumerable<string> paths, bool move = false)
    {
        var list = new StringCollection(); list.AddRange(paths.ToArray());
        var data = new DataObject(); data.SetFileDropList(list);
        data.SetData("Preferred DropEffect", new MemoryStream(BitConverter.GetBytes(move ? 2 : 1)));
        return data;
    }

}
