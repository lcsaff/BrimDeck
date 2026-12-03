using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
namespace BrimDeck.Transfer.Native;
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
    {var info=new Info{Size=(uint)Marshal.SizeOf<Info>()};GetDpiForMonitor(monitor,0,out uint dpi,out _);return GetMonitorInfo(monitor,ref info)?(info.Bounds.Value,info.Work.Value,dpi/96d):null;}
    public static (Rect Bounds,Rect Work,double Scale) PrimaryScreen()=>MonitorScreen(MonitorFromPoint(default,1))??(new Rect(0,0,SystemParameters.PrimaryScreenWidth,SystemParameters.PrimaryScreenHeight),SystemParameters.WorkArea,1);

    [DllImport("user32")]private static extern nint WindowFromPoint(PointI point);
    [DllImport("user32")]private static extern uint GetWindowThreadProcessId(nint handle,out uint process);
    [DllImport("user32")]private static extern bool SetWindowPos(nint handle,nint after,int x,int y,int cx,int cy,uint flags);
    [DllImport("shcore")]private static extern int GetDpiForMonitor(nint monitor,int type,out uint x,out uint y);
    public static Point Cursor(){GetCursorPos(out var p);return new(p.X,p.Y);}
    public static bool OwnWindowAt(Point p){GetWindowThreadProcessId(WindowFromPoint(new(){X=(int)p.X,Y=(int)p.Y}),out var process);return process==Environment.ProcessId;}
    public static (Rect Bounds,Rect Work,double Scale) CursorScreen()=>MonitorScreen(MonitorFromPoint(new(){X=(int)Cursor().X,Y=(int)Cursor().Y},2))??PrimaryScreen();
    public static void MoveTo(Window window,int x,int y)=>SetWindowPos(new WindowInteropHelper(window).Handle,0,x,y,0,0,0x15);
}