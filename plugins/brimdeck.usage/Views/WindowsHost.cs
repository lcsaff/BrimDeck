using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
namespace BrimDeck.Usage.Native;
internal static class WindowsHost
{
    [StructLayout(LayoutKind.Sequential)]private struct NativeRect{internal int Left,Top,Right,Bottom;internal readonly Rect Value=>new(Left,Top,Right-Left,Bottom-Top);}
    [StructLayout(LayoutKind.Sequential)]private struct Info{internal uint Size;internal NativeRect Bounds,Work;internal uint Flags;}
    [StructLayout(LayoutKind.Sequential)]private struct PointI{internal int X,Y;}
    [DllImport("user32.dll")]private static extern IntPtr MonitorFromWindow(IntPtr window,uint flags);
    [DllImport("user32.dll")]private static extern IntPtr MonitorFromPoint(PointI point,uint flags);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]private static extern bool GetMonitorInfo(IntPtr monitor,ref Info info);
    [DllImport("user32.dll")]private static extern bool GetCursorPos(out PointI point);
    public static IntPtr MonitorFor(Window? window)=>window is null?MonitorFromPoint(default,1):MonitorFromWindow(new WindowInteropHelper(window).Handle,2);
    public static bool CursorIn(Rect area)=>GetCursorPos(out var point)&&area.Contains(point.X,point.Y);
    public static (Rect Bounds,Rect Work,double Scale)? MonitorScreen(IntPtr monitor)
    {var info=new Info{Size=(uint)Marshal.SizeOf<Info>()};return GetMonitorInfo(monitor,ref info)?(info.Bounds.Value,info.Work.Value,1):null;}
    public static (Rect Bounds,Rect Work,double Scale) PrimaryScreen()=>MonitorScreen(MonitorFromPoint(default,1))??(new Rect(0,0,SystemParameters.PrimaryScreenWidth,SystemParameters.PrimaryScreenHeight),SystemParameters.WorkArea,1);
}