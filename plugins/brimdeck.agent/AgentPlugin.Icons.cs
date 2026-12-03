using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BrimDeck.DesktopContracts;
namespace BrimDeck.Agent;
public sealed partial class AgentPlugin : IDesktopIconSource
{
 private AgentIconResolver? _icons;
 private Dispatcher? _iconDispatcher;
 private string? _iconDirectory;
 private AgentIconResolver Icons=>_icons??=new(_context,_iconDispatcher??Dispatcher.CurrentDispatcher,_iconDirectory??_environment?.DataDirectory);
 public bool Handles(string reference)=>AgentIcons.Sources(reference) is not null;
 public BitmapSource? GetIcon(string reference,out Color? accent){accent=null;return _active?Icons.GetIcon(reference,out accent):null;}
 public event Action<string>? IconLoaded{add{if(_active)Icons.IconLoaded+=value;}remove{if(_icons is{}icons)icons.IconLoaded-=value;}}
}
