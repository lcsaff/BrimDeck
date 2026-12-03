using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Windows.Shell;
using BrimDeck.Core;
using BrimDeck.Core.Agents;
using BrimDeck.Core.Notices;
using BrimDeck.DesktopContracts;
using BrimDeck.PluginContracts;
using Path=System.Windows.Shapes.Path;
namespace BrimDeck.Agent;
internal sealed partial class AgentSettingsView:StackPanel
{
 private FontFamily SettingsPanelFont=>_request.Controls?.Font(UiFontRole.Panel)??_request.PanelFont;
 private readonly DesktopViewRequest _request;private readonly IPluginContext _context;private readonly AgentPlugin _agents;private readonly Func<string> _brim;private readonly IDesktopNoticeSettingsData? _noticeData;private DeckSettings _settings;private int _page=AgentsSettingsPage;private readonly HashSet<Popup> _shownPopups=[];private readonly HashSet<Window> _dialogs=[];
 private Panel Target=>this;private Panel _content=>this;private DeckSettings S=>_settings;private AgentSettingsPalette _palette=>new(_request.Controls?.IsDark??true);private string TextPrimary=>_palette.Primary;private string TextSecondary=>_palette.Secondary;private string TextTertiary=>_palette.Tertiary;private string Inset=>_palette.Inset;
 internal AgentSettingsView(DesktopViewRequest request,IPluginContext context,AgentPlugin agents,Func<string> brim,IDesktopNoticeSettingsData? noticeData){_request=request;_context=context;_agents=agents;_brim=brim;_noticeData=noticeData;_settings=request.Options.Deserialize<DeckSettings>()??new();AgentHookState=harness=>AgentHookFiles.State(harness,AgentPaths.Current(),BrimFile);AgentBrimPresent=()=>File.Exists(BrimFile);AgentHookChange=(harness,on)=>on?AgentHookFiles.Install(harness,AgentPaths.Current(),BrimFile):AgentHookFiles.Uninstall(harness,AgentPaths.Current());Unloaded+=(_,_)=>{foreach(var popup in _shownPopups.ToArray())popup.IsOpen=false;foreach(var dialog in _dialogs.ToArray())dialog.Close();};AgentsSettings();}
 private void ShowPage(int page){_page=page;Children.Clear();AgentsSettings();}
 private void Change(Action<DeckSettings> change)
 {
  if(_context.Lifetime.IsCancellationRequested)return;
  var before=Snapshot(S);var next=S.Copy();change(next);var after=Snapshot(next);
  string? profile=null;
  var values=_context.ReadSettings(profile) as JsonObject??new();
  foreach(var pair in after)if(!JsonNode.DeepEquals(pair.Value,before[pair.Key]))values[pair.Key]=pair.Value?.DeepClone();
  _context.WriteSettings(profile,values);_settings=next;
 }
 private JsonObject Snapshot(DeckSettings settings)
  => ((false?settings.PluginValues:settings.PluginGlobals)["brimdeck.agent"] as JsonObject)?.DeepClone().AsObject()??new JsonObject();

 private object FindResource(string key)=>_request.Controls?.Style(key)??new Style();
 private void Group(params FrameworkElement[] rows){var group=_request.Controls?.Group(rows);if(group is null){var stack=new StackPanel();foreach(var row in rows)stack.Children.Add(row);group=stack;}Target.Children.Add(group);}
 private void SectionTitle(string title,Func<string>? help=null)=>SectionTitle(title,null,help);
 private void SectionTitle(string title,FrameworkElement? action,Func<string>? help=null)
 {
  if(_request.Controls is{}ui){Target.Children.Add(ui.Section(title,action,help?.Invoke()));return;}
  var row=new Grid{Height=20,Margin=new Thickness(0,0,0,6)};row.Children.Add(new TextBlock{Text=title});
  if(action is not null){action.HorizontalAlignment=HorizontalAlignment.Right;row.Children.Add(action);}Target.Children.Add(row);
 }

 private TextBlock TextLine(string text,double size,string color,FontWeight? weight=null)=>new(){Text=text,FontSize=size,Foreground=UI.Brush(color),FontWeight=weight??FontWeights.Normal,FontFamily=SettingsPanelFont};
 private Button ActionButton(string text,Action action,bool primary=false){var button=new Button{Content=text};if(_request.Controls is{}ui)button.Style=ui.Style(primary?"SettingsPrimaryButton":"SettingsButton");button.Click+=(_,_)=>action();return button;}
 private static Path Stroke(string path,double width,double height,string color)=>new(){Data=Geometry.Parse(path),Width=width,Height=height,Stretch=Stretch.Fill,Stroke=UI.Brush(color),StrokeThickness=1.5,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round};
 private FrameworkElement HelpIcon(string title,Func<string> help,double size)=>_request.Controls?.HelpIcon(title,help(),size)??new TextBlock{Text="ⓘ",FontSize=size,Foreground=UI.Brush(TextTertiary),Margin=new Thickness(6,0,0,0),ToolTip=help(),VerticalAlignment=VerticalAlignment.Center};
 private Button ChevronButton(string name,Action action){var button=ActionButton("",action);button.Style=_request.Controls?.Style("SettingsGlyphButton");button.Content=Stroke("M 2,1 L 6,5 L 2,9",8,10,TextSecondary);button.Width=24;button.Height=24;AutomationProperties.SetName(button,name);return button;}
 private static void PointArrow(Button button,bool down){if(button.Content is FrameworkElement arrow){arrow.RenderTransformOrigin=new Point(.5,.5);arrow.RenderTransform=down?new RotateTransform(90):null;}}
 private Button RemoveButton(string name,Action remove){var button=ActionButton("",remove);button.Style=_request.Controls?.Style("SettingsGlyphButton");button.Content=Stroke("M 0,0 L 8,8 M 8,0 L 0,8",8,8,TextSecondary);button.Width=24;button.Height=26;AutomationProperties.SetName(button,Loc.T("移除 ","Remove ")+name);return button;}
 private Hyperlink InlineLink(string text,string url)
 {
  var link=new Hyperlink(new Run(text)){Foreground=UI.Brush(_palette.Link),TextDecorations=null,ToolTip=url,Cursor=System.Windows.Input.Cursors.Hand};
  void Underline()=>link.TextDecorations=link.IsMouseOver||link.IsKeyboardFocused?TextDecorations.Underline:null;
  link.MouseEnter+=(_,_)=>Underline();link.MouseLeave+=(_,_)=>Underline();
  link.GotKeyboardFocus+=(_,_)=>Underline();link.LostKeyboardFocus+=(_,_)=>Underline();
  link.Click+=(_,_)=>UI.OpenUrl(url);System.Windows.Automation.AutomationProperties.SetName(link,text.TrimEnd(' ','↗'));return link;
 }
    private void MailInput(Control input)
    {
        input.FontSize = 12.5; input.VerticalAlignment = VerticalAlignment.Center; input.VerticalContentAlignment = VerticalAlignment.Center;
        input.Padding = new Thickness(0); input.BorderThickness = new Thickness(0); input.Background = Brushes.Transparent;
        input.Foreground = UI.Brush(TextPrimary); input.FontFamily = SettingsPanelFont;
        if (input is TextBox box) { box.CaretBrush = UI.Brush(_palette.Accent); box.Style = (Style)FindResource("SettingsNumber"); box.TextAlignment = TextAlignment.Left; }
        if (input is PasswordBox password) password.CaretBrush = UI.Brush(_palette.Accent);
    }

    // The frame around a text input, holding the input with anything laid over it.
    private Border MailInputFrame(UIElement content)
    {
        var frame = new Border { Child = content, Height = 34, CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 0, 10, 0),
            Background = UI.Brush(_palette.Input), BorderBrush = UI.Brush(_palette.InputBorder), BorderThickness = new Thickness(1) };
        FieldFocus(frame, content, () => UI.Brush(_palette.InputBorder));
        return frame;
    }

    // Gray words in an empty input, saying what to put there; shown is asked again whenever the input changes.
    private TextBlock MailPlaceholder(string text)
    {
        var words = TextLine(text, 12.5, TextTertiary);
        words.IsHitTestVisible = false; words.VerticalAlignment = VerticalAlignment.Center; words.TextTrimming = TextTrimming.CharacterEllipsis;
        return words;
    }

    // A field of the window that adds a mailbox: its caption above a framed input, with a note at the caption's right ("选填") and
    // words in the input while it is empty, where given.
    private FrameworkElement MailField(string caption, TextBox input, string? note = null, string? placeholder = null)
    {
        var label = new DockPanel { Margin = new Thickness(0, 14, 0, 6) };
        if (note is not null)
        {
            var aside = TextLine(note, 12, TextTertiary); DockPanel.SetDock(aside, Dock.Right); aside.Margin = new Thickness(12, 0, 0, 0);
            label.Children.Add(aside);
        }
        label.Children.Add(TextLine(caption, 12, TextSecondary));
        AutomationProperties.SetName(input, caption);
        if (placeholder is not null) AutomationProperties.SetHelpText(input, placeholder);
        var content = new Grid();
        content.Children.Add(input);
        if (placeholder is not null)
        {
            var words = MailPlaceholder(placeholder);
            void Follow() => words.Visibility = input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            input.TextChanged += (_, _) => Follow(); Follow();
            content.Children.Insert(0, words);
        }
        MailInput(input);
        var field = new StackPanel(); field.Children.Add(label); field.Children.Add(MailInputFrame(content));
        return field;
    }

    // The code or password: hidden as typed, with a button that shows it. Read gives what was typed, either way.
    private sealed record SyncDialogShell(Window Window, StackPanel Body);

    // A code with the steps above it, a status under it and, when the next step is the user's, one button.

    // heading: a title row of the window's own in place of the title (the mail window's, with its back button and icon).
    private SyncDialogShell SyncDialog(string title, double width = 420, FrameworkElement? heading = null)
    {
        var dialog = new Window { Owner = Window.GetWindow(this), Title = title, Width = width, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, FontFamily = SettingsPanelFont,
            Background = UI.Brush(Surface), Foreground = UI.Brush(TextPrimary) };
        dialog.ResizeMode = ResizeMode.NoResize;
        TextOptions.SetTextFormattingMode(dialog, TextFormattingMode.Display);
        var body = new StackPanel();
        dialog.Content = SyncDialogFrame(title, body, dialog.Close, heading);
        return new(dialog, body);
    }

    // The window's content: the title with the close button at the top right (Esc closes too), and the body under them.
    private FrameworkElement SyncDialogFrame(string title, StackPanel body, Action close, FrameworkElement? heading = null)
    {
        var layout = new Grid();
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        if (heading is null)
        {
            var text = TextLine(title, 16, TextPrimary, FontWeights.SemiBold);
            text.Margin = new Thickness(24, 18, 56, 0); text.TextTrimming = TextTrimming.CharacterEllipsis;
            heading = text;
        }
        // A row of its own is centred on the close button.
        else { heading.Margin = new Thickness(24, 9, 56, 0); heading.MinHeight = 34; heading.VerticalAlignment = VerticalAlignment.Top; }
        layout.Children.Add(heading);
        var button = ActionButton("", close); button.Content = CaptionIcon("close"); button.Style = (Style)FindResource("SettingsCloseButton");
        button.Width = 32; button.Height = 32; button.Padding = new Thickness(0); button.Margin = new Thickness(0, 10, 10, 0);
        button.HorizontalAlignment = HorizontalAlignment.Right; button.VerticalAlignment = VerticalAlignment.Top; button.IsCancel = true;
        WindowChrome.SetIsHitTestVisibleInChrome(button, true); AutomationProperties.SetName(button, Loc.T("关闭", "Close"));
        layout.Children.Add(button);
        body.Margin = new Thickness(24, 16, 24, 24);
        Grid.SetRow(body, 1); layout.Children.Add(body);
        var frame = new Border { BorderThickness = new Thickness(1), Child = layout };
        frame.SetResourceReference(Border.BorderBrushProperty, "SettingsBorder");
        frame.SetResourceReference(Border.BackgroundProperty, "SettingsSurface");
        return frame;
    }

    private FrameworkElement SyncModes(string first, string second, Action<bool> chosen)
    {
        var options = new UniformGrid { Columns = 2 };
        foreach (var (label, second_) in new[] { (first, false), (second, true) })
        {
            var option = new RadioButton { Content = label, Style = (Style)FindResource("SettingsSegment"), GroupName = "SyncMode", IsChecked = !second_ };
            option.Checked += (_, _) => chosen(second_);
            options.Children.Add(option);
        }
        var segment = SegmentBorder(options); segment.Margin = new Thickness(0, 0, 0, 18);
        return segment;
    }

    // The code typed into a box, once it is complete.
    private Border NoticeSegments<T>(string title, string group, T selected, (T Value, string Label)[] options, Action<T> change, double width) where T : notnull
    {
        var strip = new UniformGrid { Columns = options.Length, Width = width };
        foreach (var option in options)
        {
            var choice = new RadioButton { Style = (Style)FindResource("SettingsSegment"), Content = option.Label, GroupName = group, IsChecked = EqualityComparer<T>.Default.Equals(option.Value, selected) };
            AutomationProperties.SetName(choice, title + " " + option.Label); choice.Checked += (_, _) => change(option.Value); strip.Children.Add(choice);
        }
        return SegmentBorder(strip);
    }

    private StackPanel LightSwatches(NoticeStyle style, Action<Action<NoticeStyle>> edit, string name, string title, string appColor)
    {
        var swatches = new StackPanel { Orientation = Orientation.Horizontal };
        var choices = new List<(string Value, string Label)> { ("", Loc.T("白色", "White")) };
        choices.AddRange(NoticeStyle.Swatches.Select(color => (color, ColorWord(color))));
        choices.Add((NoticeStyle.AppColor, appColor));
        foreach (var (value, label) in choices)
        {
            var swatch = new RadioButton { Style = (Style)FindResource("SettingsClockSwatch"), GroupName = "NoticeLight" + name, IsChecked = style.Color == value, ToolTip = label,
                Margin = new Thickness(swatches.Children.Count == 0 ? 0 : 6, 0, 0, 0) };
            swatch.Background = value switch
            {
                "" => UI.Brush("#F0F3F8"),
                NoticeStyle.AppColor => AppColorBrush(),
                _ => UI.Brush(value)
            };
            AutomationProperties.SetName(swatch, title + " " + label);
            string chosen = value;
            swatch.Checked += (_, _) => edit(s => s.Color = chosen);
            swatches.Children.Add(swatch);
        }
        return swatches;
    }

    // The application's color, which differs from one application to the next: the swatches' blue, purple, red and amber across
    // the dot, corner to corner.
    private static LinearGradientBrush AppColorBrush()
    {
        string[] colors = [NoticeStyle.Swatches[0], NoticeStyle.Swatches[4], NoticeStyle.Swatches[3], NoticeStyle.Swatches[2]];
        double[] offsets = [.08, .36, .64, .92];
        var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
        for (int i = 0; i < colors.Length; i++) brush.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(colors[i]), offsets[i]));
        brush.Freeze();
        return brush;
    }

    // The swatches' names, in NoticeStyle.Swatches' order.
    private static string ColorWord(string color) => Array.IndexOf(NoticeStyle.Swatches, color) switch
    {
        0 => Loc.T("蓝色", "Blue"), 1 => Loc.T("绿色", "Green"), 2 => Loc.T("琥珀色", "Amber"), 3 => Loc.T("红色", "Red"), _ => Loc.T("紫色", "Purple")
    };

    private Button MenuEntry(string name, string note, bool enabled, bool current)
    {
        var content = new DockPanel();
        if (note.Length > 0)
        {
            var hint = TextLine(note, 10.5, TextTertiary); hint.VerticalAlignment = VerticalAlignment.Center; hint.Margin = new Thickness(12, 0, 0, 0);
            DockPanel.SetDock(hint, Dock.Right); content.Children.Add(hint);
        }
        var label = TextLine(name, 12.5, enabled ? TextPrimary : TextSecondary, current ? FontWeights.SemiBold : FontWeights.Normal); label.VerticalAlignment = VerticalAlignment.Center;
        content.Children.Add(label);
        var item = ActionButton("", () => { }); item.Content = content; item.IsEnabled = enabled;
        item.HorizontalContentAlignment = HorizontalAlignment.Stretch; item.Padding = new Thickness(9, 6, 9, 6); item.Margin = new Thickness(0, 1, 0, 1);
        if (current) item.Background = UI.Brush(Inset);
        return item;
    }


}
