using BrimDeck.Core;
using BrimDeck.DesktopContracts;

namespace BrimDeck.Usage;

internal sealed partial class UsagePage:IDesktopViewState
{
    private sealed record ViewState(int Days,int ApplicationPage,bool Details,UsageDateRange? Range,DateTime? HistoryStart,
        ProviderId[] Apps,ProviderId[] KnownApps,KeyValuePair<Guid,int>[] QuotaPages,double Scroll,bool Cost,bool Hourly,bool Chart);
    public object CaptureViewState()=>new ViewState(_days,_applicationPage,_details,_customRange,_historyStart,
        [.._modelApps],[.._knownModelApps],[.._quotaPages],_modelScroll?.VerticalOffset??_modelScrollOffset,_trendCost,_trendHourly,_modelChart);
    public void RestoreViewState(object? value)
    {
        if(value is not ViewState state)return;
        _days=state.Days;_applicationPage=state.ApplicationPage;_details=state.Details;_customRange=state.Range;_historyStart=state.HistoryStart;
        _modelApps.Clear();_modelApps.UnionWith(state.Apps);_knownModelApps.Clear();_knownModelApps.UnionWith(state.KnownApps);
        _quotaPages.Clear();foreach(var pair in state.QuotaPages)_quotaPages[pair.Key]=pair.Value;
        _modelScrollOffset=state.Scroll;_trendCost=state.Cost;_trendHourly=state.Hourly;_modelChart=state.Chart;
        _usageBuilt=null;_bodyTop=double.NaN;
        // ArrangePage runs after mounting, when inherited toolbar resources are available.
    }
}
