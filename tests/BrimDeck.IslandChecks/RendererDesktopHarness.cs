using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using BrimDeck;
using BrimDeck.Core;

internal static class RendererDesktopHarness
{
    internal const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    internal static T Field<T>(object value, string name) => (T)value.GetType().GetField(name, Private)!.GetValue(value)!;
    internal static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); Console.WriteLine("PASS " + message); }
    internal static async Task Until(Func<bool> condition, CancellationToken token) { while (!condition()) await Task.Delay(25, token); }
    internal static async Task UntilAsync(Func<Task<bool>> condition,CancellationToken token){while(!await condition().WaitAsync(token))await Task.Delay(25,token);}
    internal static int Run(string output, Func<App, RegisteredPanelWindow, CancellationToken, Task> scenario)
    {
        Directory.CreateDirectory(output);
        string root = Directory.CreateTempSubdirectory("brimdeck-renderer-desktop-").FullName;
        var store = new SettingsStore(Path.Combine(root, "data"), "1.4.0-alpha.2");
        var settings = store.Load(); settings.Animations = false; settings.AlwaysOnTop = true;
        settings.Maximized = settings.Borderless = settings.Exclusive = settings.Occupied = WindowBehavior.Normal;
        settings.FullscreenRules = [];settings.ExpandHotkey="Ctrl+Alt+F10"; store.Save(settings);
        var app = new App(Path.Combine(root, "data"), Path.Combine(root, "install"), Guid.NewGuid().ToString("N")) { Offline = true };
        app.InitializeComponent(); bool failed = false;
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(4));
        using var stop = timeout.Token.Register(() => app.Dispatcher.InvokeAsync(() => app.Shutdown(1)));
        app.Dispatcher.InvokeAsync(async () =>
        {
            try
            {
                await Until(() => app.Plugins is not null && app.MainWindow is RegisteredPanelWindow { IsLoaded: true }, timeout.Token);
                var panel = (RegisteredPanelWindow)app.MainWindow;
                Field<System.Windows.Threading.DispatcherTimer>(panel, "_pointerTimer").Stop();
                await app.Dispatcher.InvokeAsync(()=>{},System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                foreach(var startupSettings in app.Windows.OfType<SettingsWindow>().ToArray())startupSettings.Close();
                await scenario(app, panel, timeout.Token);
            }
            catch (Exception error) { failed = true; Console.Error.WriteLine(error); File.WriteAllText(Path.Combine(output, "failure.txt"), error.ToString()); }
            finally { app.ExitApplication(); }
        });
        app.Run(); return failed || timeout.IsCancellationRequested ? 1 : 0;
    }
    internal static void Activate(Window window, FrameworkElement? target = null)
    {
        window.Topmost = true; window.Activate(); window.UpdateLayout();
        var point = (target ?? (FrameworkElement)window.Content).PointToScreen(new Point(18, 18));
        if (!SetCursorPos((int)point.X, (int)point.Y)) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        INPUT[] clicks = [new() { Type = 0, Data = new() { Mouse = new() { Flags = 2 } } }, new() { Type = 0, Data = new() { Mouse = new() { Flags = 4 } } }];
        Check(SendInput(2, clicks, Marshal.SizeOf<INPUT>()) == 2, "real desktop click delivered to test window");
    }
    internal static void ClickAt(FrameworkElement target,Point position)
    {
        var point=target.PointToScreen(position);SetCursorPos((int)point.X,(int)point.Y);
        INPUT[] input=[new(){Type=0,Data=new(){Mouse=new(){Flags=2}}},new(){Type=0,Data=new(){Mouse=new(){Flags=4}}}];
        Check(SendInput(2,input,Marshal.SizeOf<INPUT>())==2,"real desktop click delivered inside hosted document");
    }
    internal static void Key(ushort key, bool down)
    { INPUT[] input = [new() { Type = 1, Data = new() { Keyboard = new() { Key = key, Scan=(ushort)MapVirtualKey(key,0), Flags = down ? 0u : 2u } } }]; Check(SendInput(1, input, Marshal.SizeOf<INPUT>()) == 1, "native keyboard input delivered"); }
    internal static async Task MoveTo(FrameworkElement target,Point position,CancellationToken token)
    {
        var moved=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Observe(object sender,System.Windows.Input.MouseEventArgs e){var at=e.GetPosition(target);if((at-position).Length<3)moved.TrySetResult();}
        target.MouseMove+=Observe;
        try
        {
            var point=target.PointToScreen(position);SetCursorPos((int)point.X-5,(int)point.Y);await Task.Delay(25,token);
            SetCursorPos((int)point.X,(int)point.Y);await moved.Task.WaitAsync(TimeSpan.FromSeconds(2),token);
        }
        finally{target.MouseMove-=Observe;}
    }
    internal static async Task Wheel(FrameworkElement target,CancellationToken token)
    {
        await MoveTo(target,new Point(target.ActualWidth/2,target.ActualHeight/2),token);
        INPUT[] input=[new(){Type=0,Data=new(){Mouse=new(){Flags=0x800,Data=unchecked((uint)-360)}}}];
        Check(SendInput(1,input,Marshal.SizeOf<INPUT>())==1,"native mouse wheel delivered");
    }
    internal static void ScanKey(ushort key,bool down)
    {
        INPUT[] input=[new(){Type=1,Data=new(){Keyboard=new(){Scan=(ushort)MapVirtualKey(key,0),Flags=down?8u:10u}}}];SendInput(1,input,Marshal.SizeOf<INPUT>());
    }
    internal static async Task Drag(FrameworkElement target,Point first,Point last,CancellationToken token)
    {
        var start=target.PointToScreen(first);var end=target.PointToScreen(last);SetCursorPos((int)start.X,(int)start.Y);
        await MoveTo(target,first,token);
        INPUT[] press=[new(){Type=0,Data=new(){Mouse=new(){Flags=2}}}];INPUT[] release=[new(){Type=0,Data=new(){Mouse=new(){Flags=4}}}];
        SendInput(1,press,Marshal.SizeOf<INPUT>());
        try{for(int i=1;i<=12;i++){SetCursorPos((int)(start.X+(end.X-start.X)*i/12),(int)(start.Y+(end.Y-start.Y)*i/12));await Task.Delay(35,token);}}
        finally{SendInput(1,release,Marshal.SizeOf<INPUT>());}
    }
    internal static void Capture(Window window, string path)
    {
        var handle = new WindowInteropHelper(window).Handle;
        Check(GetWindowRect(handle, out var r), "real window rectangle available");
        if(window is RegisteredPanelWindow panel)
        {
            var surface=Field<FrameworkElement>(panel,"_surface");
            var first=surface.PointToScreen(new Point());var last=surface.PointToScreen(new Point(surface.ActualWidth,surface.ActualHeight));
            r=new RECT{Left=(int)Math.Floor(first.X),Top=(int)Math.Floor(first.Y),Right=(int)Math.Ceiling(last.X),Bottom=(int)Math.Ceiling(last.Y)};
        }
        nint dc = GetDC(0), memory = CreateCompatibleDC(dc), bitmap = CreateCompatibleBitmap(dc, r.Right-r.Left, r.Bottom-r.Top), previous = SelectObject(memory, bitmap);
        try
        {
            Check(BitBlt(memory, 0, 0, r.Right-r.Left, r.Bottom-r.Top, dc, r.Left, r.Top, 0x40CC0020), "composited desktop screenshot captured");
            var source = Imaging.CreateBitmapSourceFromHBitmap(bitmap, 0, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(source)); using var stream = File.Create(path); encoder.Save(stream);
        }
        finally { SelectObject(memory, previous); DeleteObject(bitmap); DeleteDC(memory); ReleaseDC(0, dc); }
    }
    internal static uint Dpi(Window window) => GetDpiForWindow(new WindowInteropHelper(window).Handle);
    internal static void HoldExpandedPanel(RegisteredPanelWindow panel)
    {
        Field<System.Windows.Threading.DispatcherTimer>(panel,"_pointerTimer").Stop();
        // Freeze both automatic-close mechanisms, while keeping normal input enabled.
        // Polling once here can install an outside-press observer before layout settles.
        var flags=typeof(RegisteredPanelWindow);
        (flags.GetField("_outsidePress",Private)!.GetValue(panel) as IDisposable)?.Dispose();
        flags.GetField("_outsidePress",Private)!.SetValue(panel,null);
        flags.GetField("_outsidePending",Private)!.SetValue(panel,false);
        flags.GetField("_passingAround",Private)!.SetValue(panel,false);
        panel.RefreshClickThrough();
    }
    internal static void OwnForeground(Window window)
    {
        nint own=new WindowInteropHelper(window).Handle;
        if(BrimDeck.Native.PasteInput.Foreground!=own)
        {
            Key(0x12,true);Key(0x12,false);window.Activate();
        }
        Check(BrimDeck.Native.PasteInput.Foreground==own,"test owns the actual Windows foreground before sending text keys");
    }
    internal static async Task AcquireKeyboard(RegisteredPanelWindow panel,CancellationToken token)
    {
        panel.SetExpanded(false);
        Key(0x11,true);Key(0x12,true);Key(0x79,true);Key(0x79,false);
        using var acquire=CancellationTokenSource.CreateLinkedTokenSource(token);acquire.CancelAfter(TimeSpan.FromSeconds(3));
        try{await Until(()=>panel.Expanded&&BrimDeck.Native.PasteInput.Foreground==new WindowInteropHelper(panel).Handle,acquire.Token);}
        catch(OperationCanceledException)when(!token.IsCancellationRequested){throw new InvalidOperationException("Registered test hotkey could not acquire the Windows foreground.");}
        finally{Key(0x12,false);Key(0x11,false);}
        await Task.Delay(100,token);
        HoldExpandedPanel(panel);
    }
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left,Top,Right,Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct INPUT { public uint Type; public UNION Data; }
    [StructLayout(LayoutKind.Explicit)] private struct UNION { [FieldOffset(0)] public MOUSE Mouse; [FieldOffset(0)] public KEY Keyboard; }
    [StructLayout(LayoutKind.Sequential)] private struct MOUSE { public int X,Y; public uint Data,Flags,Time; public nuint Extra; }
    [StructLayout(LayoutKind.Sequential)] private struct KEY { public ushort Key,Scan; public uint Flags,Time; public nuint Extra; }
    [DllImport("user32.dll",SetLastError=true)] private static extern bool SetCursorPos(int x,int y);
    [DllImport("user32.dll")] private static extern uint SendInput(uint count, INPUT[] input,int size);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint h,out RECT r);
    [DllImport("user32.dll")] private static extern nint GetDC(nint h);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint h,nint dc);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint h);
    [DllImport("user32.dll")] private static extern uint MapVirtualKey(uint code,uint type);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleBitmap(nint dc,int w,int h);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc,nint value);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint value);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(nint dc,int x,int y,int w,int h,nint source,int sx,int sy,uint operation);
}
