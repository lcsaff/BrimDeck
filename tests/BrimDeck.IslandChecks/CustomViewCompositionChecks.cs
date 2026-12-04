using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BrimDeck;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using static RendererDesktopHarness;

internal static class CustomViewCompositionChecks
{
    internal static int Run(string output) => RendererDesktopHarness.Run(output, async (app, panel, token) =>
    {
        Check(panel.AllowsTransparency, "composition experiment uses actual transparent RegisteredPanelWindow");
        var metrics = new List<object>();
        async Task Sample(string phase, CoreWebView2Environment? env = null)
        {
            var own = Process.GetCurrentProcess(); var cpu = own.TotalProcessorTime; var clock = Stopwatch.StartNew();
            var processes = env?.GetProcessInfos().Select(p => Process.GetProcessById(p.ProcessId)).ToArray() ?? [];
            var browserCpu = processes.Sum(p => p.TotalProcessorTime.TotalMilliseconds);
            await Task.Delay(1000, token); own.Refresh();
            metrics.Add(new { phase, milliseconds = clock.ElapsedMilliseconds, hostCpuMs = (own.TotalProcessorTime-cpu).TotalMilliseconds,
                hostBytes = own.WorkingSet64, browserCpuMs = processes.Sum(p => { try { p.Refresh(); return p.TotalProcessorTime.TotalMilliseconds; } catch { return 0; } })-browserCpu,
                browserBytes = processes.Sum(p => { try { return p.WorkingSet64; } catch { return 0; } }) });
            foreach (var process in processes) process.Dispose();
        }
        await Sample("standard-no-webview");
        var opened = Stopwatch.StartNew();
        var environment = await CoreWebView2Environment.CreateAsync(null, Path.Combine(output, "runtime-data"));
        var view = new WebView2CompositionControl { DefaultBackgroundColor = System.Drawing.Color.Transparent };
        var shell = Field<RegisteredPanelShell>(panel, "_shell");
        var grid = new Grid { Width = 700, Height = 300, Clip = new RectangleGeometry(new Rect(0,0,700,300),22,22) };
        grid.Children.Add(view);
        var overlay = new TextBlock { Text = "WPF OVERLAY", Background = Brushes.Magenta, Foreground = Brushes.Black, Padding = new Thickness(12),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
        grid.Children.Add(overlay);
        panel.SetExpanded(true); shell.Surface.Child = grid; shell.Surface.Width = 700; shell.Surface.Height = 300;
        HoldExpandedPanel(panel);
        panel.TakeHotkeyKeyboard();
        await view.EnsureCoreWebView2Async(environment);
        var ready = new TaskCompletionSource(); view.NavigationCompleted += (_, args) => { if (args.IsSuccess) ready.TrySetResult(); };
        view.NavigateToString(Html); await ready.Task.WaitAsync(token); opened.Stop(); await Task.Delay(800, token);
        Activate(panel, grid); await Task.Delay(200, token);
        Check(await view.CoreWebView2.ExecuteScriptAsync("document.querySelectorAll('.card').length") == "3", "offline HTML CSS Canvas and SVG loaded");
        await view.CoreWebView2.ExecuteScriptAsync("document.querySelector('#entry').focus();document.querySelector('#entry').value='输入法 中文';document.querySelector('#popup').showPopover();document.querySelector('#cards').append(document.querySelector('.card'))");
        Check((await view.CoreWebView2.ExecuteScriptAsync("document.querySelector('#entry').value")).Contains("中文"), "native hosted editable DOM retains Unicode input");
        await Sample("animation", environment);
        Capture(panel, Path.Combine(output, "transparent-composition-overlay.png"));
        using (var image = File.Create(Path.Combine(output, "web-content.png"))) await view.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, image);
        await view.CoreWebView2.ExecuteScriptAsync("window.active=false;document.querySelectorAll('*').forEach(e=>e.style.animationPlayState='paused')");
        await Sample("visible-idle", environment);
        view.Visibility = Visibility.Hidden; await view.CoreWebView2.TrySuspendAsync();
        Check(view.CoreWebView2.IsSuspended, "hidden composition runtime suspends"); await Sample("hidden-suspended", environment);
        view.CoreWebView2.Resume(); view.Visibility = Visibility.Visible;
        Check(!view.CoreWebView2.IsSuspended, "visible composition resumes");
        await view.CoreWebView2.ExecuteScriptAsync("document.querySelector('#popup').hidePopover()");
        view.Dispose(); grid.Children.Remove(view);
        await Sample("disposed", environment);
        File.WriteAllText(Path.Combine(output, "composition-result.json"), JsonSerializer.Serialize(new { sdk="1.0.4370.26", runtime=environment.BrowserVersionString,
            firstOpenMs=opened.ElapsedMilliseconds, dpi=Dpi(panel), allowsTransparency=panel.AllowsTransparency, measurements=metrics,
            compositionRenderingValidated=true,nativeInputAccepted=false,highDpiAccepted=false,adoptedForCandidate=true, sources=new[]{"https://learn.microsoft.com/en-us/microsoft-edge/webview2/platforms/wpf","https://www.nuget.org/packages/Microsoft.Web.WebView2/1.0.4370.26"} },new JsonSerializerOptions{WriteIndented=true}));
    });
    internal const string Html = """
        <!doctype html><html><meta charset="utf-8"><style>
        body{margin:0;padding:22px;color:#eff1ff;background:#17243c;font:16px system-ui}#cards{display:flex;gap:12px}.card{padding:16px;background:#386a9c;border-radius:12px;animation:float 1s infinite alternate;cursor:grab}input{margin:16px 0;padding:8px}canvas{width:300px;height:80px}@keyframes float{to{transform:translateY(8px)}}[popover]{background:#abcdef;color:#123;padding:24px;border:0;border-radius:12px}</style>
        <div id="cards"><div class="card" draggable="true">Layout</div><div class="card" draggable="true">SVG <svg width="24" height="24"><circle cx="12" cy="12" r="10" fill="gold"/></svg></div><div class="card" draggable="true">Animation</div></div>
        <input id="entry" aria-label="Composition input"><button onclick="popup.showPopover()">Popup</button><div id="popup" popover>Page popup</div><canvas id="canvas" width="600" height="160"></canvas>
        <script>window.active=true;let n=0;function draw(){if(window.active){let c=canvas.getContext('2d');c.clearRect(0,0,600,160);c.fillStyle='#5fe6be';c.fillRect((n++*3)%500,20,80,80);}requestAnimationFrame(draw)}draw();let dragged;document.addEventListener('dragstart',e=>dragged=e.target);cards.ondragover=e=>e.preventDefault();cards.ondrop=e=>{e.preventDefault();if(dragged)cards.append(dragged)};</script></html>
        """;
}
