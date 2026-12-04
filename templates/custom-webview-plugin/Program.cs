using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using BrimDeck.PluginSdk;

await PluginProcess.RunAsync(new Studio());

sealed class Studio : PluginBase
{
    private PluginContext _host = null!;
    private readonly ConcurrentDictionary<string,int> _counts = new();
    private readonly ConcurrentDictionary<string,string> _inputs = new();
    public override Task InitializeAsync(PluginContext context,CancellationToken cancellation) { _host=context;return Task.CompletedTask; }
    public override async Task ViewAsync(PluginViewEvent view,CancellationToken cancellation)
    {
        if(view.Event=="closed"){_counts.TryRemove(view.ViewInstanceId,out _);return;}
        int count=_counts.GetOrAdd(view.ViewInstanceId,0);
        if(view.Event=="increment")count=_counts.AddOrUpdate(view.ViewInstanceId,1,(_,old)=>old+1);
        await _host.UpdateViewAsync(view.ViewInstanceId,view.Generation,new JsonObject { ["count"]=count,["contribution"]=view.ContributionId,
            ["points"]=new JsonArray(12,28,19,42,35,58,46) },cancellation);
    }
    public override async Task PageAsync(PluginPageEvent page,CancellationToken cancellation)
    {
        if(page.ControlId=="input"&&page.Event=="edit")_inputs[page.PageInstanceId]=page.Value??"";
        await _host.UpdateAsync(page.PageInstanceId,page.Generation,[new("output",_inputs.GetValueOrDefault(page.PageInstanceId,"Native controls can coexist with a custom view."))],cancellation);
    }
}
