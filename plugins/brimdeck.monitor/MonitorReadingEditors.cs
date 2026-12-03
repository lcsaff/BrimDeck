using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;
using JsonValue = System.Text.Json.Nodes.JsonValue;

namespace BrimDeck.MonitorPlugin;

public sealed partial class MonitorPlugin
{
    private static FrameworkElement ExpandedReadingEditor(DeckSettings settings, IDesktopSettingsControls controls, Action save)
    {
        var panel = new StackPanel();
        void Draw()
        {
            panel.Children.Clear();
            var readings = settings.ExpandedReadings;
            var order = ExpandedMonitor.BlocksIn(readings).Select(block => block[0]).Where(item => item != ExpandedItem.Processes).ToList();
            var groups = order.Append(ExpandedItem.Processes);
            foreach (var item in groups)
            {
                var fields = new StackPanel();
                foreach (var row in readings.Where(row => ExpandedMonitor.BlockOf(row.Item)[0] == item))
                    fields.Children.Add(controls.Toggle(ExpandedName(row.Item), row.Visible, on => { row.Visible = on; save(); }));
                if (item != ExpandedItem.Processes)
                {
                    int at = order.IndexOf(item);
                    fields.Children.Add(MoveButtons("expanded", item.ToString(), at > 0, at + 1 < order.Count, offset =>
                    {
                        (order[at], order[at + offset]) = (order[at + offset], order[at]);
                        settings.ExpandedReadings = ExpandedMonitor.Arrange(readings, order);
                        save(); Draw();
                    }));
                }
                if (item == ExpandedItem.Memory)
                {
                    fields.Children.Add(ActionButton(Loc.T("交换内存与网络位置", "Swap memory and network"), () => Swap(ExpandedItem.Memory)));
                    fields.Children.Add(ActionButton(Loc.T("交换下载与上传位置", "Swap download and upload"), () => Swap(ExpandedItem.Download)));
                }
                panel.Children.Add(new Border { BorderBrush = controls.Divider, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 0, 0, 5), Child = fields });
            }
            panel.Children.Add(ActionButton(Loc.T("恢复默认读数顺序", "Restore default reading order"), () =>
            {
                settings.ExpandedReadings = ExpandedMonitor.InDefaultOrder(readings);
                save(); Draw();
            }));

            void Swap(ExpandedItem item)
            {
                settings.ExpandedReadings = ExpandedMonitor.Swap(readings, item);
                save(); Draw();
            }
        }

        Draw();
        return panel;
    }

    private static FrameworkElement MoveButtons(string mode, string item, bool canMoveUp, bool canMoveDown, Action<int> move)
    {
        var up = ActionButton(Loc.T("上移", "Move up"), () => move(-1));
        var down = ActionButton(Loc.T("下移", "Move down"), () => move(1));
        up.IsEnabled = canMoveUp;
        down.IsEnabled = canMoveDown;
        AutomationProperties.SetAutomationId(up, $"monitor.{mode}.up.{item}");
        AutomationProperties.SetAutomationId(down, $"monitor.{mode}.down.{item}");
        return new WrapPanel { Children = { up, down } };
    }

    private static Button ActionButton(string title, Action action)
    {
        var button = new Button { Content = title, Margin = new Thickness(0, 2, 5, 2), HorizontalAlignment = HorizontalAlignment.Left };
        button.Click += (_, _) => action();
        return button;
    }
}
