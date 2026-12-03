using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Automation;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;
namespace BrimDeck.Usage;
public sealed partial class UsagePlugin
{
    private sealed class SourceOperation:IDisposable
    {
        private readonly TaskCompletionSource _done=new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal Task Completed=>_done.Task;
        public void Dispose()=>_done.TrySetResult();
    }
    private SourceOperation BeginSourceOperation()
    {var activity=new SourceOperation();_context.Track(activity.Completed);return activity;}
    private T TrackSourceTask<T>(T work) where T:Task{_context.Track(work);return work;}
    private async Task RefreshSettingsSource()
    {
        if(_environment is not{} environment||Lifetime.IsCancellationRequested)return;
        var readings=await CollectAsync(environment.Settings(),null,null,false);
        if(!Lifetime.IsCancellationRequested)LastSeen.Save(readings,environment.Settings());
    }
    private sealed partial class UsageSourceSettings
    {
        private readonly UsagePlugin _owner;
        private readonly UsageEnvironment _environment;
        private readonly IDesktopSettingsControls _controls;
        private readonly Action<Action<JsonObject>> _update;
        private readonly Guid _id;
        private DeckSettings S=>_environment.Settings();
        private System.Windows.Threading.Dispatcher Dispatcher=>_environment.Dispatcher;
        private string Hex(string key)=>_controls.Brush(key) is SolidColorBrush color?color.Color.ToString():"#808080";
        private string TextPrimary=>Hex("SettingsTextPrimary");private string TextSecondary=>Hex("SettingsTextSecondary");private string TextTertiary=>Hex("SettingsTextTertiary");
        internal sealed record Palette(bool Dark,string Primary,string Input,string InputBorder,string Border,string Accent,string UiFont);
        private Palette _palette=>new(_controls.IsDark,TextPrimary,Hex("SettingsInput"),Hex("SettingsInputBorder"),Hex("SettingsBorder"),Hex("SettingsAccent"),S.UiFont);
        private CancellationTokenSource? _sourceTestCancellation;
        internal UsageSourceSettings(UsagePlugin owner,UsageEnvironment environment,IDesktopSettingsControls controls,Guid id,Action<Action<JsonObject>> update)
        {_owner=owner;_environment=environment;_controls=controls;_id=id;_update=update;}
        internal FrameworkElement? Build(AppEntry entry)
        {
            var view=SourceDetails(entry);
            if(view is not null)view.Margin=new Thickness(0);
            if(view is not null)view.Unloaded+=(_,_)=>_sourceTestCancellation?.Cancel();
            return view;
        }
        internal FrameworkElement Qoder(ProviderId source)=>QoderTokenDetails(source);
        private void Change(Action<DeckSettings> change)
        {
            var current=S.Copy();var before=JsonSerializer.SerializeToNode(current.Entry(_id))!.AsObject();change(current);
            var after=JsonSerializer.SerializeToNode(current.Entry(_id))!.AsObject();
            _update(row=>{foreach(var (key,value) in after)if(!JsonNode.DeepEquals(before[key],value))row[key]=value?.DeepClone();});
        }
        internal static Brush Brush(string color)=>new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        private TextBlock TextLine(string text,double size,string color,FontWeight? weight=null)=>new(){Text=text,FontSize=size,Foreground=Brush(color),FontWeight=weight??FontWeights.Normal,FontFamily=_controls.Font(UiFontRole.Panel)};
        private object FindResource(string key)=>_controls.Style(key);
        private static Grid AppColumns()=>UsageAppColumns();
        private Button ActionButton(string text,Action action){var button=new Button{Content=text,Style=_controls.Style("SettingsButton")};button.Click+=(_,_)=>action();return button;}
        private void SaveStatus(string text,bool error=false)=>_controls.Status(text,error);
        private void FieldFocus(Border frame,UIElement input,Func<Brush> rest)=>_controls.FieldFocus(frame,input,rest);
        private FrameworkElement HelpIcon(string title,Func<string> help,double size=14)=>_controls.HelpIcon(title,help(),size);
        private FrameworkElement SmallHelp(string title,Func<string> help)=>_controls.SmallHelp(title,help());
        private System.Windows.Documents.Hyperlink InlineLink(string text,string url)
        {
            var link=new System.Windows.Documents.Hyperlink(new System.Windows.Documents.Run(text)){Foreground=Brush(_controls.IsDark?"#88B0EE":"#2374DE"),TextDecorations=null,ToolTip=url,Cursor=System.Windows.Input.Cursors.Hand};
            void Underline()=>link.TextDecorations=link.IsMouseOver||link.IsKeyboardFocused?TextDecorations.Underline:null;
            link.MouseEnter+=(_,_)=>Underline();link.MouseLeave+=(_,_)=>Underline();link.GotKeyboardFocus+=(_,_)=>Underline();link.LostKeyboardFocus+=(_,_)=>Underline();
            link.Click+=(_,_)=>OpenBrowser(url);AutomationProperties.SetName(link,text.TrimEnd(' ','↗'));return link;
        }
        private Button GlyphButton(string data,double width,double height,string label,Action action)
        {
            var icon=new Path{Data=Geometry.Parse(data),Width=width,Height=height,Stretch=Stretch.Fill,Stroke=Brush(TextSecondary),StrokeThickness=1.3,RenderTransformOrigin=new(.5,.5)};
            icon.SetBinding(Shape.StrokeProperty,new System.Windows.Data.Binding("Foreground"){RelativeSource=new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor,typeof(Button),1)});
            var button=new Button{Content=icon,Style=_controls.Style("SettingsGlyphButton"),ToolTip=label};AutomationProperties.SetName(button,label);button.Click+=(_,_)=>action();return button;
        }
    }
}
