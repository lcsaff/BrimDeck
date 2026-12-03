using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Data;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;
namespace BrimDeck.Usage;
public sealed partial class UsagePlugin
{
    private FrameworkElement UsageOffPeakDetails(AppEntry entry,UsageEnvironment environment,DesktopViewRequest request,IDesktopSettingsControls controls,Action redraw)
    {
        string Hex(string key)=>controls.Brush(key) is SolidColorBrush brush?brush.Color.ToString():"#808080";
        string TextPrimary=Hex("SettingsTextPrimary"),TextSecondary=Hex("SettingsTextSecondary"),TextTertiary=Hex("SettingsTextTertiary");
        TextBlock TextLine(string text,double size,string color)=>new(){Text=text,FontSize=size,Foreground=UI.Brush(color)};
        System.Windows.Shapes.Path Stroke(string data,double width,double height,string color)=>new(){Data=Geometry.Parse(data),Width=width,Height=height,Stroke=UI.Brush(color),StrokeThickness=1};
        Button ActionButton(string text,Action clicked){var button=new Button{Content=text,Style=controls.Style("SettingsButton")};button.Click+=(_,_)=>clicked();return button;}
        void Change(Action<DeckSettings> change)
        {
            var saved=environment.Settings().Copy();var before=JsonSerializer.SerializeToNode(saved.Entry(entry.InstanceId))!.AsObject();
            change(saved);var after=JsonSerializer.SerializeToNode(saved.Entry(entry.InstanceId))!.AsObject();
            UpdateEntry(entry.InstanceId,row=> {foreach(var pair in after)if(!JsonNode.DeepEquals(pair.Value,before[pair.Key]))row[pair.Key]=pair.Value?.DeepClone();});
        }
        Button ColorSwatch(string app,string label,string color,bool isDefault,Action<string> apply,Guid? owner=null)
        {
            string fallback=color,current=color;
            var button=new Button {Style=controls.Style("SettingsColorButton"),Foreground=UI.Brush(request.Palette.Readable(ThemeColor.Parse(color)).ToString())};
            AutomationProperties.SetName(button,Loc.T($"{app} {label}颜色",$"{app} {label} color"));
            AutomationProperties.SetHelpText(button,color+(isDefault?Loc.T("（默认）"," (default)"):""));
            controls.AttachColorPicker(button,()=>current,fallback,value=> {current=value;apply(value==fallback?"":value);button.Foreground=UI.Brush(request.Palette.Readable(ThemeColor.Parse(value)).ToString());});
            return button;
        }

        var grid = UsageAppColumns();
        string id = entry.InstanceId.ToString("N");
        void Line(string label, FrameworkElement control)
        {
            var line = new Grid();
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, SharedSizeGroup = "SourceLabel" });
            line.ColumnDefinitions.Add(new ColumnDefinition());
            // The heading stands level with the first control, which is 34 high under a margin of 5.
            var heading = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(16, 5, 16, 0), Height = 34, MinWidth = 52, VerticalAlignment = VerticalAlignment.Top };
            var caption = TextLine(label, 12, TextSecondary); caption.VerticalAlignment = VerticalAlignment.Center; heading.Children.Add(caption);
            line.Children.Add(heading);
            Grid.SetColumn(control, 1); line.Children.Add(control);
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(line, grid.RowDefinitions.Count - 1); Grid.SetColumn(line, 1); Grid.SetColumnSpan(line, 5); grid.Children.Add(line);
        }
        string Span(int start, int end) => OffPeakPeriod.Format(start) + " – " + (end <= start ? Loc.T("次日 ", "next day ") : "") + OffPeakPeriod.Format(end);

        var periods = new StackPanel();
        for (int i = 0; i < entry.OffPeak.Count; i++)
        {
            int index = i;
            var saved = entry.OffPeak[index];
            var period = new Grid { Margin = new Thickness(0, 5, 0, 5), Height = 34 };
            period.ColumnDefinitions.Add(new ColumnDefinition { MaxWidth = 380 });
            period.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            period.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var bar = new OffPeakBar(saved.Start, saved.End)
            {
                LabelFont=controls.Font(UiFontRole.Label),
                Track = controls.Brush("SettingsBorder"), Range = UI.Brush(entry.OffPeakColor.Length > 0 ? request.Palette.Readable(ThemeColor.Parse(entry.OffPeakColor)).ToString() : request.Palette.Readable(ThemeColor.TryParse(entry.ThemeColor,out var own)?own:request.Palette.AppColor(entry.QuotaSource)).ToString()), Knobs = Brushes.White,
                Outline = controls.Brush("SettingsBorder"), FocusRing = controls.Brush("SettingsAccent"), Scale = UI.Brush(TextTertiary),
                VerticalAlignment = VerticalAlignment.Bottom
            };
            AutomationProperties.SetAutomationId(bar, "offpeak-bar-" + index + "-" + id);
            var times = TextLine(Span(saved.Start, saved.End), 12.5, TextPrimary); times.VerticalAlignment = VerticalAlignment.Center;
            times.Margin = new Thickness(16, 0, 0, 0);
            void Describe() => AutomationProperties.SetName(bar, Loc.T($"低峰时段 {index + 1}：", $"Off-peak period {index + 1}: ") + Span(bar.Start, bar.End));
            Describe();
            bar.Moved += () => { times.Text = Span(bar.Start, bar.End); Describe(); };
            bar.Committed += () =>
            {
                if (environment.Settings().Entry(entry.InstanceId)?.OffPeak.ElementAtOrDefault(index) is not { } current || current.Start == bar.Start && current.End == bar.End) return;
                Change(s => { var changed = s.Entry(entry.InstanceId)!.OffPeak[index]; changed.Start = bar.Start; changed.End = bar.End; });
            };
            Grid.SetColumn(times, 1);
            var cross = Stroke("M 0,0 L 8,8 M 8,0 L 0,8", 8, 8, TextSecondary);
            cross.SetBinding(Shape.StrokeProperty, new Binding("Foreground") { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Button), 1) });
            var remove = new Button { Style = (Style)controls.Style("SettingsGlyphButton"), Content = cross, Width = 24, Height = 26, Padding = new Thickness(0),
                Margin = new Thickness(4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(remove, Loc.T($"删除低峰时段 {index + 1}", $"Remove off-peak period {index + 1}"));
            AutomationProperties.SetAutomationId(remove, "offpeak-remove-" + index + "-" + id);
            remove.Click += (_, _) => { Change(s => s.Entry(entry.InstanceId)!.OffPeak.RemoveAt(index)); redraw(); };
            Grid.SetColumn(remove, 2);
            period.Children.Add(bar); period.Children.Add(times); period.Children.Add(remove);
            periods.Children.Add(period);
        }
        // Drawn like "Add app" under the application list: the plus and label only, filled on hover. The negative margin
        // puts the plus where the controls above start.
        bool full = entry.OffPeak.Count >= AppPresets.MaximumOffPeakPeriods;
        var add = ActionButton("", () =>
        {
            Change(s => s.Entry(entry.InstanceId)!.OffPeak.Add(new OffPeakPeriod()));
            redraw();
        });
        add.HorizontalAlignment = HorizontalAlignment.Left; add.Height = 34; add.Margin = new Thickness(-10, 5, 0, 5); add.Padding = new Thickness(10, 0, 12, 0); add.IsEnabled = !full;
        var addContent = new StackPanel { Orientation = Orientation.Horizontal };
        addContent.Children.Add(Stroke("M 5,0 L 5,10 M 0,5 L 10,5", 10, 10, TextSecondary));
        var addLabel = TextLine(Loc.T("添加时段", "Add period"), 12.5, TextSecondary); addLabel.Margin = new Thickness(8, 0, 0, 0); addLabel.VerticalAlignment = VerticalAlignment.Center;
        addContent.Children.Add(addLabel); add.Content = addContent;
        if (full) { add.ToolTip = Loc.T($"最多 {AppPresets.MaximumOffPeakPeriods} 个时段", $"Up to {AppPresets.MaximumOffPeakPeriods} periods"); ToolTipService.SetShowOnDisabled(add, true); }
        AutomationProperties.SetName(add, Loc.T("添加低峰时段", "Add off-peak period")); AutomationProperties.SetAutomationId(add, "offpeak-add-" + id);
        periods.Children.Add(add);
        Line(Loc.T("低峰时间", "Off-peak time"), periods);

        if (entry.OffPeak.Count > 0)
        {
            // Three swatches, as the row has them: an unchosen one shows the row's usual color for its level, which the panel
            // keeps drawing during off-peak periods.
            var swatchLine = new StackPanel { Orientation = Orientation.Horizontal, Height = 34, Margin = new Thickness(0, 5, 0, 5) };
            void Swatch(string label, string key, string chosen, string shown, Action<AppEntry, string> apply)
            {
                var caption = TextLine(label, 12, TextSecondary); caption.VerticalAlignment = VerticalAlignment.Center;
                caption.Margin = new Thickness(swatchLine.Children.Count == 0 ? 0 : 20, 0, 8, 0);
                var swatch = ColorSwatch(entry.Name, Loc.T("低峰", "off-peak ") + label, chosen.Length > 0 ? chosen : shown, chosen.Length == 0,
                    value => Change(s => apply(s.Entry(entry.InstanceId)!, value)), owner: entry.InstanceId);
                swatch.VerticalAlignment = VerticalAlignment.Center;
                AutomationProperties.SetAutomationId(swatch, "offpeak-" + key + "-" + id);
                swatchLine.Children.Add(caption); swatchLine.Children.Add(swatch);
            }
            Swatch(Loc.T("主题", "Theme"), "theme", entry.OffPeakColor, entry.ThemeColor.Length > 0 ? entry.ThemeColor : (request.Palette.AppDefault(entry.QuotaSource)??ThemeColor.Parse(ProviderAppearance.ThemeColor(entry.QuotaSource))).ToString(), (e, v) => e.OffPeakColor = v);
            Swatch(Loc.T("预警", "Warning"), "warning", entry.OffPeakWarningColor, entry.WarningColor.Length > 0 ? entry.WarningColor : (request.Palette.WarningDefault??ThemeColor.Parse(AppPresets.WarningColor)).ToString(), (e, v) => e.OffPeakWarningColor = v);
            Swatch(Loc.T("告警", "Critical"), "critical", entry.OffPeakCriticalColor, entry.CriticalColor.Length > 0 ? entry.CriticalColor : (request.Palette.CriticalDefault??ThemeColor.Parse(AppPresets.CriticalColor)).ToString(), (e, v) => e.OffPeakCriticalColor = v);
            Line(Loc.T("低峰颜色", "Off-peak colors"), swatchLine);
        }
        return grid;
    }
}
