using System.Net;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows.Automation;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

internal static partial class Program
{
    private sealed record DriverStep(string Action, string? Id = null, string? Name = null, string? Value = null, string? Contains = null, int TimeoutMs = 15000);
    private static AutomationElement[] Windows(int pid) => AutomationElement.RootElement.FindAll(TreeScope.Children,
        new PropertyCondition(AutomationElement.ProcessIdProperty, pid)).Cast<AutomationElement>().ToArray();
    private static AutomationElement? Find(int pid, DriverStep step)
    {
        if (step.Id is { } row && row.EndsWith(".package", StringComparison.Ordinal))
        {
            // WPF layout panels do not necessarily expose automation peers. The owned
            // checkbox and adjacent version/status text are the actual accessible UI.
            var owner = Find(pid, new("", Id: row[..^".package".Length]));
            if (owner is null || step.Contains is null) return owner;
            var next = TreeWalker.ControlViewWalker.GetNextSibling(owner);
            for (int index = 0; next is not null && index < 12; index++, next = TreeWalker.ControlViewWalker.GetNextSibling(next))
            {
                if (next.Current.ControlType == ControlType.Text && next.Current.Name.Contains(step.Contains, StringComparison.Ordinal)) return next;
                if (next.Current.ControlType == ControlType.CheckBox && !next.Current.AutomationId.EndsWith(".clearData", StringComparison.Ordinal)) break;
            }
            return null;
        }
        Condition condition = step.Id is { } id ? new PropertyCondition(AutomationElement.AutomationIdProperty, id)
            : new PropertyCondition(AutomationElement.NameProperty, step.Name ?? "");
        foreach (var window in Windows(pid))
        { var found = window.FindFirst(TreeScope.Descendants, condition); if (found is not null) return found; }
        return null;
    }
    private static T Wait<T>(Func<T?> read, int timeout) where T : class
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeout);
        do
        {
            try { var result = read(); if (result is not null) return result; }
            catch (ElementNotAvailableException) { }
            Thread.Sleep(40);
        } while (DateTime.UtcNow < deadline);
        throw new TimeoutException("Desktop assertion timed out.");
    }
    private static string Text(AutomationElement element)
    {
        if (element.TryGetCurrentPattern(SelectionPattern.Pattern, out var selection))
            return string.Join(",", ((SelectionPattern)selection).Current.GetSelection().Select(item => item.Current.Name));
        if (element.TryGetCurrentPattern(ValuePattern.Pattern, out var value)) return ((ValuePattern)value).Current.Value;
        if (element.TryGetCurrentPattern(TextPattern.Pattern, out var text)) return ((TextPattern)text).DocumentRange.GetText(-1);
        return string.Join("\n", new[] { element.Current.Name }.Concat(element.FindAll(TreeScope.Descendants, Condition.TrueCondition).Cast<AutomationElement>().Select(child => child.Current.Name)));
    }
    private static int RunSteps(int pid, string path, string evidence)
    {
        Directory.CreateDirectory(evidence);
        var steps = JsonSerializer.Deserialize<DriverStep[]>(File.ReadAllBytes(path), new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? [];
        int ordinal = 0;
        foreach (var step in steps)
        {
            ordinal++;
            Console.WriteLine(JsonSerializer.Serialize(new { ordinal, step.Action, step.Id, outcome = "started", pid }));
            switch (step.Action)
            {
                case "click":
                    var button = Wait(() => { var element = Find(pid, step); return element?.Current.IsEnabled == true ? element : null; }, step.TimeoutMs);
                    if (button.TryGetCurrentPattern(TogglePattern.Pattern, out _))
                    {
                        // WPF's Toggle provider changes IsChecked without raising Click.
                        // A real Space gesture exercises the user's package operation.
                        button.SetFocus();
                        if (!button.Current.HasKeyboardFocus) throw new InvalidOperationException("Checkbox did not acquire keyboard focus.");
                        var press = new NativeInput { Type = 1, Data = new() { Keyboard = new() { Key = 0x20 } } };
                        var release = new NativeInput { Type = 1, Data = new() { Keyboard = new() { Key = 0x20, Flags = 2 } } };
                        if (SendInput(2, [press, release], Marshal.SizeOf<NativeInput>()) != 2)
                            throw new DesktopUnavailableException("Cannot send the checkbox's keyboard gesture to the interactive desktop.");
                    }
                    else if (button.TryGetCurrentPattern(InvokePattern.Pattern, out var invoke)) ((InvokePattern)invoke).Invoke();
                    else throw new InvalidOperationException("Control has no invoke or toggle pattern: " + step.Id);
                    break;
                case "set":
                    var edit = Wait(() => Find(pid, step), step.TimeoutMs);
                    ((ValuePattern)edit.GetCurrentPattern(ValuePattern.Pattern)).SetValue(step.Value ?? ""); break;
                case "select":
                    var combo = Wait(() => Find(pid, step), step.TimeoutMs);
                    ((ExpandCollapsePattern)combo.GetCurrentPattern(ExpandCollapsePattern.Pattern)).Expand();
                    var choice = Wait(() => combo.FindFirst(TreeScope.Descendants, new AndCondition(
                        new PropertyCondition(AutomationElement.NameProperty, step.Value ?? ""),
                        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem))), step.TimeoutMs);
                    ((SelectionItemPattern)choice.GetCurrentPattern(SelectionItemPattern.Pattern)).Select(); break;
                case "focus": Wait(() => Find(pid, step), step.TimeoutMs).SetFocus(); break;
                case "open-hotkey-page":
                    if (Find(pid, step) is { } existingInput) existingInput.SetFocus();
                    else
                    {
                        if (step.Value is not { Length: 1 } key || key[0] is < 'A' or > 'Z') throw new ArgumentException("Expected a Ctrl+Alt letter hotkey.");
                        NativeInput Key(ushort code, bool up = false) => new() { Type = 1, Data = new() { Keyboard = new() { Key = code, Flags = up ? 2u : 0u } } };
                        SendNative([Key(0x11), Key(0x12), Key(key[0]), Key(key[0], true), Key(0x12, true), Key(0x11, true)]);
                    }
                    Wait(() => Find(pid, step), step.TimeoutMs).SetFocus();
                    break;
                case "wait":
                    var observed = Wait(() => { var element = Find(pid, step); return element is not null && (step.Contains is null || Text(element).Contains(step.Contains, StringComparison.Ordinal)) && (step.Value is null || Text(element) == step.Value) ? element : null; }, step.TimeoutMs);
                    Console.WriteLine(JsonSerializer.Serialize(new { ordinal, observedLength = Text(observed).Length, observedAtUtc = DateTime.UtcNow.ToString("O") })); break;
                case "wait-enabled": Wait(() => { var element = Find(pid, step); return element?.Current.IsEnabled == true ? element : null; }, step.TimeoutMs); break;
                case "wait-text":
                    Wait(() => Windows(pid).SelectMany(window => window.FindAll(TreeScope.Descendants,
                        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text)).Cast<AutomationElement>())
                        .FirstOrDefault(element => element.Current.Name.Contains(step.Contains ?? "", StringComparison.Ordinal)), step.TimeoutMs); break;
                case "wait-toggle":
                    Wait(() => { var element = Find(pid, step); return element is not null &&
                        ((TogglePattern)element.GetCurrentPattern(TogglePattern.Pattern)).Current.ToggleState.ToString().Equals(step.Value, StringComparison.OrdinalIgnoreCase) ? element : null; }, step.TimeoutMs); break;
                case "wait-clipboard":
                    Wait(() => System.Windows.Clipboard.ContainsText() && System.Windows.Clipboard.GetText() == step.Value ? "matched" : null, step.TimeoutMs); break;
                case "wait-nonempty": Wait(() => { var element = Find(pid, step); return element is not null && Text(element).Length > 0 && Text(element) != step.Value ? element : null; }, step.TimeoutMs); break;
                case "wait-ocr": ActivateOcr(Wait(() => OcrWindow(step.Value!), step.TimeoutMs)); break;
                case "wait-ocr-absent": Wait(() => OcrWindow(step.Value!) is null ? "absent" : null, step.TimeoutMs); break;
                case "ocr-select": SelectOcr(step); break;
                case "ocr-escape":
                    ActivateOcr(Wait(() => OcrWindow(step.Value!), step.TimeoutMs));
                    SendNative([new() { Type = 1, Data = new() { Keyboard = new() { Key = 0x1B } } }, new() { Type = 1, Data = new() { Keyboard = new() { Key = 0x1B, Flags = 2 } } }]); break;
                case "wait-plugin-exit":
                    Wait(() => Process.GetProcessesByName("HyMt2.Plugin").All(process =>
                    { using (process) { try { return process.HasExited || process.MainModule?.FileName?.StartsWith(DirectoryPrefix(step.Value!), StringComparison.OrdinalIgnoreCase) != true; } catch (InvalidOperationException) { return true; } } }) ? "exited" : null, step.TimeoutMs); break;
                case "wait-absent": Wait(() => Find(pid, step) is null ? "absent" : null, step.TimeoutMs); break;
                case "file":
                    var dialog = Wait(() =>
                    {
                        foreach (var root in Windows(pid))
                        {
                            if (root.Current.ClassName == "#32770") return root;
                            var owned = root.FindFirst(TreeScope.Descendants, new AndCondition(
                                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Window),
                                new PropertyCondition(AutomationElement.ClassNameProperty, "#32770")));
                            if (owned is not null) return owned;
                        }
                        return null;
                    }, step.TimeoutMs);
                    var fileName = dialog.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit))
                        .Cast<AutomationElement>().FirstOrDefault(element => element.Current.AutomationId == "1148")
                        ?? dialog.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit)).Cast<AutomationElement>().First();
                    string selectedFile = Path.GetFullPath(step.Value ?? "");
                    if (!File.Exists(selectedFile)) throw new FileNotFoundException("The selected plugin archive does not exist.", selectedFile);
                    fileName.SetFocus();
                    ((ValuePattern)fileName.GetCurrentPattern(ValuePattern.Pattern)).SetValue(selectedFile);
                    var open = dialog.FindFirst(TreeScope.Descendants, new AndCondition(
                        new PropertyCondition(AutomationElement.AutomationIdProperty, "1"),
                        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button)));
                    open.SetFocus();
                    ((InvokePattern)open.GetCurrentPattern(InvokePattern.Pattern)).Invoke(); break;
                case "screenshot":
                    foreach (var window in Windows(pid).Where(window => !window.Current.IsOffscreen))
                        Capture(window, Path.Combine(evidence, $"{ordinal:00}-{window.Current.NativeWindowHandle}.png"));
                    break;
                case "close":
                    foreach (var window in Windows(pid)) if (window.TryGetCurrentPattern(WindowPattern.Pattern, out var close)) ((WindowPattern)close).Close();
                    break;
                default: throw new ArgumentException("Unknown desktop action: " + step.Action);
            }
            Console.WriteLine(JsonSerializer.Serialize(new { ordinal, step.Action, step.Id, outcome = "passed" }));
        }
        return 0;
    }

    private static async Task Serve(int port)
    {
        using var server = new HttpListener(); server.Prefixes.Add($"http://127.0.0.1:{port}/"); server.Start();
        Console.WriteLine("Controlled translation fixture listening");
        while (true)
        {
            var request = await server.GetContextAsync();
            _ = Task.Run(async () =>
            {
                try
                {
                    string path = request.Request.Url!.AbsolutePath;
                    if (path.Contains("unauthorized")) { request.Response.StatusCode = 401; request.Response.Close(); return; }
                    if (request.Request.HttpMethod != "POST")
                    {
                        request.Response.ContentType = "application/json";
                        await request.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes("{\"data\":[{\"id\":\"hy-mt2-fixture\"}],\"status\":\"ok\"}")); return;
                    }
                    if (path.Contains("delay")) await Task.Delay(5000);
                    request.Response.ContentType = "text/event-stream"; request.Response.SendChunked = true;
                    foreach (string token in new[] { "Hello ", "world." })
                    {
                        string data = JsonSerializer.Serialize(new { choices = new[] { new { delta = new { content = token } } } });
                        await request.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes("data: " + data + "\n\n"));
                        await request.Response.OutputStream.FlushAsync(); await Task.Delay(1200);
                    }
                    await request.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes("data: [DONE]\n\n"));
                }
                catch (Exception) { }
                finally { request.Response.Close(); }
            });
        }
    }

    private static void Capture(AutomationElement window, string path)
    {
        nint handle = window.Current.NativeWindowHandle;
        if (!GetWindowRect(handle, out var rect)) throw new InvalidOperationException("Cannot capture host window.");
        nint dc = GetWindowDC(handle), memory = CreateCompatibleDC(dc), bitmap = CreateCompatibleBitmap(dc, rect.Right - rect.Left, rect.Bottom - rect.Top), previous = SelectObject(memory, bitmap);
        try
        {
            if (!PrintWindow(handle, memory, 2)) throw new InvalidOperationException("Window screenshot failed.");
            var source = Imaging.CreateBitmapSourceFromHBitmap(bitmap, 0, System.Windows.Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(source));
            using var output = File.Create(path); encoder.Save(output);
        }
        finally { SelectObject(memory, previous); DeleteObject(bitmap); DeleteDC(memory); ReleaseDC(handle, dc); }
    }
    [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct NativeInput { public uint Type; public NativeInputData Data; }
    [StructLayout(LayoutKind.Explicit)] private struct NativeInputData
    {
        [FieldOffset(0)] public NativeKey Keyboard;
        [FieldOffset(0)] public NativeMouse Mouse;
    }
    [StructLayout(LayoutKind.Sequential)] private struct NativeKey { public ushort Key, Scan; public uint Flags, Time; public nuint Extra; }
    [StructLayout(LayoutKind.Sequential)] private struct NativeMouse { public int X, Y; public uint Data, Flags, Time; public nuint Extra; }
    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, NativeInput[] input, int size);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out NativeRect rect);
    [DllImport("user32.dll")] private static extern nint GetWindowDC(nint window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint window, nint dc);
    [DllImport("user32.dll")] private static extern bool PrintWindow(nint window, nint dc, uint flags);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleBitmap(nint dc, int width, int height);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint value);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint value);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
}
