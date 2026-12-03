using BrimDeck.Core;
using BrimDeck.Core.ClipboardSync;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace BrimDeck.DesktopContracts;

public enum PasteResult { Pasted, Copied, Elevated, Busy }

public interface IDesktopFileShare
{
    string Label { get; }
    bool Available { get; }
    bool HasOpenShare => false;
    string? ReceiveLabel => null;
    void ReceiveFiles(Window? owner) { }
    void Share(Window? owner, IReadOnlyList<string> paths);
}

public sealed record ClipCopy(string Text, string Html, string Rtf, byte[]? Png, int PixelWidth,
    int PixelHeight, string Source, string SourcePath = "");

public interface IClipboardListener : IDisposable
{
    void IgnoreCurrent();
}

public interface IPasteTarget : IDisposable
{
    nint Foreground { get; }
    nint PreviousForeground { get; }
    bool IsOther(nint window);
    bool HasMoreRights(nint window);
    bool Activate(nint window);
    bool ModifiersDown { get; }
    bool SendPaste();
    Task<bool> PasteElevatedAsync(nint window);
}

public interface IShelfPlatform : IDisposable
{
    bool Put(DataObject data);
    void Paste(nint target, Action<PasteResult> done);
    bool ReleaseFileIcons();
}

public sealed record ShelfEnvironment(string Directory, Dispatcher Dispatcher, Func<DeckSettings> Settings,
    Func<IShelfPlatform> Platform, Func<bool> Exiting, bool Resume)
{
    public Func<int, (string Name, string Path)> IdentifyProcess { get; init; } = _ => ("", "");
    public Func<IDesktopFileShare?> FileShare { get; init; } = () => null;
    public Func<Action<ClipCopy>, Func<string, bool>, IClipboardListener>? Listen { get; init; }
}

public interface IShelfDesktop
{
    IShelfWorkspace? Workspace { get; }
    IShelfWorkspace Bind(ShelfEnvironment environment);
}

// One instance per activation. Both local history and sync obtain their copies from one listener.
public interface IShelfWorkspace
{
    ShelfData Data { get; }
    long? FileSize(string path);
    void ShowFileIcon(Window window, System.Windows.Controls.Image image, string path);
    Guid? ClipTab { get; }
    Guid? FileTab { get; }
    nint TypingTarget { get; set; }
    bool Watching { get; }
    uint ClipboardSequence { get; }
    event Action? Changed;
    event Action? TabChanged;
    void Apply(DeckSettings settings);
    IDisposable Watch(Action<ClipCopy> copied);
    void AcceptRemoteText(string text, string source, string html = "");
    bool AcceptRemoteImage(LanPng png, BitmapSource image, string source);
    void ShowTab(ShelfSide side, Guid? category);
    void Raise();
    void Edited();
    void Remove(IEnumerable<ClipEntry> entries, bool raise = true);
    void AddFiles(IEnumerable<string> paths, Guid? category);
    void RemoveFiles(IEnumerable<TransferFile> files);
    byte[]? PictureBytes(Guid id);
    BitmapSource? Picture(Guid id, int decodeWidth = 0);
    BitmapSource? Thumb(Guid id, int width, Action<BitmapSource?> arrived);
    string? PictureFile(ClipEntry entry);
    void DropRich(Guid id);
    bool Rest();
    void QueueSave();
    void Save(bool wait = false);
    DataObject ClipData(ClipEntry entry, bool plain = false);
    bool Put(DataObject data);
    void Paste(DataObject data, Action<PasteResult> done);
}
