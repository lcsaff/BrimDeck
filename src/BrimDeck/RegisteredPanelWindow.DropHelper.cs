using System.Windows;
using System.Windows.Interop;
using BrimDeck.DesktopContracts;
using BrimDeck.Native;
using BrimDeck.PluginContracts;

namespace BrimDeck;

// The original elevated-process OLE relay. Acceptance and drop handling remain package-owned.
internal sealed partial class RegisteredPanelWindow
{
    private bool _ownPress,_forwardTried;
    private DropRelay.Forward? _forward;
    private DataObject? _helperDrag;
    private void InitializeDropHelper()
    {
        PreviewMouseDown+=(_,_)=>_ownPress=true;
        Closed+=(_,_)=>{if(_app.DropHelper is {} helper&&ReferenceEquals(helper.Owner,this))helper.Hide();};
    }
    private bool TakesExternalFiles=>_app.Plugins is {} runtime&&Entries(ContributionKind.Page).Any(entry=>
    {
        try{return runtime.GetProvider<IDesktopDropContribution>(entry.Contribution.Id,entry.Activation)?.AcceptsExternalFiles(entry.Contribution.Id,Settings)==true;}
        catch(Exception error) when(error is not OutOfMemoryException){_app.LogDesktopFailure(error);return false;}
    });
    private void TrackDropHelper(Point cursor,bool tracking=true)
    {
        if(_app.DropHelper is not {Ready:true} helper)return;
        bool held=PasteInput.KeyDown(0x01)||PasteInput.KeyDown(0x02);
        if(!held)_ownPress=false;
        Rect zone=Rect.Empty;
        if(tracking&&_shell.HoverZone.IsVisible&&PresentationSource.FromVisual(_shell.HoverZone) is not null)
            zone=new Rect(_shell.HoverZone.PointToScreen(new Point()),_shell.HoverZone.PointToScreen(new Point(_shell.HoverZone.ActualWidth,_shell.HoverZone.ActualHeight)));
        bool wanted=tracking&&held&&!_ownPress&&!Settings.ClickThrough&&Behavior!=Core.WindowBehavior.PassThrough
            &&TakesExternalFiles&&!zone.IsEmpty&&zone.Contains(cursor);
        if(wanted)helper.Show(this,zone);
        else if(ReferenceEquals(helper.Owner,this))helper.Hide();
    }
    internal void HelperDrag(string[] message)
    {
        if(_app.DropHelper is not {} helper)return;
        if(!_forwardTried)
        {
            _forwardTried=true;
            var handle=new WindowInteropHelper(this).Handle;
            if(handle!=IntPtr.Zero)_forward=DropRelay.Forward.For(handle);
        }
        if(_forward is not {} forward)return;
        const int copy=(int)DragDropEffects.Copy;
        switch(message)
        {
            case ["enter",var keys,var x,var y,..var paths] when ReadHelperPoint(keys,x,y,out int state,out long point)&&paths.Length>0:
                _helperDrag=new DataObject(DataFormats.FileDrop,paths);helper.Effect(forward.Enter(_helperDrag,state,point,copy));break;
            case ["over",var keys,var x,var y] when _helperDrag is not null&&ReadHelperPoint(keys,x,y,out int state,out long point):
                helper.Effect(forward.Over(state,point,copy));break;
            case ["leave"] when _helperDrag is not null:
                _helperDrag=null;forward.Leave();break;
            case ["drop",var keys,var x,var y,..var paths] when ReadHelperPoint(keys,x,y,out int state,out long point)&&paths.Length>0:
                _helperDrag=null;forward.Drop(new DataObject(DataFormats.FileDrop,paths),state,point,copy);break;
        }
    }
    private static bool ReadHelperPoint(string keys,string x,string y,out int state,out long point)
    {
        point=0;
        if(!int.TryParse(keys,out state)||!int.TryParse(x,out int left)||!int.TryParse(y,out int top))return false;
        point=Core.HelperLine.Point(left,top);return true;
    }
}
