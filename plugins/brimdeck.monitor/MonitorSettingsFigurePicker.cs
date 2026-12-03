using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;

namespace BrimDeck.MonitorPlugin;

public sealed partial class MonitorPlugin
{
    private static Button CompactFigurePicker(IDesktopSettingsControls controls, CompactReading reading, string name,
        IReadOnlyList<string> drives, Action save, List<Action> refresh)
    {
        const double width = 150;
        bool storage = reading.Item == CompactMonitorItems.Storage;
        string title = Loc.T($"{name}显示的数值", $"Figures shown for {name}");
        var summary = Text(controls, "", 12.5, centered: false);
        summary.Foreground = controls.Brush("SettingsTextPrimary");
        var chevron = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M0.5,0.5 L4.5,4.5 L8.5,0.5"), Width = 9, Height = 5, Stretch = Stretch.Uniform,
            Stroke = controls.Brush("SettingsTextSecondary"), StrokeThickness = 1.25, StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 1, 0, 0)
        };
        DockPanel.SetDock(chevron, Dock.Right);
        var face = new DockPanel { Children = { chevron, summary } };
        var select = new Button
        {
            Style = controls.Style("SettingsButton"), Content = face, Width = width, Height = 30,
            HorizontalAlignment = HorizontalAlignment.Right, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(9, 0, 9, 0), Margin = new Thickness(6, 0, 6, 0),
            Background = controls.Brush("SettingsInput"), BorderBrush = controls.Brush("SettingsInputBorder")
        };
        string needsValue = Loc.T("先打开“显示数值”。", "Switch Value on first.");
        AutomationProperties.SetName(select, title);
        ToolTipService.SetShowOnDisabled(select, true);
        refresh.Add(() =>
        {
            string figures = string.Join(Loc.T("、", ", "), CompactFigures.Of(reading).Select(FigureName));
            summary.Text = storage ? string.Join(" ", CompactSources.Of(reading)) + " · " + figures : figures;
            select.IsEnabled = storage || reading.ShowValue;
            select.ToolTip = select.IsEnabled ? title + Loc.T("：", ": ") + summary.Text : needsValue;
        });

        var items = new StackPanel();
        var surface = new Border
        {
            Width = width, Background = controls.Brush("SettingsPopup"), BorderBrush = controls.Brush("SettingsBorder"),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(4),
            Child = new ScrollViewer { Style = controls.Style("SettingsScrollViewer"), Content = items, Focusable = false,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }
        };
        var popup = new Popup { PlacementTarget = select, Placement = PlacementMode.Bottom, StaysOpen = false,
            AllowsTransparency = true, Child = surface };
        select.Click += (_, _) =>
        {
            if (popup.IsOpen) return;
            Fill();
            controls.FitPopup(select, popup, surface);
            popup.VerticalOffset = 0;
        };
        controls.TogglePopup(select, popup);
        return select;

        static string GaugeName(DriveGauge gauge) => gauge == DriveGauge.Activity ? Loc.T("利用率", "Active time") : Loc.T("占用", "Usage");
        string FigureName(string figure) => figure switch
        {
            CompactFigures.Usage => storage ? GaugeName(reading.Gauge ?? DriveGauge.Space) : Loc.T("占用", "Usage"),
            CompactFigures.Vram => Loc.T("显存", "VRAM"), CompactFigures.Speed => Loc.T("读写速度", "Read/write"),
            _ => Loc.T("温度", "Temperature")
        };

        void Entry(string text, bool on, Action edit, bool last = false, string? unavailable = null)
        {
            var check = new TextBlock { Text = on ? "\uE73E" : "", FontFamily = new FontFamily(UiFonts.IconChain),
                FontSize = 12, Width = 20, Foreground = controls.Brush("SettingsTextPrimary"), VerticalAlignment = VerticalAlignment.Center };
            var label = Text(controls, text, 12.5, centered: false);
            label.Foreground = controls.Brush("SettingsTextPrimary");
            var entry = new Button { Style = controls.Style("SettingsButton"), Content = new DockPanel { Children = { check, label } },
                HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(7, 3, 7, 3),
                IsEnabled = !last && unavailable is null, ToolTip = last ? Loc.T("至少保留一项。", "At least one stays.") : unavailable };
            ToolTipService.SetShowOnDisabled(entry, true);
            AutomationProperties.SetName(entry, text);
            AutomationProperties.SetHelpText(entry, on ? Loc.T("已选", "Chosen") : Loc.T("未选", "Not chosen"));
            entry.Click += (_, _) => { edit(); save(); Fill(); };
            items.Children.Add(entry);
        }
        void Header(string text)
        {
            if (items.Children.Count > 0)
                items.Children.Add(new Border { Height = 1, Background = controls.Divider, Margin = new Thickness(4, 3, 4, 2) });
            var heading = Text(controls, text, 10.5, centered: false);
            heading.Foreground = controls.Brush("SettingsTextTertiary");
            heading.Margin = new Thickness(8, 2, 8, 1);
            items.Children.Add(heading);
        }
        void Fill()
        {
            items.Children.Clear();
            var figures = CompactFigures.Of(reading);
            string? valuesOff = !reading.ShowValue ? needsValue : null;
            if (storage)
            {
                Header(Loc.T("方框", "Boxes"));
                foreach (var gauge in new[] { DriveGauge.Space, DriveGauge.Activity })
                    Entry(GaugeName(gauge), (reading.Gauge ?? DriveGauge.Space) == gauge, () => reading.Gauge = gauge);
            }
            Header(Loc.T("数值", "Figures"));
            foreach (string figure in CompactFigures.Offered(reading.Item))
            {
                bool on = figures.Contains(figure);
                Entry(FigureName(figure), on, () =>
                {
                    var next = CompactFigures.Of(reading).ToList();
                    if (!next.Remove(figure)) next.Add(figure);
                    reading.Figures = CompactFigures.Normalize(reading.Item, next);
                }, on && figures.Count == 1, valuesOff);
            }
            Header(Loc.T("排列", "Layout"));
            string? fixedLayout = figures.Contains(CompactFigures.Vram) ? Loc.T("选择显存时，数值始终排在同一行。", "With VRAM chosen, the figures always sit on one line.") :
                CompactFigures.Values(figures) < 2 ? Loc.T("同时选择多项数值时可用。", "Available when several figures are chosen.") : null;
            foreach (bool inLine in new[] { false, true })
                Entry(inLine ? Loc.T("同一行", "One line") : Loc.T("分两行", "Two lines"),
                    (reading.FiguresInLine || figures.Contains(CompactFigures.Vram)) == inLine,
                    () => reading.FiguresInLine = inLine, unavailable: valuesOff ?? fixedLayout);
            if (!storage) return;
            Header(Loc.T("盘符", "Letters"));
            var chosen = CompactSources.Of(reading);
            foreach (string drive in drives.Concat(chosen).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(CompactSources.Rank))
            {
                bool on = chosen.Contains(drive, StringComparer.OrdinalIgnoreCase);
                Entry(drive, on, () =>
                {
                    var next = chosen.ToList();
                    if (!next.Remove(drive)) next.Add(drive);
                    reading.Sources = CompactSources.Normalize(reading.Item, next);
                }, on && chosen.Count == 1);
            }
        }
    }

    private static ComboBox CompactFramePicker(IDesktopSettingsControls controls, CompactReading reading, Action save, List<Action> refresh)
    {
        var choice = new ComboBox
        {
            Width = 150, Height = 30, Style = controls.Style("SettingsCombo"), Margin = new Thickness(6, 0, 6, 0),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
            ItemsSource = new[] { Loc.T("显示程序图标", "Program icon"), Loc.T("不显示图标", "No program icon") }
        };
        AutomationProperties.SetName(choice, Loc.T("帧率前的程序图标", "Program icon before the frame rate"));
        controls.StylePopup(choice);
        bool syncing = false;
        refresh.Add(() =>
        {
            syncing = true;
            try { choice.SelectedIndex = CompactFrames.Shows(reading, CompactFrames.Icon) ? 0 : 1; }
            finally { syncing = false; }
        });
        choice.SelectionChanged += (_, _) =>
        {
            if (syncing || choice.SelectedIndex < 0) return;
            reading.Figures = choice.SelectedIndex == 0 ? [CompactFrames.Icon] : [];
            save();
        };
        return choice;
    }
}
