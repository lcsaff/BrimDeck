using System.Windows;
using BrimDeck.Native;
using System.Windows.Interop;
using BrimDeck.DesktopContracts;
namespace BrimDeck;
internal sealed partial class RegisteredPanelWindow
{
    private HwndSource? _wheelSource;
    private void InitializeNativeWheel()
    {
        SourceInitialized += (_,_) =>
        {
            _wheelSource=HwndSource.FromHwnd(_interop.Handle);
            _wheelSource?.AddHook(NativeWheelMessage);
        };
        Closed += (_,_) => { _wheelSource?.RemoveHook(NativeWheelMessage); _wheelSource=null; };
    }
    private IntPtr NativeWheelMessage(IntPtr window,int message,IntPtr wParam,IntPtr lParam,ref bool handled)
    {
        if(message is not (0x020A or 0x020E))return IntPtr.Zero;
        int delta=unchecked((short)((wParam.ToInt64()>>16)&0xffff));
        long point=lParam.ToInt64();
        var screen=new Point(unchecked((short)(point&0xffff)),unchecked((short)((point>>16)&0xffff)));
        if(DispatchNativeWheel(delta,message==0x020E,screen))handled=true;
        return IntPtr.Zero;
    }
    internal bool CanUsePageInput(FrameworkElement anchor)
    {
        if(!Expanded || _settingsPreview || HasOpenPopup(_shell.Stage) || ContextMenu?.IsOpen==true || _page is null)return false;
        if(System.Windows.Application.Current.Windows.OfType<Window>().Any(window=>window.Owner==this&&window.IsVisible))return false;
        if(!_viewElements.TryGetValue(_page,out var current))return false;
        for(DependencyObject? at=anchor;at is not null;at=at is System.Windows.Media.Visual?System.Windows.Media.VisualTreeHelper.GetParent(at):LogicalTreeHelper.GetParent(at))
            if(ReferenceEquals(at,current))return true;
        return false;
    }
    private bool DispatchNativeWheel(int delta,bool horizontal,Point? screen=null)
    {
        if(!Expanded || _settingsPreview || HasOpenPopup(_shell.Stage) || ContextMenu?.IsOpen==true || _page is null)return false;
        if(horizontal && (ScreenArea() is not {} area || !area.Contains(screen??WindowsHost.Cursor())))return false;
        return _viewElements.TryGetValue(_page,out var view) && view is IDesktopNativeWheel wheel && wheel.Wheel(delta,horizontal);
    }
}
