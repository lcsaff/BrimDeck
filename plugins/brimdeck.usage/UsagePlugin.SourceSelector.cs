using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Automation;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;
namespace BrimDeck.Usage;
public sealed partial class UsagePlugin
{
    private Button UsageSourceSelector(AppEntry entry,bool quota,IDesktopSettingsControls controls,Action<ProviderId> changed,Action redraw)
    {
        const int MenuRows=10;
        string Hex(string key)=>controls.Brush(key) is SolidColorBrush brush?brush.Color.ToString():"#808080";
        string TextPrimary=Hex("SettingsTextPrimary"),TextSecondary=Hex("SettingsTextSecondary"),TextTertiary=Hex("SettingsTextTertiary");
        TextBlock TextLine(string text,double size,string color,FontWeight? weight=null)=>new(){Text=text,FontSize=size,Foreground=UI.Brush(color),FontWeight=weight??FontWeights.Normal};
        TextBlock Chevron()=>new(){Text="",FontFamily=new FontFamily(UiFonts.IconChain),FontSize=12,Margin=new Thickness(0,1,0,-1),VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center};
        var ChevronDrop=new Thickness(0,1,0,-1);
        Button MenuEntry(string name,string note,bool enabled,bool current)
        {var label=TextLine(name,12.5,enabled?TextPrimary:TextSecondary,current?FontWeights.SemiBold:FontWeights.Normal);label.VerticalAlignment=VerticalAlignment.Center;
         var button=new Button{Content=label,Style=controls.Style("SettingsButton"),IsEnabled=enabled,HorizontalContentAlignment=HorizontalAlignment.Stretch,Padding=new Thickness(9,6,9,6),Margin=new Thickness(0,1,0,1)};
         if(current)button.Background=controls.Brush("SettingsInset");return button;}

        string role = quota ? Loc.T("配额来源", "Quota source") : Loc.T("统计应用", "Usage app");
        ProviderId selected = quota ? entry.QuotaSource : entry.UsageSource;
        string Label(ProviderId id) => quota ? ProviderCatalog.Name(id) : ProviderCatalog.UsageName(id);
        var select = new DropDownButton { Style = (Style)controls.Style("SettingsButton"), Value = () => Label(selected) };
        var selectContent = new DockPanel();
        var chevron = Chevron(); chevron.Foreground = UI.Brush(TextSecondary); chevron.Margin = new Thickness(8, ChevronDrop.Top, 0, ChevronDrop.Bottom); DockPanel.SetDock(chevron, Dock.Right); selectContent.Children.Add(chevron);
        var selectLabel = TextLine(Label(selected), 12.5, TextPrimary, FontWeights.SemiBold);
        selectLabel.VerticalAlignment = VerticalAlignment.Center; selectLabel.TextTrimming = TextTrimming.CharacterEllipsis;
        selectContent.Children.Add(selectLabel);
        select.Content = selectContent; select.Height = 34;
        select.ToolTip = quota ? ProviderCatalog.QuotaTip(selected) : ProviderCatalog.UsageTip(selected);
        select.HorizontalContentAlignment = HorizontalAlignment.Stretch; select.VerticalAlignment = VerticalAlignment.Center;
        select.Padding = new Thickness(9, 0, 9, 0); select.Margin = new Thickness(6, 0, 6, 0);
        select.Background = UI.Brush(Hex("SettingsInput")); select.BorderBrush = UI.Brush(Hex("SettingsInputBorder"));
        AutomationProperties.SetName(select, role + " " + entry.Name);
        AutomationProperties.SetAutomationId(select, (quota ? "quota-" : "usage-") + entry.InstanceId.ToString("N"));
        // The application menu is a styled popup list: dark surface, rounded corners, no icon column.
        var menu = new Popup { PlacementTarget = select, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true, VerticalOffset = 4 };
        var items = new StackPanel { Width = 208 };
        Button? current = null;
        string? group = null;
        foreach (var id in quota ? ProviderCatalog.Sources : ProviderCatalog.UsageSources)
        {
            if (quota && ProviderCatalog.Group(id) != group)
            {
                group = ProviderCatalog.Group(id);
                if (items.Children.Count > 0) items.Children.Add(new Border { Height = 1, Background = UI.Brush(Hex("SettingsRowDivider")), Margin = new Thickness(4, 5, 4, 3) });
                var header = TextLine(group, 10.5, TextTertiary); header.Margin = new Thickness(10, 4, 10, 3); items.Children.Add(header);
            }
            var item = MenuEntry(Label(id), "", true, id == selected);
            // Each option carries the same note as the selector shows once it is chosen.
            item.ToolTip = quota ? ProviderCatalog.QuotaTip(id) : ProviderCatalog.UsageTip(id);
            if (id == selected) current = item;
            item.Click += (_, _) =>
            {
                menu.IsOpen = false;
                controls.AfterPopupClose(Choose);
            };
            void Choose()
            {
                if(id!=selected)changed(id);
                if(quota&&!ProviderCatalog.IsBuiltIn(id)||!quota&&id is ProviderId.Qoder or ProviderId.QoderCn&&QoderUsage.UserSwitch(QoderUsage.For(id))!=true)
                {_openUsageSources.Clear();_openUsageSources.Add(entry.InstanceId);}
                redraw();
            }
            AutomationProperties.SetName(item, Loc.T("选择 ", "Select ") + Label(id)); items.Children.Add(item);
        }
        // The list grows as sources are added; past the room on screen it scrolls instead of running off the screen.
        var list = new ScrollViewer
        {
            Style = (Style)controls.Style("SettingsScrollViewer"), Content = items, Focusable = false,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        var surface = new Border
        {
            Child = list, Background = UI.Brush(Hex("SettingsPopup")), BorderBrush = UI.Brush(Hex("SettingsBorder")), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8), Padding = new Thickness(5)
        };
        menu.Child = surface;
        // A long list opens at the selected source.
        menu.Opened += (_, _) =>
        {
            list.ScrollToTop();
            if (current is { } chosen) _environment!.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => chosen.BringIntoView());
        };
        select.Tag = menu;
        select.Menu = menu;
        // At most MenuRows sources show at once, with the next one cut through the middle so the list reads as one that scrolls.
        // Headers and the divider above them count toward the height but not the rows. A shorter list shows whole.
        double MenuLimit()
        {
            items.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double height = surface.Padding.Top + surface.Padding.Bottom + surface.BorderThickness.Top + surface.BorderThickness.Bottom;
            int shown = 0;
            foreach (UIElement row in items.Children)
            {
                bool source = row is Button;
                if (source && shown == MenuRows) return height + row.DesiredSize.Height / 2;
                height += row.DesiredSize.Height;
                if (source) shown++;
            }
            return double.PositiveInfinity;
        }
        // The list sits right against its button, as the other drop-downs of the settings do.
        select.Click += (_, _) => { if (!menu.IsOpen) { controls.FitPopup(select,menu,surface,MenuLimit()); menu.VerticalOffset = 0; } };
        controls.TogglePopup(select,menu);
        return select;
    }

}