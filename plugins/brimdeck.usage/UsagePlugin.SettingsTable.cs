using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;

namespace BrimDeck.Usage;

public sealed partial class UsagePlugin
{
    private readonly HashSet<Guid> _openUsageSources = [];
    private readonly Dictionary<Guid, (Expander Details, Border Row)> _usageSourceRows = [];

    private static Grid UsageAppColumns()
    {
        var grid = new Grid { Background = Brushes.Transparent };
        var color = new GridLength(Loc.IsEnglish ? 60 : 50);
        foreach (var width in new[] { new GridLength(40), new GridLength(1, GridUnitType.Star), new GridLength(1, GridUnitType.Star),
            new GridLength(1.12, GridUnitType.Star), color, color, color, new GridLength(50), new GridLength(32) })
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        return grid;
    }

    private static FrameworkElement UsageSourceHeadings(DesktopViewRequest request)
    {
        var grid = UsageAppColumns(); grid.Height = 34;
        var labels = new[] { Loc.T("配额来源", "Quota source"), Loc.T("统计应用", "Usage app"), Loc.T("显示名称", "Display name"),
            Loc.T("主题", "Theme"), Loc.T("预警", "Warning"), Loc.T("告警", "Critical"), Loc.T("显示", "Show") };
        string[] help = [Loc.T("决定本列额度、余额、进度条和重置时间的数据来源。", "Where this column's quota, balance, progress bar and reset time come from."),
            Loc.T("决定本列 Token 用量、费用统计及模型明细来自哪个应用。", "The app whose token usage, cost and model details this column shows."),
            Loc.T("显示在看板上的名称。默认使用配额来源名称。", "The name shown on the panel. By default, the quota source's name."),
            Loc.T("本列进度条和配额环的颜色。配额环始终使用这个颜色。", "The color of this column's progress bars and quota ring. The quota ring always uses this color."),
            Loc.T("已用达到 70%（即剩余 30%）时，进度条和数字改用这个颜色。", "At 70% used (30% left), progress bars and numbers change to this color."),
            Loc.T("已用达到 90%（即剩余 10%）时，进度条和数字改用这个颜色。", "At 90% used (10% left), progress bars and numbers change to this color."),
            Loc.T($"最多同时显示 {AppPresets.MaximumShownApps} 个应用。关闭的应用保留其设置。", $"Up to {AppPresets.MaximumShownApps} apps are shown at once. Apps switched off keep their settings.")];
        for (int i = 0; i < labels.Length; i++)
        {
            var text = request.Controls!.Heading(labels[i],help[i]);
            Grid.SetColumn(text, i + 1); grid.Children.Add(text);
        }
        return grid;
    }

    private FrameworkElement UsageSourceTableRow(AppEntry entry, Expander details, TextBox displayName, Button remove,
        DesktopViewRequest request, IDesktopSettingsControls controls, StackPanel list, Action redraw,
        Action<Action<JsonObject>> update, Action<Guid[]> reordered)
    {
        var line = UsageAppColumns();
        line.RowDefinitions.Add(new RowDefinition { Height = new GridLength(68) }); line.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var row = new Border { Child = line, Tag = entry.InstanceId, Height = 69, BorderBrush = controls.Divider,
            BorderThickness = new Thickness(0, list.Children.Count == 0 ? 0 : 1, 0, 0), RenderTransform = new TranslateTransform() };
        AutomationProperties.SetAutomationId(row, $"usage.source.row.{entry.InstanceId:N}");
        var dots = new UniformGrid { Columns = 2, Rows = 3, Width = 9, Height = 14, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        for (int i = 0; i < 6; i++)
        {
            var dot = new Ellipse { Width = 2.4, Height = 2.4, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            dot.SetResourceReference(Shape.FillProperty, "SettingsTextTertiary"); dots.Children.Add(dot);
        }
        var handle = new Border { Child = dots, Width = 22, Background = Brushes.Transparent, Cursor = Cursors.SizeAll,
            HorizontalAlignment = HorizontalAlignment.Left };
        line.Children.Add(handle);
        var chevron = new TextBlock { Text = "", FontFamily = new FontFamily(UiFonts.IconChain), FontSize = 12, Margin = new Thickness(0, 1, 0, -1),
            RenderTransformOrigin = new Point(.5, .4688), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        var arrow = new Button { Content = chevron, Style = controls.Style("SettingsGlyphButton"), Width = 18, Height = 28,
            HorizontalAlignment = HorizontalAlignment.Right };
        AutomationProperties.SetName(arrow, Loc.T("展开 ", "Show ") + entry.Name);
        AutomationProperties.SetAutomationId(arrow, $"usage.source.expand.{entry.InstanceId:N}");
        line.Children.Add(arrow);
        details.Template = (ControlTemplate)System.Windows.Markup.XamlReader.Parse("""
            <ControlTemplate TargetType="Expander" xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
              <ContentPresenter x:Name="Body" ContentSource="Content" Visibility="Collapsed"/>
              <ControlTemplate.Triggers><Trigger Property="IsExpanded" Value="True"><Setter TargetName="Body" Property="Visibility" Value="Visible"/></Trigger></ControlTemplate.Triggers>
            </ControlTemplate>
            """);
        Grid.SetColumn(details, 0); Grid.SetColumnSpan(details, 9); Grid.SetRow(details, 1); line.Children.Add(details);
        void Show(bool open)
        {
            if(open)
            {
                foreach(var pair in _usageSourceRows.Where(pair=>pair.Key!=entry.InstanceId).ToArray())pair.Value.Details.IsExpanded=false;
                _openUsageSources.Clear();_openUsageSources.Add(entry.InstanceId);
            }
            else _openUsageSources.Remove(entry.InstanceId);
            details.IsExpanded = open; row.Height = open ? double.NaN : 69;
            chevron.RenderTransform = new RotateTransform(open ? 0 : -90);
            AutomationProperties.SetItemStatus(arrow, open ? Loc.T("已展开", "Expanded") : Loc.T("已收起", "Collapsed"));
        }
        arrow.Click += (_, _) => Show(!details.IsExpanded);
        details.Expanded += (_, _) => Show(true);
        details.Collapsed += (_, _) => Show(false);
        _usageSourceRows[entry.InstanceId] = (details, row);
        Show(_openUsageSources.Contains(entry.InstanceId));

        var quota = UsageSourceSelector(entry,true,controls,source =>
        {
            if (source == entry.QuotaSource) return;
            _environment!.Secrets.Delete(entry.InstanceId);
            update(saved =>
            {
                saved[nameof(AppEntry.QuotaSource)] = (int)source; saved[nameof(AppEntry.Site)] = "";
                saved[nameof(AppEntry.Script)] = source == ProviderId.Custom ? ProviderScripts.Example : "";
                saved[nameof(AppEntry.SecretRevision)] = Guid.Empty;
            });
        },redraw);
        Grid.SetColumn(quota, 1); line.Children.Add(quota);
        var usage = UsageSourceSelector(entry,false,controls,
            source => update(saved => saved[nameof(AppEntry.UsageSource)] = (int)source),redraw);
        Grid.SetColumn(usage, 2); line.Children.Add(usage);
        displayName.Style=controls.Style("SettingsNumber");displayName.TextAlignment=TextAlignment.Left;displayName.FontSize=12.5;
        displayName.Height=double.NaN;displayName.Margin=new Thickness(0);displayName.VerticalAlignment=VerticalAlignment.Center;
        var nameFrame=new Border {Child=displayName,Height=34,CornerRadius=new CornerRadius(6),Padding=new Thickness(10,0,10,0),Margin=new Thickness(6,0,6,0),
            VerticalAlignment=VerticalAlignment.Center,Background=controls.Brush("SettingsInput"),BorderBrush=controls.Brush("SettingsInputBorder"),BorderThickness=new Thickness(1)};
        bool showingDefault=false;
        void RefreshName()
        {
            var current=_environment!.Settings().Entry(entry.InstanceId);
            showingDefault=!displayName.IsKeyboardFocused&&string.IsNullOrWhiteSpace(current?.DisplayName);
            displayName.Text=displayName.IsKeyboardFocused?current?.DisplayName??"":current?.Name??"";
            displayName.Foreground=controls.Brush(showingDefault?"SettingsTextTertiary":"SettingsTextPrimary");
            AutomationProperties.SetName(displayName,Loc.T("显示名称 ","Display name ")+(current?.Name??entry.Name));
        }
        void CommitName()
        {
            string value=showingDefault?"":displayName.Text.Trim();
            if(value!=_environment!.Settings().Entry(entry.InstanceId)?.DisplayName)update(saved=>saved[nameof(AppEntry.DisplayName)]=value);
            RefreshName();
        }
        controls.FieldFocus(nameFrame,displayName,()=>controls.Brush("SettingsInputBorder"));
        displayName.GotKeyboardFocus+=(_,_)=>RefreshName();displayName.LostKeyboardFocus+=(_,_)=>CommitName();
        displayName.KeyDown+=(_,e)=> {if(e.Key==Key.Enter){CommitName();e.Handled=true;}else if(e.Key==Key.Escape){RefreshName();e.Handled=true;}};
        nameFrame.MouseLeftButtonDown+=(_,e)=> {displayName.Focus();e.Handled=true;};
        AutomationProperties.SetAutomationId(displayName,$"usage.source.name.{entry.InstanceId:N}");
        AutomationProperties.SetHelpText(displayName,Loc.T("显示在看板上的名称；浅色文字为默认名称，点击后可直接输入，留空恢复配额来源名称","The name shown on the panel. Light text is the default name; click to type a new one, or leave it empty to use the quota source's name"));
        RefreshName();Grid.SetColumn(nameFrame,3);line.Children.Add(nameFrame);

        void ColorField(string field, string own, string fallback, int column)
        {
            string chosen = own.Length > 0 ? own : fallback;
            var swatch = new Button { Style = controls.Style("SettingsColorButton") };
            void Paint(string color)
            {
                if (ThemeColor.TryParse(color, out var parsed))
                {
                    var readable = request.Palette.Readable(parsed);
                    swatch.Foreground = new SolidColorBrush(Color.FromArgb(readable.A, readable.R, readable.G, readable.B));
                }
            }
            Paint(chosen);
            AutomationProperties.SetName(swatch, entry.Name + " · " + field);
            AutomationProperties.SetAutomationId(swatch, $"usage.source.{field}.{entry.InstanceId:N}");
            controls.AttachColorPicker(swatch, () => chosen, fallback, value => { chosen = value; update(saved => saved[field] = value == fallback ? "" : value); Paint(value); });
            Grid.SetColumn(swatch, column); line.Children.Add(swatch);
        }
        ColorField(nameof(AppEntry.ThemeColor), entry.ThemeColor, (request.Palette.AppDefault(entry.QuotaSource) ?? ThemeColor.Parse(ProviderAppearance.ThemeColor(entry.QuotaSource))).ToString(), 4);
        ColorField(nameof(AppEntry.WarningColor), entry.WarningColor, (request.Palette.WarningDefault ?? ThemeColor.Parse(AppPresets.WarningColor)).ToString(), 5);
        ColorField(nameof(AppEntry.CriticalColor), entry.CriticalColor, (request.Palette.CriticalDefault ?? ThemeColor.Parse(AppPresets.CriticalColor)).ToString(), 6);
        var enabled = new CheckBox { Style = controls.Style("SettingsToggle"), IsChecked = entry.Enabled, Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
            Tag=entry.InstanceId,IsEnabled=entry.Enabled||!_environment!.Settings().ShownAppsFull };
        AutomationProperties.SetName(enabled, Loc.T("显示 ", "Show ") + entry.Name);
        AutomationProperties.SetAutomationId(enabled, $"usage.source.enabled.{entry.InstanceId:N}");
        enabled.Click += (_, _) =>
        {
            if (enabled.IsChecked == true && _environment!.Settings().Entry(entry.InstanceId)?.Enabled != true && _environment.Settings().ShownAppsFull) { enabled.IsChecked = false; return; }
            update(saved => saved[nameof(AppEntry.Enabled)] = enabled.IsChecked == true);
            var current=_environment!.Settings();
            foreach(var view in _usageSourceRows.Values)
                if(view.Row.Child is Grid grid)
                    foreach(var toggle in grid.Children.OfType<CheckBox>().Where(toggle=>toggle.Tag is Guid))
                        toggle.IsEnabled=current.Entry((Guid)toggle.Tag)?.Enabled==true||!current.ShownAppsFull;
        };
        Grid.SetColumn(enabled, 7); line.Children.Add(enabled);
        var cross=new Path {Data=Geometry.Parse("M 0,0 L 8,8 M 8,0 L 0,8"),Width=8,Height=8,StrokeThickness=1};
        cross.SetBinding(Shape.StrokeProperty,new System.Windows.Data.Binding("Foreground"){RelativeSource=new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor,typeof(Button),1)});
        remove.Style = controls.Style("SettingsGlyphButton"); remove.Content = cross; remove.Width = 24; remove.Height = 26;remove.Margin=new Thickness(0);
        remove.Padding = new Thickness(0); remove.HorizontalAlignment = HorizontalAlignment.Right;
        Grid.SetColumn(remove, 8); line.Children.Add(remove);
        controls.AttachReorder(handle, entry.Name, () => list, 69, rows => reordered(rows.Children.OfType<Border>().Select(item => item.Tag).OfType<Guid>().ToArray()), () =>
        {
            _openUsageSources.Clear();
            foreach (var (caption, frame) in _usageSourceRows.Values) { caption.IsExpanded = false; frame.Height = 69; }
        });
        return row;
    }
}
