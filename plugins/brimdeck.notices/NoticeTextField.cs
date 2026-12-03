using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using BrimDeck.DesktopContracts;

namespace BrimDeck.Notices;

// The original AgendaFields text template, shared by the notice reply and question fields.
internal static class NoticeTextField
{
    internal static TextBox Box(IPanelControls ui,double size=12.5,bool ring=true)
    {
        var frame=new FrameworkElementFactory(typeof(Border),"Frame");
        frame.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(Control.BackgroundProperty));
        frame.SetValue(Border.BorderBrushProperty,new TemplateBindingExtension(Control.BorderBrushProperty));
        frame.SetValue(Border.BorderThicknessProperty,new TemplateBindingExtension(Control.BorderThicknessProperty));
        frame.SetValue(Border.CornerRadiusProperty,new CornerRadius(ui.Corner(8)));
        var host=new FrameworkElementFactory(typeof(ScrollViewer),"PART_ContentHost");
        host.SetValue(FrameworkElement.VerticalAlignmentProperty,new TemplateBindingExtension(Control.VerticalContentAlignmentProperty));
        host.SetValue(ScrollViewer.FocusableProperty,false);frame.AppendChild(host);
        var box=new TextBox {Template=new ControlTemplate(typeof(TextBox)){VisualTree=frame},FontFamily=ui.PanelFont,FontSize=size,
            Foreground=ui.Brush(ui.Primary),CaretBrush=ui.Brush(ui.Primary),SelectionBrush=ui.Brush(ui.Accent),Background=Brushes.Transparent,
            BorderBrush=Brushes.Transparent,BorderThickness=new Thickness(0),Padding=new Thickness(0),VerticalContentAlignment=VerticalAlignment.Center,FocusVisualStyle=null};
        InputMethod.SetIsInputMethodEnabled(box,true);
        if(ring)
        {
            box.BorderThickness=new Thickness(1.5);
            box.GotKeyboardFocus+=(_,_)=>box.BorderBrush=ui.Brush(ui.Accent);
            box.LostKeyboardFocus+=(_,_)=>box.BorderBrush=Brushes.Transparent;
        }
        return box;
    }
    internal static TextBox Hint(TextBox box,string label,IPanelControls ui)=>new SilentHint
    {
        Template=box.Template,Text=label,FontFamily=box.FontFamily,FontSize=box.FontSize,FontWeight=box.FontWeight,
        Foreground=ui.Brush(ui.Tertiary),Background=Brushes.Transparent,BorderBrush=Brushes.Transparent,BorderThickness=box.BorderThickness,
        Padding=box.Padding,Margin=box.Margin,VerticalContentAlignment=box.VerticalContentAlignment,TextAlignment=box.TextAlignment,
        IsReadOnly=true,Focusable=false,IsTabStop=false,IsHitTestVisible=false,IsUndoEnabled=false
    };
    private sealed class SilentHint:TextBox
    {
        protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer()=>null!;
    }
}
