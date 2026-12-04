using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using BrimDeck.PluginSdk;
using Microsoft.Web.WebView2.Core;

namespace BrimDeck;

internal sealed partial class ExternalPluginWebView
{
    internal static string CssColor(string value)=>value.Length==9&&value[0]=='#'?"#"+value[3..]+value[1..3]:value;
    private void Message(object? sender,CoreWebView2WebMessageReceivedEventArgs args)
    {
        if(_disposed||!_ready||!Owns(args.Source))return;
        try
        {
            string json=args.WebMessageAsJson;
            if(Encoding.UTF8.GetByteCount(json)>PluginLimits.MessageBytes-4096)return;
            var message=JsonNode.Parse(json,documentOptions:new(){MaxDepth=24}) as JsonObject;
            switch(message?["type"]?.GetValue<string>())
            {
                case "ready":PostContext();_=RefreshAsync();break;
                case "transient" when message["token"]?.GetValue<string>()==_documentToken:if(Encoding.UTF8.GetByteCount(json)<64*1024)_transient=message["payload"]?.DeepClone();break;
                case "event" when IsLoaded&&IsVisible&&message["token"]?.GetValue<string>()==_documentToken:
                    if(_pendingEvents>=64)return;
                    _=SendEventAsync(message["name"]?.GetValue<string>()??"",message["payload"]?.DeepClone(),true);break;
            }
        }
        catch{ /* Malformed page data is rejected without echoing document content into diagnostics. */ }
    }
    private async Task SendEventAsync(string name,JsonNode? payload,bool business)
    {
        if(_disposed)return;_pendingEvents++;
        try
        {
            await _events.WaitAsync(_lifetime.Token);
            try
            {
                if(_disposed)return;if(business)_generation++;
                // A retiring view revokes delivery and its queued events. Let an already
                // sent business request finish: cancelling it can retire the shared process.
                var reply=await _session.ViewMessageAsync(new(_contribution,_instance,name,payload,_generation));
                if(!_disposed&&reply.Generation==_generation&&reply.Sequence>=_sequence){_sequence=reply.Sequence;PostState(reply.Payload);}
            }
            finally{_events.Release();}
        }
        catch(OperationCanceledException){}
        catch(PluginException error){if(!_disposed)ShowFailure(error.Code);}
        catch{if(!_disposed)ShowFailure("plugin-view-event-failed");}
        finally{_pendingEvents--;}
    }
    private async Task RefreshAsync()
    {
        if(_disposed||!_ready||_refreshing)return;_refreshing=true;
        long generation=_generation;
        try
        {
            var reply=await _session.ViewMessageAsync(new(_contribution,_instance,"snapshot",Generation:generation));
            if(!_disposed&&generation==_generation&&reply.Sequence>=_sequence){_sequence=reply.Sequence;PostState(reply.Payload);}
        }
        catch(OperationCanceledException){}
        catch{if(!_disposed&&generation==_generation)ShowFailure("plugin-view-snapshot-failed");}
        finally
        {
            _refreshing=false;var queued=_queued.OrderBy(m=>m.Sequence).ToArray();_queued.Clear();
            foreach(var message in queued)await ReceiveAsync(message);
            if(_needsRefresh&&!_disposed){_needsRefresh=false;await RefreshAsync();}
        }
    }
    private void Receive(PluginMessage message){if(message.Type=="view-state"&&message.PageInstanceId==_instance)Dispatcher.InvokeAsync(async()=>await ReceiveAsync(message));}
    private async Task ReceiveAsync(PluginMessage message)
    {
        if(_disposed||message.PageInstanceId!=_instance||message.Generation!=_generation||message.Sequence<=_sequence)return;
        if(_refreshing){if(_queued.Count<256)_queued.Add(message);else _needsRefresh=true;return;}
        if(message.Sequence!=_sequence+1){await RefreshAsync();return;}
        _sequence=message.Sequence;PostState(message.Payload);
    }
    private void PostState(JsonNode? state)
    {if(!_disposed&&_ready&&_web?.CoreWebView2 is{} core)core.PostWebMessageAsJson(new JsonObject{["type"]="state",["state"]=state?.DeepClone(),["sequence"]=_sequence,["generation"]=_generation}.ToJsonString(PluginJson.Options));}
    private void PostContext()
    {
        if(_disposed||!_ready||_web?.CoreWebView2 is not{} core)return;
        var dpi=VisualTreeHelper.GetDpi(this);var app=Application.Current as App;
        var context=new JsonObject{["documentToken"]=_documentToken,["width"]=ActualWidth,["height"]=ActualHeight,["dpi"]=dpi.PixelsPerInchX,
            ["visible"]=IsLoaded&&IsVisible,["focused"]=IsKeyboardFocusWithin||_web is System.Windows.Interop.IKeyboardInputSink sink&&sink.HasFocusWithin(),["language"]=app?.Settings.Language??"",
            ["reducedMotion"]=!SystemParameters.ClientAreaAnimation||app?.Settings.Animations==false,
            ["fontFamily"]=TextElement.GetFontFamily(this).Source,["fontSize"]=14,
            ["colors"]=new JsonObject{["primary"]=CssColor(_palette?.Primary??_look.Primary),["secondary"]=CssColor(_palette?.Secondary??_look.Secondary),["surface"]=CssColor(_palette?.Surface??_look.Hex("surface")),["accent"]=CssColor(_palette?.Accent??_look.Accent)},
            ["inputOwnership"]=new JsonObject{["tab"]="view",["copy"]="view",["escape"]=Window.GetWindow(this)is RegisteredPanelWindow?"host":"view"},["viewState"]=_transient?.DeepClone()};
        core.PostWebMessageAsJson(new JsonObject{["type"]="context",["context"]=context}.ToJsonString(PluginJson.Options));
    }
    private static string BridgeScript
    {
        get
        {
            using var stream=typeof(ExternalPluginWebView).Assembly.GetManifestResourceStream("BrimDeck.PluginViewBridge.js") ?? throw new InvalidOperationException("Missing public view bridge.");
            using var reader=new System.IO.StreamReader(stream);
            return reader.ReadToEnd();
        }
    }
}
