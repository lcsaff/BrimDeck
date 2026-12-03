using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Documents;
using System.Windows.Shapes;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;
using BrimDeck.Native;
using Microsoft.Win32;

namespace BrimDeck.MonitorPlugin;

public sealed partial class MonitorPlugin
{
    private bool _setupRunning;

    private (FrameworkElement Row, Action Refresh, Action Request) FrameAccessRow(IDesktopSettingsControls controls, Func<bool> wanted)
    {
        var note = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12.5, Margin = new Thickness(0, 0, 12, 0),
            VerticalAlignment = VerticalAlignment.Center, Foreground = controls.Brush("SettingsCaution") };
        var button = new Button { Content = Loc.T("授权", "Allow"), Style = controls.Style("SettingsButton"), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(button, Loc.T("授权读取帧率", "Allow reading frame rates"));
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        DockPanel.SetDock(button, Dock.Right);
        row.Children.Add(button);
        row.Children.Add(note);
        string? failure = null;
        void Update()
        {
            var permission = wanted() ? FramePermission.Current() : FrameAccess.Allowed;
            row.Visibility = permission == FrameAccess.Allowed ? Visibility.Collapsed : Visibility.Visible;
            note.Text = _setupRunning ? Loc.T("正在授权…", "Allowing…") :
                failure ?? (permission == FrameAccess.SignInAgain
                    ? Loc.T("已授权，重新登录 Windows 后显示帧率", "Allowed; the frame rate shows after you sign in to Windows again")
                    : Loc.T("读取帧率需要授权", "Reading the frame rate needs permission"));
            button.Visibility = permission == FrameAccess.Missing && !_setupRunning ? Visibility.Visible : Visibility.Collapsed;
        }
        void Request()
        {
            if (_setupRunning || FramePermission.Current() != FrameAccess.Missing) return;
            if (controls.Confirm(Loc.T("授权读取帧率", "Allow reading frame rates"),
                Loc.T("读取帧率需要把当前用户加入 Windows 的“Performance Log Users”组。授权时 Windows 会请求管理员确认，重新登录 Windows 后生效。",
                    "Reading frame rates needs the user in Windows' Performance Log Users group. Windows asks an administrator to confirm, and it works from the next sign-in."),
                Loc.T("授权", "Allow"), danger: false)) Start();
        }
        void Start()
        {
            if (_setupRunning || _disposed || _context is not { Lifetime.IsCancellationRequested: false } context) return;
            _setupRunning = true;
            failure = null;
            Update();
            context.Track(Run());
            async Task Run()
            {
                try
                {
                    using var helper = context.OpenExternalFile("helpers/BrimDeck.Monitor.Setup.exe");
                    if (helper is null)
                    {
                        failure = Loc.T("请安装发行版监控包以使用设置工具。", "Install the release monitor package to use its setup tool.");
                        return;
                    }
                    var start = new ProcessStartInfo(helper.Name) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
                    start.ArgumentList.Add("grant-frame-access");
                    using var process = Process.Start(start) ?? throw new IOException("Could not start the monitor setup tool.");
                    var error = process.StandardError.ReadToEndAsync();
                    await process.WaitForExitAsync();
                    if (process.ExitCode != 0) failure = Loc.T("授权失败：", "Could not allow: ") + (await error).Trim();
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
                { failure = error.Message; }
                finally { _setupRunning = false; if (!context.Lifetime.IsCancellationRequested) Update(); }
            }
        }
        button.Click += (_, _) => Start();
        Update();
        return (row, Update, Request);
    }

    private FrameworkElement SensorStopRows(IDesktopSettingsControls controls)
    {
        var panel = new StackPanel();
        void Update()
        {
            if (_disposed) return;
            panel.Children.Clear();
            foreach (var stop in SensorGuard.Stops)
            {
                var note = new TextBlock { Text = SensorStops.Notice(stop), TextWrapping = TextWrapping.Wrap, FontSize = 12.5,
                    Foreground = controls.Brush("SettingsCaution"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
                var resume = new Button { Content = Loc.T("重新开启", "Turn on again"), Style = controls.Style("SettingsButton") };
                resume.Click += (_, _) => Resume(stop);
                AutomationProperties.SetName(resume, Loc.T("重新开启：", "Turn on again: ") + note.Text);
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
                DockPanel.SetDock(resume, Dock.Right); row.Children.Add(resume); row.Children.Add(note);
                panel.Children.Add(row);
            }
            panel.Visibility = panel.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        void Changed() => panel.Dispatcher.InvokeAsync(() => { if (panel.IsLoaded) Update(); });
        panel.Loaded += (_, _) => { SensorGuard.Changed += Changed; Update(); };
        panel.Unloaded += (_, _) => SensorGuard.Changed -= Changed;
        Update();
        return panel;
    }

    private FrameworkElement SetupControls(IDesktopSettingsControls controls, bool inline = false)
    {
        var body = new StackPanel();
        int readGeneration = 0;
        var status = Note(12, "SettingsNegative");
        status.Visibility = Visibility.Collapsed;
        var driver = Action();
        var service = Action();
        var driverState = Note(12.5, "SettingsTextSecondary");
        var serviceState = Note(12.5, "SettingsTextSecondary");
        var driverDetail = Note(12, "SettingsTextTertiary");
        var serviceDetail = Note(12, "SettingsTextTertiary");
        var driverDot = Dot();
        var serviceDot = Dot();
        var reading = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var readingRow = controls.Row(Loc.T("当前读数", "Reading now"), reading);
        var intro = Note(12.5, "SettingsTextSecondary");
        intro.Text = Loc.T("安装 PawnIO 并启用后，可以直接从处理器读取 CPU 温度和功耗。适用于读不到这两项的电脑。",
            "With PawnIO installed and this turned on, the CPU's temperature and power are read from the processor itself. For PCs that show neither.");
        string docs = "https://github.com/MoFeng2223/BrimDeck/blob/main/docs/" + Loc.T("zh-CN/enhanced-sensors.md", "en-US/enhanced-sensors.md");
        intro.Inlines.Add(new Run(" "));
        var learn = new Hyperlink(new Run(Loc.T("了解详情 ↗", "Learn more ↗")))
        { Foreground = controls.Brush("SettingsAccentText"), TextDecorations = null, ToolTip = docs };
        learn.Click += (_, _) =>
        {
            try { using var process = Process.Start(new ProcessStartInfo(docs) { UseShellExecute = true }); }
            catch (System.ComponentModel.Win32Exception error) { status.Text = error.Message; status.Visibility = Visibility.Visible; }
        };
        intro.Inlines.Add(learn);
        intro.Margin = new Thickness(0, 0, 0, 24);
        body.Children.Add(intro);
        body.Children.Add(controls.Section(Loc.T("第一步：PawnIO 驱动", "Step 1: PawnIO driver")));
        body.Children.Add(controls.Group(controls.Row("PawnIO", Pair(driverDot, driverState, driver)), driverDetail));
        body.Children.Add(controls.Section(Loc.T("第二步：传感器服务", "Step 2: Sensor service")));
        body.Children.Add(controls.Group(controls.Row(Loc.T("传感器服务", "Sensor service"), Pair(serviceDot, serviceState, service)),
            serviceDetail, readingRow));
        var fallback = Note(12, "SettingsTextTertiary");
        fallback.Text = Loc.T("未启用时，也会读取正在运行的 HWiNFO（需打开共享内存）或 LibreHardwareMonitor（需打开远程网页服务）。",
            "Until then, a running HWiNFO (with shared memory on) or LibreHardwareMonitor (with its remote web server on) is read too.");
        body.Children.Add(fallback);
        body.Children.Add(status);
        driver.Click += (_, _) =>
        {
            if (PawnIoVersion() is null) Start("install-driver");
            else if (controls.Confirm(Loc.T("卸载 PawnIO", "Uninstall PawnIO"), Loc.T("FanControl、LibreHardwareMonitor 等软件也可能使用这个驱动，卸载后它们也会受影响。",
                "Other software such as FanControl or LibreHardwareMonitor may use this driver too, and will be affected."), Loc.T("卸载", "Uninstall"))) Start("remove-driver");
        };
        service.Click += (_, _) =>
        {
            if (!SensorServiceStatus.ServiceInstalled) Start("enable-sensors");
            else if (controls.Confirm(Loc.T("停用传感器服务", "Turn off the sensor service"), Loc.T("会删除传感器服务及其文件，Windows 会请求管理员确认。PawnIO 驱动不受影响。",
                "Removes the sensor service and its files; Windows asks an administrator to confirm. PawnIO is left as it is."), Loc.T("停用", "Turn off"))) Start("disable-sensors");
        };
        Window? window = null;
        void Activated(object? sender, EventArgs args) => Refresh(read: true);
        body.Loaded += (_, _) =>
        {
            if (Window.GetWindow(body) is { } owner) { window = owner; owner.Activated += Activated; }
            Refresh(read: true);
        };
        body.Unloaded += (_, _) =>
        {
            if (window is not null) window.Activated -= Activated;
            window = null;
            readGeneration++;
        };
        Refresh(read: false);
        return inline ? new Expander { Header = Loc.T("增强传感器与帧率", "Enhanced sensors and frame rates"), Content = body } : body;

        static StackPanel Pair(UIElement dot, UIElement state, UIElement action)
            => new() { Orientation = Orientation.Horizontal, Children = { dot, state, action } };
        static Ellipse Dot() => new() { Width = 7, Height = 7, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
        static Button Action() => new() { MinWidth = 64, Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        TextBlock Note(double font, string brush) => new() { FontSize = font, Foreground = controls.Brush(brush),
            TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };

        void Refresh(bool read)
        {
            int generation = ++readGeneration;
            var version = PawnIoVersion();
            bool installed = SensorServiceStatus.ServiceInstalled;
            driverState.Text = version is null ? Loc.T("未安装", "Not installed") : Loc.T("已安装", "Installed");
            driverDot.Fill = controls.Brush(version is null ? "SettingsTextTertiary" : "SettingsPositive");
            driver.Style = controls.Style(version is null ? "SettingsPrimaryButton" : "SettingsOutlineButton");
            driverDetail.Text = version is { Length: > 0 } ? Loc.T("版本 ", "Version ") + version : "";
            driverDetail.Visibility = driverDetail.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            driver.Content = version is null ? Loc.T("安装", "Install") : Loc.T("卸载", "Uninstall");
            AutomationProperties.SetName(driver, version is null ? Loc.T("安装 PawnIO", "Install PawnIO") : Loc.T("卸载 PawnIO", "Uninstall PawnIO"));
            service.Content = installed ? Loc.T("停用", "Turn off") : Loc.T("启用", "Turn on");
            service.Style = controls.Style(installed ? "SettingsOutlineButton" : "SettingsPrimaryButton");
            AutomationProperties.SetName(service, installed ? Loc.T("停用传感器服务", "Turn off the sensor service") : Loc.T("启用传感器服务", "Turn on the sensor service"));
            service.IsEnabled = installed || version is not null;
            serviceState.Text = installed ? version is null ? Loc.T("无法读数", "Not reading") : Loc.T("已启用", "On") : Loc.T("未启用", "Off");
            serviceDot.Fill = controls.Brush(installed ? version is null ? "SettingsCaution" : "SettingsPositive" : "SettingsTextTertiary");
            serviceDetail.Text = version is not null ? "" : installed ? Loc.T("PawnIO 未安装", "PawnIO is not installed") :
                Loc.T("需要先安装 PawnIO", "Install PawnIO first");
            serviceDetail.Visibility = serviceDetail.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            readingRow.Visibility = installed ? Visibility.Visible : Visibility.Collapsed;
            if (read && installed && !_disposed && _context is { } context && !context.Lifetime.IsCancellationRequested)
            {
                reading.Text = Loc.T("读取中…", "Reading…");
                context.Track(Read());
                async Task Read()
                {
                    var report = await Task.Run(ReadSensors);
                    if (!body.IsLoaded || generation != readGeneration || context.Lifetime.IsCancellationRequested) return;
                    reading.Text = ReadingText(report);
                }
            }
        }

        void Start(string operation)
        {
            if (_disposed || _setupRunning || _context is not { } context) return;
            var lifetime = context.Lifetime;
            if (lifetime.IsCancellationRequested) return;
            _setupRunning = true;
            body.IsEnabled = false;
            status.Visibility = Visibility.Visible;
            status.Text = Loc.T("正在处理…", "Working…");
            context.Track(RunAsync());
            async Task RunAsync()
            {
                try
                {
                    using var helper = context.OpenExternalFile("helpers/BrimDeck.Monitor.Setup.exe");
                    if (helper is null)
                    {
                        status.Text = Loc.T("请安装发行版监控包以使用设置工具。", "Install the release monitor package to use its setup tool.");
                        return;
                    }
                    var start = new ProcessStartInfo(helper.Name) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
                    start.ArgumentList.Add(operation);
                    using var process = Process.Start(start) ?? throw new IOException("Could not start the monitor setup tool.");
                    var error = process.StandardError.ReadToEndAsync();
                    // Keep the verified executable leased until the user's operation ends. Uninstall waits for this tracked task.
                    await process.WaitForExitAsync();
                    var detail = (await error).Trim();
                    SensorServiceStatus.Changed();
                    if (lifetime.IsCancellationRequested) return;
                    status.Text = process.ExitCode == 0
                        ? operation == "grant-frame-access" ? Loc.T("下次登录后生效。", "Takes effect at your next sign-in.") : Loc.T("已完成。", "Done.")
                        : detail.Length > 0 ? detail : Loc.T($"设置失败（{process.ExitCode}）。", $"Setup failed ({process.ExitCode}).");
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    if (!lifetime.IsCancellationRequested) status.Text = error.Message;
                }
                finally
                {
                    _setupRunning = false;
                    if (!lifetime.IsCancellationRequested) { body.IsEnabled = true; Refresh(read: true); }
                }
            }
        }
    }

    private static string? PawnIoVersion()
    {
        try
        {
            using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO");
            return key is null ? null : key.GetValue("DisplayVersion") as string ?? "";
        }
        catch (Exception error) when (error is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return null; }
    }

    private static string ReadingText(SensorReport? report)
    {
        if (report is null) return Loc.T("服务没有响应", "The service did not answer");
        if (report.Version < SensorReport.CurrentVersion) return Loc.T("服务版本较旧，请停用后重新启用", "The service is out of date: turn it off and on again");
        return report.Status switch
        {
            SensorStatus.NoDriver => Loc.T("PawnIO 驱动未运行", "The PawnIO driver is not running"),
            SensorStatus.NoModule => Loc.T("缺少 PawnIO 模块，请停用后重新启用", "PawnIO's modules are missing: turn it off and on again"),
            SensorStatus.Unsupported => Loc.T("不支持此处理器", "This processor is not supported"),
            SensorStatus.Failed => Loc.T("读取失败", "Could not read"),
            _ => string.Join(" · ", new[]
            {
                report.Package is { } celsius ? "CPU " + Temperatures.Format(celsius) + "°C" : null,
                report.PackageWatts is { } watts ? PowerFormat.Watts(watts) + " W" : null,
                report.Cores.Count > 0 ? (report.CoresAreCcds ? "CCD " : Loc.T("核心 ", "cores ")) + Temperatures.Format(report.Cores.Min()) + "–" + Temperatures.Format(report.Cores.Max()) + "°C" : null
            }.Where(part => part is not null)) is { Length: > 0 } text ? text : Loc.T("处理器没有给出读数", "The processor gave no reading")
        };
    }
}
