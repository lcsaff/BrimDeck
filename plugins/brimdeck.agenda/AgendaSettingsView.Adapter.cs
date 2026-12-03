using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Automation;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;
namespace BrimDeck.Agenda;
internal sealed partial class AgendaSettingsView
{
    private readonly IAgendaDesktop _plugin;
    private readonly IAgendaViewHost _host;
    private readonly IDesktopSettingsControls _controls;
    private readonly Func<DeckSettings> _read;
    private readonly Action<Action<DeckSettings>> _write;
    private readonly Action<string> _openSettings;
    private readonly StackPanel _content=new();
    private DeckSettings S=>_read();
    private string Hex(string key)=>_controls.Brush(key) is SolidColorBrush brush?brush.Color.ToString():"#808080";
    private string TextPrimary=>Hex("SettingsTextPrimary");private string TextSecondary=>Hex("SettingsTextSecondary");private string TextTertiary=>Hex("SettingsTextTertiary");
    private static Brush Brush(string color)=>new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
    private TextBlock TextLine(string text,double size,string color,FontWeight? weight=null)=>new(){Text=text,FontSize=size,Foreground=Brush(color),FontFamily=_controls.Font(UiFontRole.Panel),FontWeight=weight??FontWeights.Normal};
    internal AgendaSettingsView(IAgendaDesktop plugin,IAgendaViewHost host,IDesktopSettingsControls controls,Func<DeckSettings> read,Action<Action<DeckSettings>> write,Action<string> open)
    {_plugin=plugin;_host=host;_controls=controls;_read=read;_write=write;_openSettings=open;}
    internal FrameworkElement Build(){_content.Children.Clear();AgendaSettings();return _content;}
    private void Change(Action<DeckSettings> change)=>_write(change);
    private void SaveStatus(string text,bool error=false)=>_controls.Status(text,error);
    private void ShowPage(int page){if(page==AgendaSettingsPage)Build();else _openSettings(page==1?"settings.appearance":"settings.expanded");}
    private Button ActionButton(string text,Action action){var button=new Button{Content=text,Style=_controls.Style("SettingsButton")};button.Click+=(_,_)=>action();return button;}
    private void SectionTitle(string title,FrameworkElement? action=null,Func<string>? help=null)
    {
        _content.Children.Add(_controls.Section(title,action,help?.Invoke()));
    }
    private void Group(params FrameworkElement[] rows)=>_content.Children.Add(_controls.Group(rows));
    private FrameworkElement Row(string title,FrameworkElement control,TextBlock? subtitle=null,Func<string>? help=null)
    {
        if(subtitle is not null)return _controls.Row(title,control,subtitle,help?.Invoke());
        return help is null?_controls.Row(title,control):_controls.Row(title,control,help());
    }
    private FrameworkElement MusicChoice<T>(string title,T value,(T Value,string Label)[] choices,Action<T> change,double width=292,string? help=null)where T:notnull
        =>_controls.Segments(title,value,choices,change,"agenda."+title,width,help);
    private FrameworkElement Toggle(string title,bool value,Action<bool> change,string? help=null)=>help is null?_controls.Toggle(title,value,change):_controls.Toggle(title,value,change,help);
    private Border SegmentBorder(FrameworkElement child)=>_controls.SegmentBorder(child);
    private ComboBox ProfileCombo(string title,IReadOnlyList<string> options,int selected,Action<int> chosen,double width=200)
    {
        var box=new ComboBox{Width=width,Style=_controls.Style("SettingsCombo"),ItemsSource=options.ToList(),SelectedIndex=Math.Clamp(selected,0,options.Count-1)};
        AutomationProperties.SetName(box,title);_controls.StylePopup(box);int last=box.SelectedIndex;
        box.SelectionChanged+=(_,_)=>{if(box.SelectedIndex<0||box.SelectedIndex==last)return;last=box.SelectedIndex;chosen(last);};return box;
    }
    private static void OpenFolder(string folder,string? selected)
    {var info=new System.Diagnostics.ProcessStartInfo("explorer.exe"){UseShellExecute=true};info.ArgumentList.Add(selected is null?folder:"/select,"+selected);System.Diagnostics.Process.Start(info);}
}
