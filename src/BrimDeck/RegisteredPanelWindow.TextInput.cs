using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.Native;

namespace BrimDeck;

internal sealed partial class RegisteredPanelWindow
{
    private IntPtr _typingPrevious;
    internal void BeginPageTyping(Control box)
    {
        if(!Expanded||_settingsPreview||Window.GetWindow(box)!=this||HasOpenPopup(_shell.Stage)||ContextMenu?.IsOpen==true)return;
        if(!CanUsePageInput(box)&&!box.IsDescendantOf(_shell.ToolbarHost))return;
        var foreground=PasteInput.Foreground;
        if(PasteInput.IsOther(foreground))_typingPrevious=foreground;
        Activate();
        // The composition control's own mouse handler focuses its native controller
        // and the clicked DOM element. Re-focusing it afterwards resets that target.
        if(box is Microsoft.Web.WebView2.Wpf.WebView2CompositionControl)return;
        Dispatcher.BeginInvoke(DispatcherPriority.Input,()=>
        {
            if(!Expanded||Window.GetWindow(box)!=this)return;
            box.Focus();Keyboard.Focus(box);
            if(box is TextBox text)text.CaretIndex=text.Text.Length;
        });
    }
    internal void EndPageTyping()
    {
        if(_keyboard.Holding){Dispatcher.BeginInvoke(DispatcherPriority.Input,FocusOwnedNavigation);return;}
        Keyboard.ClearFocus();
        var previous=_typingPrevious;_typingPrevious=IntPtr.Zero;
        if(IsActive&&PasteInput.IsOther(previous))PasteInput.Activate(previous);
    }
    internal Rect? CollapsedScreenBounds()
    {
        if(RenderStyle!=CompactStyle.Capsule)return null;
        var geometry=Geometry(Settings,CompactStyle.Capsule);
        var box=geometry.Frame.ToScreen(geometry.Shape.Surface);
        return new Rect(geometry.Bounds.Left+box.X*geometry.Dpi,geometry.Bounds.Top+box.Y*geometry.Dpi,box.Width*geometry.Dpi,box.Height*geometry.Dpi);
    }
}
