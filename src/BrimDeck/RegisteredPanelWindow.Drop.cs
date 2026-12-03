using System.Windows;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;
using BrimDeck.PluginContracts;
namespace BrimDeck;
internal sealed partial class RegisteredPanelWindow
{
    private IDesktopPageDrop? _dropTarget;
    private string? _dropPage,_dropPrevious;
    private bool _dropWasExpanded,_transientPageSelection;
    private DispatcherTimer? _dropLeaveTimer;
    private void InitializeDropRouting()
    {
        _shell.HoverZone.AllowDrop=true;
        _shell.HoverZone.PreviewDragEnter+=RouteDragOver;
        _shell.HoverZone.PreviewDragOver+=RouteDragOver;
        _shell.HoverZone.PreviewDragLeave+=(_,_)=>
        {
            if(_dropTarget is null)return;
            _dropTarget.LeaveDrop();
            _dropLeaveTimer??=new DispatcherTimer(DispatcherPriority.Input,Dispatcher){Interval=TimeSpan.FromMilliseconds(150)};
            _dropLeaveTimer.Tick-=DropLeft;_dropLeaveTimer.Tick+=DropLeft;
            _dropLeaveTimer.Stop();_dropLeaveTimer.Start();
        };
        _shell.HoverZone.PreviewDrop+=(_,args)=>
        {
            if(_dropTarget is null || !Expanded || _page!=_dropPage)return;
            var target=_dropTarget;
            ClearDropRoute();
            args.Effects=DragDropEffects.Copy;args.Handled=true;
            target.CompleteDrop(args.Data,args.OriginalSource as DependencyObject);
        };
        Closed+=(_,_)=>ClearDropRoute();
    }
    private void RouteDragOver(object sender,DragEventArgs args)
    {
        if(_suppressed || _settingsPreview || _app.Plugins is not {} runtime)return;
        _dropLeaveTimer?.Stop();
        var accepted=Entries(ContributionKind.Page).FirstOrDefault(entry=>
        {
            try {return runtime.GetProvider<IDesktopDropContribution>(entry.Contribution.Id,entry.Activation)
                    ?.AcceptsDrop(entry.Contribution.Id,args.Data,Settings)==true;}
            catch(Exception error) when(error is not OutOfMemoryException){_app.LogDesktopFailure(error);return false;}
        });
        if(accepted is null)return;
        string id=accepted.Contribution.Id;
        if(_dropTarget is null || _dropPage!=id)
        {
            if(_dropTarget is not null){_dropTarget.LeaveDrop();ClearDropRoute();}
            _dropPrevious=_page;_dropWasExpanded=Expanded;_dropPage=id;
            SelectTransientPage(id);
            _dropTarget=_viewElements.GetValueOrDefault(id) as IDesktopPageDrop;
            if(_dropTarget is null){ClearDropRoute();return;}
        }
        _dropTarget.EnterDrop(opened:!_dropWasExpanded);
        args.Effects=DragDropEffects.Copy;
        // Keep the page's own category DragOver routing alive; it owns highlights.
    }
    private void DropLeft(object? sender,EventArgs args)
    {
        _dropLeaveTimer?.Stop();
        if(_dropTarget is null)return;
        string? previous=_dropPrevious,id=_dropPage;
        bool wasExpanded=_dropWasExpanded;
        ClearDropRoute();
        if(_page!=id)return;
        if(wasExpanded && Expanded && previous is not null && previous!=id)SelectTransientPage(previous);
        else if(!wasExpanded && Expanded && !PointerInsidePanel)SetExpanded(false);
    }
    private void ClearDropRoute()
    { _dropLeaveTimer?.Stop();_dropTarget=null;_dropPage=_dropPrevious=null;_dropWasExpanded=false; }
    private void SelectTransientPage(string id)
    {
        if(Expanded)
        {
            if(_page!=id){ActivePageInteraction?.Flush();KeepLeavingPage();}
            _page=id;RefreshContributions();return;
        }
        _requestedPage=id;_transientPageSelection=true;
        try {ApplyInteraction(_interaction.Open(PanelOpenSource.Programmatic));}
        finally {_transientPageSelection=false;}
    }
}
