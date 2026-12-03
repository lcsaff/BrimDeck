using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace BrimDeck.DesktopContracts;

// Optional package-owned image references. GetIcon never waits for shell or disk
// work; IconLoaded is raised on the desktop dispatcher after a lookup settles.
public interface IDesktopIconSource
{
    bool Handles(string reference);
    BitmapSource? GetIcon(string reference, out Color? accent);
    event Action<string>? IconLoaded;
}
