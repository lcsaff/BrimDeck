using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

internal static partial class Program
{
    private static int ShowOcrTarget()
    {
        var text = new TextBlock { Text = "HELLO OCR", FontSize = 64, Foreground = Brushes.Black, Margin = new Thickness(30), Width = 650, Height = 110 };
        AutomationProperties.SetAutomationId(text, "acceptance.ocr.text");
        var target = new Window { Title = "BrimDeck public OCR target", Left = 200, Top = 350, Width = 760, Height = 230,
            WindowStartupLocation = WindowStartupLocation.Manual, Background = Brushes.White, Topmost = true, Content = text };
        new Application().Run(target); return 0;
    }
    private static string DirectoryPrefix(string prefix) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(prefix)) + Path.DirectorySeparatorChar;
    private static AutomationElement[] OcrWindows(string prefix) => AutomationElement.RootElement.FindAll(TreeScope.Children,
        new PropertyCondition(AutomationElement.NameProperty, "Hy-MT2 OCR 框选")).Cast<AutomationElement>().Where(window =>
        {
            try { using var process = Process.GetProcessById(window.Current.ProcessId); return process.MainModule?.FileName?.StartsWith(DirectoryPrefix(prefix), StringComparison.OrdinalIgnoreCase) == true; }
            catch (ArgumentException) { return false; }
        }).ToArray();
    private static AutomationElement? OcrWindow(string prefix) => OcrWindows(prefix).FirstOrDefault();
    private static void SelectOcr(DriverStep step)
    {
        int fixture = int.Parse(step.Name ?? throw new ArgumentException("OCR target PID is required."));
        var text = Wait(() => Find(fixture, new("", Id: "acceptance.ocr.text")), step.TimeoutMs);
        var rectangle = text.Current.BoundingRectangle;
        var selection = rectangle; selection.Inflate(5, 5);
        var overlay = Wait(() => OcrWindows(step.Value!).FirstOrDefault(window => window.Current.BoundingRectangle.Contains(selection)), step.TimeoutMs);
        ActivateOcr(overlay);
        int left = GetSystemMetrics(76), top = GetSystemMetrics(77), width = GetSystemMetrics(78), height = GetSystemMetrics(79);
        Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new { ocrTarget = new { rectangle.X, rectangle.Y, rectangle.Width, rectangle.Height }, virtualDesktop = new { left, top, width, height } }));
        NativeInput Move(double x, double y) => new() { Type = 0, Data = new() { Mouse = new() {
            X = (int)Math.Round((x - left) * 65535 / (width - 1)), Y = (int)Math.Round((y - top) * 65535 / (height - 1)), Flags = 0xC001 } } };
        SendNative([Move(rectangle.Left - 5, rectangle.Top - 5)]);
        SendNative([new() { Data = new() { Mouse = new() { Flags = 2 } } }]);
        try { Thread.Sleep(150); SendNative([Move(rectangle.Right + 5, rectangle.Bottom + 5)]); Thread.Sleep(150); }
        finally { SendNative([new() { Data = new() { Mouse = new() { Flags = 4 } } }]); }
    }
    private static void ActivateOcr(AutomationElement overlay)
    {
        SetForegroundWindow(overlay.Current.NativeWindowHandle);
        try { Wait(() => { GetWindowThreadProcessId(GetForegroundWindow(), out int foreground); return foreground == overlay.Current.ProcessId ? "focused" : null; }, 3000); }
        catch (TimeoutException) { throw new DesktopUnavailableException("OCR overlay could not acquire the interactive desktop."); }
    }
    private static void SendNative(NativeInput[] input)
    {
        if (SendInput((uint)input.Length, input, Marshal.SizeOf<NativeInput>()) != input.Length)
            throw new DesktopUnavailableException("Cannot send the acceptance gesture to the interactive desktop.");
    }
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out int process);
}
