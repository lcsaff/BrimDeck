using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace BrimDeck;

// The icons of executables, read once per path on the sampler's thread (Prepare) and taken from the cache on the UI thread
// (For), which never waits for the shell. A failed read is remembered as no icon.
public static class ProcessIcons
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, ImageSource?> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static void Clear() => Cache.Clear();
    // How many icons were read (Prepare, past the cache), for telling whether a list gained any.
    public static int Prepared => Volatile.Read(ref _prepared);
    private static int _prepared;
    public static ImageSource? For(string? path) => !string.IsNullOrEmpty(path) && Cache.TryGetValue(path, out var icon) ? icon : null;

    public static void Prepare(string? path)
    {
        if (string.IsNullOrEmpty(path) || Cache.ContainsKey(path)) return;
        Interlocked.Increment(ref _prepared);
        ImageSource? icon = null;
        var info = new ShellFileInfo();
        // The 32 px icon is drawn at 16 DIP, so it stays sharp on scaled displays.
        if (SHGetFileInfoW(path, 0, ref info, (uint)Marshal.SizeOf<ShellFileInfo>(), 0x100) != IntPtr.Zero && info.Icon != IntPtr.Zero)
        {
            try
            {
                var source = Imaging.CreateBitmapSourceFromHIcon(info.Icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                source.Freeze(); icon = source;
            }
            catch (Exception ex) when (ex is COMException or ArgumentException or InvalidOperationException) { }
            finally { DestroyIcon(info.Icon); }
        }
        // Programs come and go over days; the cache is bounded rather than tracked.
        if (Cache.Count >= 512) Cache.Clear();
        Cache[path] = icon;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShellFileInfo
    {
        public IntPtr Icon;
        public int IconIndex;
        public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string DisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string TypeName;
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr SHGetFileInfoW(string path, uint attributes, ref ShellFileInfo info, uint size, uint flags);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);
}
