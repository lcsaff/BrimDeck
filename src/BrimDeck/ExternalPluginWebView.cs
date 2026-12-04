using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using BrimDeck.PluginHost;
using BrimDeck.PluginSdk;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace BrimDeck;

internal interface IExternalPluginView { void UpdatePresentation(PanelLook? look, SettingsPalette? settingsPalette = null); }

internal sealed partial class ExternalPluginWebView : Grid, IExternalPluginView, IDisposable
{
    private readonly ExternalPluginSession _session;
    private readonly string _contribution, _instance = Guid.NewGuid().ToString("N"), _origin, _entry;
    private readonly string? _runtimeFolder;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly SemaphoreSlim _events = new(1);
    private readonly StackPanel _failure = new() { Margin = new Thickness(18), Visibility = Visibility.Collapsed };
    private readonly TextBlock _failureText = new() { TextWrapping = TextWrapping.Wrap };
    private WebView2CompositionControl? _web;
    private CoreWebView2Environment? _environment;
    private string? _data;
    private PanelLook _look;
    private SettingsPalette? _palette;
    private long _generation, _sequence;
    private int _epoch, _pendingEvents;
    private bool _disposed, _initializing, _refreshing, _ready, _needsRefresh;
    private Window? _owner;
    private JsonNode? _transient;
    private string _documentToken=Guid.NewGuid().ToString("N");
    private readonly List<PluginMessage> _queued = [];
    internal bool Ready => _ready;
    internal WebView2CompositionControl? Browser => _web;

    internal ExternalPluginWebView(ExternalPluginSession session, string contribution, PanelLook look, SettingsPalette? palette,string? runtimeFolder=null)
    {
        _runtimeFolder=runtimeFolder;
        _session=session;_contribution=contribution;_look=look;_palette=palette;
        var declaration=session.Manifest.Contributions.Single(c=>c.Id==contribution);
        _entry=declaration.View?.Entry ?? throw new PluginException("invalid-manifest","Missing custom view entry.");
        _origin="https://p"+Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(session.Manifest.Id)))[..24]+".brimview.invalid/";
        ClipToBounds=true;MinHeight=160;
        AutomationProperties.SetAutomationId(this,contribution);AutomationProperties.SetName(this,declaration.Title);
        var retry=new Button{Content=BrimDeck.Core.Loc.T("重新加载界面","Reload view"),HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,12,0,0)};
        AutomationProperties.SetAutomationId(retry,"plugin.view.reload");retry.Click+=async(_,_)=>await ReloadAsync();
        _failure.Children.Add(_failureText);_failure.Children.Add(retry);Children.Add(_failure);
        _session.StateReceived+=Receive;_session.Stopped+=Stopped;
        Loaded+=async(_,_)=>{var owner=Window.GetWindow(this);if(!ReferenceEquals(owner,_owner)){if(_owner is not null)_owner.Closed-=OwnerClosed;_owner=owner;if(owner is not null)owner.Closed+=OwnerClosed;}await InitializeAsync();await VisibilityAsync();};
        Unloaded+=async(_,_)=>await VisibilityAsync();
        IsVisibleChanged+=async(_,_)=>{if(IsLoaded)await VisibilityAsync();};
        SizeChanged+=(_,_)=>PostContext();
        GotKeyboardFocus+=(_,_)=>PostContext();LostKeyboardFocus+=(_,_)=>PostContext();
        UpdatePresentation(look,palette);
    }
    public void UpdatePresentation(PanelLook? look,SettingsPalette? settingsPalette=null)
    {if(look is not null)_look=look;_palette=settingsPalette;_failureText.Foreground=UI.Brush(_palette?.Primary??_look.Primary);PostContext();}
    protected override void OnDpiChanged(DpiScale oldDpi,DpiScale newDpi){base.OnDpiChanged(oldDpi,newDpi);PostContext();}

    private async Task InitializeAsync()
    {
        if(_disposed||_initializing||_web is not null)return;
        _initializing=true;int epoch=++_epoch;
        try
        {
            // Each view gets an ephemeral, isolated browser profile; constructing standard pages never enters here.
            _data??=Directory.CreateTempSubdirectory("brimdeck-view-"+_session.Manifest.Id+"-").FullName;
            _environment=await CoreWebView2Environment.CreateAsync(_runtimeFolder,_data);
            if(_disposed||epoch!=_epoch)return;
            if(!Version.TryParse(_environment.BrowserVersionString.Split(' ')[0],out var runtime)||runtime<new Version(158,0,4370,45))
                throw new PluginException("webview2-runtime-unsupported","WebView2 Runtime 158.0.4370.45 or newer is required.");
            var web=new WebView2CompositionControl{DefaultBackgroundColor=System.Drawing.Color.Transparent};_web=web;
            Children.Insert(0,web);
            web.PreviewMouseLeftButtonDown+=(_,_)=>{if(Window.GetWindow(this)is RegisteredPanelWindow panel&&(!panel.IsActive||!web.IsKeyboardFocusWithin))panel.BeginPageTyping(web);};
            web.GotKeyboardFocus+=(_,_)=>PostContext();
            // The native controller raises WPF focus events, without necessarily
            // changing Keyboard.FocusedElement in the transparent host window.
            web.GotFocus+=(_,_)=>PostContext();web.LostFocus+=(_,_)=>PostContext();
            // CompositionControl forwards the wheel to its document before raising
            // the WPF event. Consume the bubble so the shell cannot also change pages.
            web.MouseWheel+=(_,args)=>args.Handled=true;
            await web.EnsureCoreWebView2Async(_environment);
            if(_disposed||epoch!=_epoch)return;
            var core=web.CoreWebView2;
            core.Settings.AreHostObjectsAllowed=false;core.Settings.AreDefaultScriptDialogsEnabled=false;
            core.Settings.AreDefaultContextMenusEnabled=false;core.Settings.AreDevToolsEnabled=false;core.Settings.AreBrowserAcceleratorKeysEnabled=false;
            core.PermissionRequested+=(_,args)=>args.State=CoreWebView2PermissionState.Deny;
            core.NewWindowRequested+=(_,args)=>args.Handled=true;
            core.DownloadStarting+=(_,args)=>args.Cancel=true;
            core.NavigationStarting+=(_,args)=>{if(!Owns(args.Uri)){args.Cancel=true;return;}_documentToken=Guid.NewGuid().ToString("N");_ready=false;};
            core.ProcessFailed+=(_,args)=>ShowFailure("view-runtime-process-failed",args.ProcessFailedKind==CoreWebView2ProcessFailedKind.BrowserProcessExited);
            core.WebMessageReceived+=Message;
            core.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
            core.WebResourceRequested+=Resource;
            await core.AddScriptToExecuteOnDocumentCreatedAsync(BridgeScript);
            core.NavigationCompleted+=async(_,args)=>
            {
                if(_disposed)return;
                if(!args.IsSuccess){if(args.WebErrorStatus!=CoreWebView2WebErrorStatus.OperationCanceled)ShowFailure("view-navigation-failed");return;}
                _ready=true;_failure.Visibility=Visibility.Collapsed;web.Visibility=Visibility.Visible;
                PostContext();await RefreshAsync();await VisibilityAsync();
            };
            core.Navigate(_origin+string.Join('/',_entry.Split('/').Select(Uri.EscapeDataString)));
        }
        catch(Exception error){if(!_disposed)ShowFailure(error is WebView2RuntimeNotFoundException?"webview2-runtime-missing":error is PluginException fault?fault.Code:"view-runtime-unavailable",true);}
        finally{_initializing=false;if(_disposed)CleanupData();}
    }
    private bool Owns(string uri)=>Uri.TryCreate(uri,UriKind.Absolute,out var value)&&value.Scheme=="https"&&value.GetLeftPart(UriPartial.Authority)+"/"==_origin;
    private void Resource(object? sender,CoreWebView2WebResourceRequestedEventArgs args)
    {
        if(_disposed||_environment is null)return;
        try
        {
            if(!Owns(args.Request.Uri))throw new PluginException("view-resource-denied","External resource denied.");
            string relative=Uri.UnescapeDataString(new Uri(args.Request.Uri).AbsolutePath.TrimStart('/'));PackagePath.Validate(relative);
            if(!_session.Manifest.Files.TryGetValue(relative,out var inventory))throw new PluginException("view-resource-denied","Resource is not in this package version.");
            string mime=Path.GetExtension(relative).ToLowerInvariant() switch {".html"or".htm"=>"text/html; charset=utf-8",".js"or".mjs"=>"text/javascript; charset=utf-8",".css"=>"text/css; charset=utf-8",".json"=>"application/json",".svg"=>"image/svg+xml",".png"=>"image/png",".jpg"or".jpeg"=>"image/jpeg",".webp"=>"image/webp",".gif"=>"image/gif",".woff2"=>"font/woff2",".woff"=>"font/woff",".txt"=>"text/plain; charset=utf-8",_=>throw new PluginException("view-resource-denied","Unsupported web resource.")};
            string root=Path.TrimEndingDirectorySeparator(Path.GetFullPath(_session.PackageDirectory));
            string path=Path.GetFullPath(Path.Combine(root,relative.Replace('/',Path.DirectorySeparatorChar)));
            if(!path.StartsWith(root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new PluginException("view-resource-denied","Resource outside package.");
            for(string? current=path;current is not null&&current.Length>=root.Length;current=Path.GetDirectoryName(current))
                if((File.GetAttributes(current)&FileAttributes.ReparsePoint)!=0)throw new PluginException("view-resource-denied","Linked resource denied.");
            var bytes=File.ReadAllBytes(path);
            if(bytes.LongLength!=inventory.Length||Convert.ToHexStringLower(SHA256.HashData(bytes))!=inventory.Sha256)throw new PluginException("view-resource-changed","Resource does not match this package version.");
            args.Response=_environment.CreateWebResourceResponse(new MemoryStream(bytes),200,"OK","Content-Type: "+mime+"\r\nCache-Control: no-store\r\nContent-Security-Policy: default-src 'self'; script-src 'self' 'unsafe-inline'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; font-src 'self'; connect-src 'self'; frame-src 'none'; object-src 'none'; base-uri 'self'\r\nX-Content-Type-Options: nosniff");
        }
        catch{args.Response=_environment.CreateWebResourceResponse(new MemoryStream(),403,"Forbidden","Cache-Control: no-store");}
    }
    private void ShowFailure(string category,bool recreate=false)
    {
        if(_disposed)return;_ready=false;
        _failureText.Text=BrimDeck.Core.Loc.T("插件界面承载错误：","Plugin view hosting error: ")+category;
        _failure.Visibility=Visibility.Visible;
        if(_web is{} web)web.Visibility=Visibility.Collapsed;
        if(recreate){_web?.Dispose();if(_web is{} prior)Children.Remove(prior);_web=null;}
    }
    internal async Task ReloadAsync()
    {
        if(_disposed)return;
        if(_web?.CoreWebView2 is{} core)
        {try{_ready=false;core.Reload();return;}catch{_web.Dispose();Children.Remove(_web);_web=null;}}
        await InitializeAsync();
    }
    private async Task VisibilityAsync()
    {
        if(_disposed||_web?.CoreWebView2 is not{} core)return;
        try
        {
            bool visible=IsLoaded&&IsVisible;
            if(visible){core.Resume();PostContext();if(_ready)await SendEventAsync("visible",null,false);}
            else
            {
                PostContext();
                if(_ready)await SendEventAsync("hidden",null,false);
                if(!IsLoaded||!IsVisible)await core.TrySuspendAsync();
            }
        }
        catch{if(!_disposed)ShowFailure("view-visibility-failed");}
    }
    private void Stopped()=>Dispatcher.InvokeAsync(Dispose);
    private void OwnerClosed(object? sender,EventArgs args)=>Dispose();
    public void Dispose()
    {
        if(_disposed)return;_disposed=true;_epoch++;_ready=false;
        _lifetime.Cancel();_session.StateReceived-=Receive;_session.Stopped-=Stopped;_= _session.ReleaseViewAsync(_instance);
        if(_owner is not null)_owner.Closed-=OwnerClosed;_owner=null;
        _web?.Dispose();_web=null;Children.Clear();IsEnabled=false;
        CleanupData();
        _lifetime.Dispose();
    }
    private void CleanupData()
    {
        string? data=_data;
        if(data is not null&&Path.GetFullPath(data).StartsWith(Path.Combine(Path.GetTempPath(),"brimdeck-view-"+_session.Manifest.Id+"-"),StringComparison.OrdinalIgnoreCase))
            _=Task.Run(async()=>{for(int i=0;i<20;i++){try{if(Directory.Exists(data)&&(File.GetAttributes(data)&FileAttributes.ReparsePoint)==0)Directory.Delete(data,true);return;}catch(IOException){await Task.Delay(250);}catch(UnauthorizedAccessException){await Task.Delay(250);}}});
    }
}
