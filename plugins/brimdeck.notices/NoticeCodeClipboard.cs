using System.IO;
using System.Runtime.InteropServices;
using System.Windows;

namespace BrimDeck.Notices;

// The code can be pasted, but the shelf and Windows history or cloud sync leave it out.
internal static class NoticeCodeClipboard
{
    internal static bool Copy(string code)
    {
        if (code.Length == 0) return false;
        var data = Prepare(code);
        for (int attempt = 0; attempt < 5; attempt++)
        {
            try { Clipboard.SetDataObject(data, true); return true; }
            catch (ExternalException) when (attempt < 4) { Thread.Sleep(30); }
            catch (ExternalException) { return false; }
        }
        return false;
    }

    internal static DataObject Prepare(string code)
    {
        var data = new DataObject();
        data.SetText(code, TextDataFormat.UnicodeText);
        data.SetData("ExcludeClipboardContentFromMonitorProcessing", new MemoryStream(BitConverter.GetBytes(1)));
        data.SetData("CanIncludeInClipboardHistory", new MemoryStream(BitConverter.GetBytes(0)));
        data.SetData("CanUploadToCloudClipboard", new MemoryStream(BitConverter.GetBytes(0)));
        return data;
    }
}
