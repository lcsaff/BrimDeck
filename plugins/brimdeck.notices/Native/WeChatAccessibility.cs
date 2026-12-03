using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.Core.Notices;
using BrimDeck.PluginContracts;

namespace BrimDeck.Native;

internal sealed class WeChatAccessibility : IDisposable
{
    private readonly DispatcherTimer _poll;
    private readonly Dispatcher _dispatcher;
    private readonly IPluginContext _context;
    private readonly Action<NoticeInput> _receive;
    private readonly Action<string> _read;
    private readonly WeChatWatch _watch = new(Loc.T("微信", "WeChat"));
    private readonly WeChatPlainNotices _plain = new();
    private (NoticeInput Notice, DateTime Deadline)? _waiting;
    private DateTime _lastMessage;
    private string? _lastHandledFlash;
    private bool _reading, _disposed, _available;
    private int? _process;

    public WeChatAccessibility(Dispatcher dispatcher, IPluginContext context, Action<NoticeInput> receive, Action<string> read)
    {
        _dispatcher = dispatcher;
        _context = context;
        _receive = receive;
        _read = read;
        _poll = new(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromMilliseconds(50) };
        _poll.Tick += Tick;
        _poll.Start();
    }

    public bool Flashed(NoticeInput plain)
    {
        if (_disposed) return false;
        if (_lastHandledFlash == plain.InstanceKey) return true;
        if (!_available)
        {
            _plain.Told(plain.InstanceKey);
            Read();
            return false;
        }
        if (_waiting?.Notice.InstanceKey == plain.InstanceKey) return true;
        if (_waiting is { } previous) TellPlain(previous.Notice);
        _waiting = (plain, DateTime.UtcNow + TimeSpan.FromSeconds(1.5));
        Read();
        return true;
    }

    private void Tick(object? sender, EventArgs args) => Read();

    private void Read()
    {
        if (_disposed || _reading || _context.Lifetime.IsCancellationRequested) return;
        _poll.Stop();
        _reading = true;
        _context.Track(ReadAsync(_context.Lifetime));
    }

    private async Task ReadAsync(CancellationToken token)
    {
        try
        {
            var result = await Task.Run(Snapshot, token).ConfigureAwait(false);
            await _dispatcher.InvokeAsync(() => Observe(result), DispatcherPriority.Background, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    private void Observe((int? Process, bool InFront, IReadOnlyList<WeChatRow>? Rows) result)
    {
        _reading = false;
        if (_disposed) return;
        var now = DateTime.UtcNow;
        _available = result.Rows is { Count: > 0 };
        if (_process != result.Process) { _process = result.Process; _watch.Forget(); }
        if (result.InFront) _plain.Seen();
        if (result.Rows is { Count: > 0 } rows)
        {
            var change = _watch.Observe(rows, _waiting is not null, result.InFront, DateTime.Now);
            if (change.Incoming.Count > 0) _lastMessage = now;
            foreach (var input in change.Incoming) _receive(_plain.TakePlace(input));
            foreach (var key in change.Read) _read(key);
        }
        if (_waiting is { } waiting)
        {
            bool handled = result.InFront || _lastMessage >= waiting.Deadline - WeChatWatch.Confirm;
            if (handled || now >= waiting.Deadline || !_available)
            {
                _waiting = null;
                if (handled) _lastHandledFlash = waiting.Notice.InstanceKey;
                else TellPlain(waiting.Notice);
            }
        }
        _poll.Interval = TimeSpan.FromMilliseconds(_waiting is not null ? 400 : _available ? 2000 : 6000);
        _poll.Start();
    }

    private void TellPlain(NoticeInput notice)
    {
        _plain.Told(notice.InstanceKey);
        _receive(notice);
    }

    // Read only the controls WeChat exposes through Windows UI Automation.
    private static (int? Process, bool InFront, IReadOnlyList<WeChatRow>? Rows) Snapshot()
    {
        var processes = new HashSet<int>();
        try
        {
            foreach (string name in new[] { "Weixin", "WeChat" })
                foreach (var process in Process.GetProcessesByName(name))
                    using (process) processes.Add(process.Id);
            if (processes.Count == 0) return default;
            GetWindowThreadProcessId(GetForegroundWindow(), out uint foreground);
            bool inFront = processes.Contains((int)foreground);
            var windows = new AppWindowSystem();
            foreach (nint window in windows.TopLevelWindows())
            {
                if (windows.Inspect(window) is not { Visible: true, HasOwner: false, HasTitle: true } info || !processes.Contains(info.Pid))
                    continue;
                if (ReadRows(window) is { Count: > 0 } rows) return (info.Pid, inFront, rows);
            }
            return (processes.Min(), inFront, null);
        }
        catch (Exception ex) when (Unavailable(ex)) { return default; }
    }

    private static List<WeChatRow>? ReadRows(nint window)
    {
        try
        {
            var root = AutomationElement.FromHandle(window);
            if (!root.Current.ClassName.StartsWith("mmui::", StringComparison.Ordinal)) return null;
            var list = root.FindFirst(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.AutomationIdProperty, WeChatRows.ListId));
            if (list is null) return null;
            var request = new CacheRequest { TreeScope = TreeScope.Element, AutomationElementMode = AutomationElementMode.None };
            request.Add(AutomationElement.NameProperty);
            request.Add(AutomationElement.AutomationIdProperty);
            request.Add(SelectionItemPattern.IsSelectedProperty);
            AutomationElementCollection found;
            using (request.Activate()) found = list.FindAll(TreeScope.Children, Condition.TrueCondition);
            var rows = new List<WeChatRow>(found.Count);
            foreach (AutomationElement entry in found)
                if (WeChatRows.Parse(entry.Cached.AutomationId, entry.Cached.Name,
                    entry.GetCachedPropertyValue(SelectionItemPattern.IsSelectedProperty, true) is true) is { } row) rows.Add(row);
            return rows;
        }
        catch (Exception ex) when (Unavailable(ex)) { return null; }
    }

    private static bool Unavailable(Exception ex) => ex is ElementNotAvailableException or ElementNotEnabledException
        or InvalidOperationException or COMException or TimeoutException or ArgumentException or Win32Exception or UnauthorizedAccessException;

    public void Dispose()
    {
        _disposed = true;
        _poll.Stop();
        _poll.Tick -= Tick;
        _waiting = null;
    }

    [DllImport("user32")] private static extern nint GetForegroundWindow();
    [DllImport("user32")] private static extern uint GetWindowThreadProcessId(nint window, out uint processId);
}
