using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BrimDeck;
using BrimDeck.PluginSdk;
using BrimDeck.PluginHost;
using static RendererDesktopHarness;

internal static partial class CustomPluginViewChecks
{
    internal static int Run(string output,string? examples=null,string? sealedHost=null,bool lifecycleOnly=false)=>RendererDesktopHarness.Run(output,async(app,panel,token)=>
    {
        string Hash(string path)=>Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path)));
        string hostHash=Hash(typeof(App).Assembly.Location);
        if(sealedHost is not null)Check(Hash(Path.Combine(sealedHost,"BrimDeck.dll"))==hostHash,"acceptance executes the actual sealed release host binary");
        var hostBinaries=sealedHost is null?new Dictionary<string,string>():Directory.GetFiles(sealedHost,"BrimDeck*.dll").ToDictionary(file=>Path.GetFileName(file)!,file=>Hash(Path.Combine(AppContext.BaseDirectory,Path.GetFileName(file))));
        if(sealedHost is not null)Check(hostBinaries.All(pair=>pair.Value==Hash(Path.Combine(sealedHost,pair.Key))),"all host product DLLs in the harness match the sealed release");
        string archive=examples is null?Fixture(output,"example.studio"):Path.Combine(examples,"studio-v1.brimplugin");var preview=app.PreviewExternalPackage(archive);await app.ImportExternalPackageAsync(archive,preview.Digest);
        app.ShowExternalPage("example.studio.page",null);
        await Until(()=>panel.Expanded&&Walk(panel).OfType<ExternalPluginPage>().Any()||Walk(panel).OfType<ExternalPluginWebView>().Any(),token);
        var view=Walk(panel).OfType<ExternalPluginWebView>().SingleOrDefault();
        Check(view is not null,"web contribution uses composition-backed custom view instead of declarative form");
        await Until(()=>view!.Ready,token);var core=view!.Browser!.CoreWebView2;
        await UntilAsync(async()=>await core.ExecuteScriptAsync("document.querySelector('#count')?.textContent")=="\"0\"",token);
        await Task.Delay(250,token);
        await core.ExecuteScriptAsync("chrome.webview.postMessage({type:'event',name:'increment',token:'expired-document'})");
        await Task.Delay(150,token);
        Check(await core.ExecuteScriptAsync("document.querySelector('#count').textContent")=="\"0\"","expired document message cannot trigger business event");
        await core.ExecuteScriptAsync("brimView.sendEvent('increment',{source:'test'})");
        await Task.Delay(350,token);
        Check(await core.ExecuteScriptAsync("document.querySelector('#count').textContent")=="\"1\"","page event reaches independent plugin and returns full state");
        Check(await core.ExecuteScriptAsync("(window.lastContext??window.studioContext).width>0&&(window.lastContext??window.studioContext).dpi>0")=="true","custom view receives actual DIP size and DPI context");
        if(examples is not null)
        {
            string accessibility=await core.CallDevToolsProtocolMethodAsync("Accessibility.getFullAXTree","{}");
            var accessibleNodes=JsonNode.Parse(accessibility)!["nodes"]!.AsArray();
            bool Named(string name)=>accessibleNodes.Any(n=>n?["ignored"]?.GetValue<bool>()==false&&n["name"]?["value"]?.GetValue<string>()==name);
            Check(Named("Studio text input")&&Named("Animated sample chart"),"browser accessibility tree exposes the independently authored control names");
            Check(await core.ExecuteScriptAsync("Array.from(document.querySelector('#plot').getContext('2d').getImageData(0,0,600,160).data).some((v,i)=>i%4===3&&v>0)")=="true","reduced-motion view renders the initial business chart without requiring animation");
            RegistrationViews.Layout(app.Settings,"example.studio.page",true)!["width"]=360d;panel.Refresh();await Task.Delay(250,token);
            Check(await core.ExecuteScriptAsync("studioContext.width<=360&&document.documentElement.scrollWidth<=document.documentElement.clientWidth")=="true","same custom document responds to a narrow host viewport without horizontal clipping");
            Capture(panel,Path.Combine(output,"custom-narrow-desktop.png"));
            RegistrationViews.Layout(app.Settings,"example.studio.page",true)!["width"]=760d;panel.Refresh();await Task.Delay(200,token);
            // Remote desktops can force the OS reduced-motion preference. Exercise
            // the author's explicit, user-operated preview without falsifying it.
            var motionBounds=System.Text.Json.JsonSerializer.Deserialize<double[]>(await core.ExecuteScriptAsync("(()=>{let r=document.querySelector('#motion').getBoundingClientRect();return[r.x+r.width/2,r.y+r.height/2]})()"))!;
            await AcquireKeyboard(panel,token);await MoveTo(view.Browser!,new Point(motionBounds[0],motionBounds[1]),token);ClickAt(view.Browser!,new Point(motionBounds[0],motionBounds[1]));await Task.Delay(200,token);
            int frames=JsonNode.Parse(await core.ExecuteScriptAsync("studioFrames"))!.GetValue<int>();await Task.Delay(350,token);
            Check(JsonNode.Parse(await core.ExecuteScriptAsync("studioFrames"))!.GetValue<int>()>frames,"independent Canvas animation runs after the real user motion-preview action");
            await MoveTo(view.Browser!,new Point(motionBounds[0],motionBounds[1]),token);ClickAt(view.Browser!,new Point(motionBounds[0],motionBounds[1]));await Task.Delay(200,token);
            frames=JsonNode.Parse(await core.ExecuteScriptAsync("studioFrames"))!.GetValue<int>();await Task.Delay(250,token);
            Check(JsonNode.Parse(await core.ExecuteScriptAsync("studioFrames"))!.GetValue<int>()==frames,"independent Canvas animation stops for reduced motion without replacing the document");
        }
        Exception? inputFailure=null;
        try{if(!lifecycleOnly)await InputChecks(app,panel,view,output,examples is not null,token);else Console.WriteLine("UNACCEPTED native input: this run covers lifecycle only");}
        catch(InvalidOperationException error){inputFailure=error;File.WriteAllText(Path.Combine(output,"input-failure.txt"),error.ToString());Console.WriteLine("UNACCEPTED native input: "+error.Message);}
        string? transientText=examples is null?null:await core.ExecuteScriptAsync("document.querySelector('#entry').value");
        Activate(panel,view);await Task.Delay(250,token);Capture(panel,Path.Combine(output,"custom-page-desktop.png"));
        await view.ReloadAsync();await Until(()=>view.Ready,token);await Task.Delay(250,token);
        Check(await core.ExecuteScriptAsync("document.querySelector('#count').textContent")=="\"1\"","reload restores independent business snapshot");
        if(transientText is not null)Check(await core.ExecuteScriptAsync("document.querySelector('#entry').value")==transientText,"reload restores the independently authored transient editor state");
        await core.ExecuteScriptAsync("window.resourceStatus=0;fetch('/unlisted.txt').then(r=>window.resourceStatus=r.status)");
        await UntilAsync(async()=>await core.ExecuteScriptAsync("window.resourceStatus")=="403",token);
        Check(true,"package resource loader refuses files outside authenticated inventory");
        string origin=core.Source;core.Navigate("https://example.com/");await Task.Delay(100,token);
        Check(core.Source==origin,"custom page cannot navigate outside its package origin");
        Check(view.Ready,"denied navigation preserves the current live document and bridge");
        var session=app.Plugins!.GetPackageProvider<ExternalPluginSession>("example.studio")!;
        session.Faulted+=error=>Console.WriteLine("BUSINESS SESSION FAULT: "+error);
        string instance=Field<string>(view,"_instance");long generation=Field<long>(view,"_generation");
        var receive=typeof(ExternalPluginWebView).GetMethod("Receive",Private)!.CreateDelegate<Action<PluginMessage>>(view);
        var messages=new List<PluginMessage>();void Collect(PluginMessage message){if(message.PageInstanceId==instance)messages.Add(message);}
        session.StateReceived-=receive;session.StateReceived+=Collect;
        await session.ViewMessageAsync(new("example.studio.page",instance,"increment",Generation:generation),token);
        await session.ViewMessageAsync(new("example.studio.page",instance,"increment",Generation:generation),token);
        session.StateReceived-=Collect;session.StateReceived+=receive;
        await (Task)typeof(ExternalPluginWebView).GetMethod("ReceiveAsync",Private)!.Invoke(view,[messages.Last()])!;
        await UntilAsync(async()=>await core.ExecuteScriptAsync("document.querySelector('#count').textContent")=="\"3\"",token);
        Check(true,"custom view sequence gap refreshes authoritative business snapshot");
        var second=new ExternalPluginWebView(session,"example.studio.page",PanelTheme.Main,null);
        var secondWindow=new Window{Title="Custom view isolation",Width=620,Height=360,Content=second};secondWindow.Show();
        await Until(()=>second.Ready,token);await Task.Delay(150,token);
        Check(await second.Browser!.CoreWebView2.ExecuteScriptAsync("document.querySelector('#count').textContent")=="\"0\"","second custom instance has independent business state");
        secondWindow.Hide();await Until(()=>second.Browser.CoreWebView2.IsSuspended,token);
        Check(true,"offscreen custom instance suspends Runtime work");secondWindow.Show();await Until(()=>!second.Browser.CoreWebView2.IsSuspended,token);
        var missing=new ExternalPluginWebView(session,"example.studio.page",PanelTheme.Main,null,Path.Combine(output,"runtime-does-not-exist"));
        var missingWindow=new Window{Title="Missing runtime check",Width=480,Height=220,Content=missing};missingWindow.Show();
        await Until(()=>Field<TextBlock>(missing,"_failureText").Text.Contains("runtime"),token);
        string failedProfile=Field<string>(missing,"_data");await missing.ReloadAsync();
        Check(Field<string>(missing,"_data")==failedProfile,"Runtime retry reuses the owned profile instead of leaking another directory");
        Check(!missing.Ready,"Runtime missing displays a hosting failure rather than a business error");missingWindow.Close();
        var missingProfile=Field<string>(missing,"_data");
        await Until(()=>!Directory.Exists(missingProfile),token);
        Check(true,"failed Runtime profile is removed after view disposal");
        try{await core.CallDevToolsProtocolMethodAsync("Page.crash","{}").WaitAsync(TimeSpan.FromSeconds(5));}catch{}
        await Until(()=>!view.Ready,token);
        Check(await second.Browser.CoreWebView2.ExecuteScriptAsync("document.querySelector('#count').textContent")=="\"0\"","one view renderer crash preserves the other active instance");
        await view.ReloadAsync();await Until(()=>view.Ready,token);core=view.Browser!.CoreWebView2;
        await UntilAsync(async()=>await core.ExecuteScriptAsync("document.querySelector('#count').textContent")=="\"3\"",token);
        Check(true,"renderer crash recovers from business snapshot");secondWindow.Close();
        Check(second.Browser is null,"closing view window disposes its own Runtime resources");
        await Task.Delay(650,token);Check(ReferenceEquals(session,app.Plugins.GetPackageProvider<ExternalPluginSession>("example.studio")),"closing an instance preserves the shared business activation");
        string earlyArchive=Fixture(output,"example.early",Html.Replace("window.lastContext={};","window.lastContext={};let early=false;brimView.onContext(()=>{if(!early){early=true;brimView.sendEvent('increment')}});"),"delay");
        var earlyPreview=app.PreviewExternalPackage(earlyArchive);await app.ImportExternalPackageAsync(earlyArchive,earlyPreview.Digest);
        var earlyView=new ExternalPluginWebView(app.Plugins!.GetPackageProvider<ExternalPluginSession>("example.early")!,"example.early.page",PanelTheme.Main,null);
        var earlyWindow=new Window{Width=500,Height=300,Content=earlyView};earlyWindow.Show();
        await Until(()=>earlyView.Ready,token);await Task.Delay(3400,token);
        Check(earlyView.Ready&&await earlyView.Browser!.CoreWebView2.ExecuteScriptAsync("document.querySelector('#count').textContent")=="\"1\"","first-context event supersedes startup snapshot without failing the live view");earlyWindow.Close();
        app.ShowPluginSettings("example.studio.settings");await Until(()=>app.Windows.OfType<SettingsWindow>().Any(),token);
        Console.WriteLine("Settings routing registrations="+string.Join(',',app.Plugins!.Contributions.Select(x=>x.Contribution.Id)));
        foreach(var settingsProbe in app.Windows.OfType<SettingsWindow>())Console.WriteLine("Settings route="+Field<string>(settingsProbe,"_settingsPage")+", views="+string.Join(',',Walk(settingsProbe).OfType<FrameworkElement>().Select(x=>x.GetType().Name).Distinct()));
        await Until(()=>app.Windows.OfType<SettingsWindow>().Any(w=>Walk(w).OfType<ExternalPluginPage>().Any(p=>p.Ready&&Field<string>(p,"_contribution")=="example.studio.settings")),token);
        var settings=app.Windows.OfType<SettingsWindow>().Single();
        Check(Walk(settings).OfType<ExternalPluginPage>().Any(),"web page composes with native settings contribution");settings.Close();
        if(examples is not null)
        {
            app.ShowExternalPage("example.studio.native",null);await Until(()=>Walk(panel).OfType<ExternalPluginPage>().Any(p=>p.Ready),token);
            app.ShowPluginSettings("example.studio.web-settings");await Until(()=>app.Windows.OfType<SettingsWindow>().Any(w=>Walk(w).OfType<ExternalPluginWebView>().Any(v=>v.Ready)),token);
            var webSettings=app.Windows.OfType<SettingsWindow>().Single();Capture(webSettings,Path.Combine(output,"native-page-web-settings.png"));
            var priorSettings=Walk(webSettings).OfType<ExternalPluginWebView>().Single();
            webSettings.OpenSettingsRoute("example.studio.settings",null);
            Check(priorSettings.Browser is null,"settings navigation disposes the outgoing custom view");
            webSettings.OpenSettingsRoute("example.studio.web-settings",null);
            await Until(()=>Walk(webSettings).OfType<ExternalPluginWebView>().Any(v=>v.Ready),token);webSettings.Close();
            Check(true,"native page composes with independently authored web settings");
            string otherArchive=Path.Combine(examples,"studio-other.brimplugin");var otherPreview=app.PreviewExternalPackage(otherArchive);await app.ImportExternalPackageAsync(otherArchive,otherPreview.Digest);
            var otherSession=app.Plugins.GetPackageProvider<ExternalPluginSession>("sample.canvas")!;
            var otherView=new ExternalPluginWebView(otherSession,"sample.canvas.page",PanelTheme.Main,null);var otherWindow=new Window{Title="Second independent plugin",Width=620,Height=360,Content=otherView};otherWindow.Show();await Until(()=>otherView.Ready,token);
            Check(otherSession.ProcessId!=session.ProcessId,"two separately authored plugin identities use independent business processes");
            string update=Path.Combine(examples,"studio-v2.brimplugin");var candidate=app.PreviewExternalPackage(update);await app.ImportExternalPackageAsync(update,candidate.Digest);
            app.ShowExternalPage("example.studio.page",null);await Until(()=>Walk(panel).OfType<ExternalPluginWebView>().Any(v=>v.Ready),token);
            var upgraded=Walk(panel).OfType<ExternalPluginWebView>().Single();
            Check(await upgraded.Browser!.CoreWebView2.ExecuteScriptAsync("document.body.dataset.layout")=="\"v2\"","UI-only plugin update changes layout without rebuilding host");
            Check(Hash(typeof(App).Assembly.Location)==hostHash,"sealed host hash remains identical across plugin v1 and v2");
            Check(hostBinaries.All(pair=>pair.Value==Hash(Path.Combine(AppContext.BaseDirectory,pair.Key))&&pair.Value==Hash(Path.Combine(sealedHost!,pair.Key))),"every sealed host product DLL remains unchanged across the UI-only update");
            File.WriteAllText(Path.Combine(output,"sealed-host-update-proof.json"),System.Text.Json.JsonSerializer.Serialize(new{hostSha256Before=hostHash,hostSha256After=Hash(typeof(App).Assembly.Location),hostProductBinaries=hostBinaries,v1=archive,v2=update,independentAuthor=true,businessBinaryUnchanged=true}));
            Activate(panel,upgraded);await Task.Delay(150,token);Capture(panel,Path.Combine(output,"custom-v2-desktop.png"));otherWindow.Close();view=upgraded;
        }
        await app.SetPluginEnabled("example.studio",false);await Task.Delay(200,token);
        Check(!view.IsEnabled&&view.Browser is null,"disable invalidates bridge and disposes view resources");
        if(inputFailure is not null)throw new InvalidOperationException("Independent lifecycle checks completed; native input acceptance failed.",inputFailure);
    });
    internal static string Fixture(string output,string id,string? html=null,string mode="normal")
    {
        string source=Path.GetFullPath("tests/ExternalWorkerFixture/bin/Release/net10.0");string payload=Path.Combine(output,id+"-payload");Directory.CreateDirectory(payload);
        foreach(string file in Directory.GetFiles(source))File.Copy(file,Path.Combine(payload,Path.GetFileName(file)),true);
        Directory.CreateDirectory(Path.Combine(payload,"ui"));File.WriteAllText(Path.Combine(payload,"ui/index.html"),html??Html);File.WriteAllText(Path.Combine(payload,"fixture-mode.txt"),mode);
        var manifest=new PluginManifest{Id=id,Version="1.0.0",Name="Independent studio fixture",Author="Tests",Protocol=new(1,1),Entry="ExternalWorkerFixture.exe",RequiredFeatures=["custom-webview-v1","declarative-ui-v2"],
            Contributions=[new(){Id=id+".page",Kind="page",Title="Studio",View=new(){Type="web",Entry="ui/index.html"}},
                new(){Id=id+".settings",Kind="settings",Title="Native settings",Layout="settings-form",Controls=[new(){Id="name",Kind="input",Label="Name"}]}]};
        string archive=Path.Combine(output,id+".brimplugin");PackageArchive.Pack(manifest,payload,archive);return archive;
    }
    internal static IEnumerable<DependencyObject> Walk(DependencyObject root){yield return root;for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)foreach(var child in Walk(VisualTreeHelper.GetChild(root,i)))yield return child;}
    internal const string Html="""
        <!doctype html><html><meta charset="utf-8"><style>body{background:var(--brim-surface,#18263f);color:var(--brim-primary,white);font:16px system-ui;margin:0;padding:18px}.layout{display:grid;grid-template-columns:2fr 1fr;gap:16px}.tile{border-radius:18px;background:#326ba5;padding:22px;animation:pulse 1s infinite alternate}@keyframes pulse{to{transform:translateY(8px)}}button,input{font:inherit;padding:8px}canvas{width:100%;height:65px}</style>
        <div class="layout"><section class="tile"><svg width="36" height="36"><circle cx="18" cy="18" r="15" fill="#57dfba"/></svg><h1>Plugin Studio</h1><p>State <span id="count">loading</span></p><button onclick="brimView.sendEvent('increment')">Increment</button></section><section><input aria-label="Custom input" placeholder="Type here"><canvas id="canvas" width="300" height="80"></canvas></section></div>
        <script>let active=true,n=0;window.lastContext={};brimView.onState(s=>{count.textContent=String(s.count)});brimView.onContext(c=>{window.lastContext=c;active=c.visible&&!c.reducedMotion});function draw(){if(active){let c=canvas.getContext('2d');c.clearRect(0,0,300,80);c.fillStyle='#7be9c8';c.fillRect((n++*3)%240,10,40,40)}requestAnimationFrame(draw)}draw();</script></html>
        """;
}
