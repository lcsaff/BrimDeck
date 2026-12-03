using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;
using BrimDeck.Core;
using BrimDeck.Core.Notices;
using BrimDeck.DesktopContracts;

namespace BrimDeck.DevicesPlugin;

public sealed partial class DevicesPlugin : IDesktopNoticeMarkSource
{
    FrameworkElement? IDesktopNoticeMarkSource.CreateNoticeMark(Notice notice, DeckSettings settings,
        IPanelControls controls, double size, DesktopNoticeMarkSlot slot)
    {
        if (slot != DesktopNoticeMarkSlot.Island || notice.Origin != NoticeOrigin.Internal ||
            notice.AppKey != NoticeKeys.Internal("devices") || DeviceIcon.Read(notice.IconRef) is not { } device)
            return null;
        var look = new PanelLook(controls);
        var inks = new DeviceInks(MonitorThemeColors.For(settings, look), settings.DeviceChoices,
            settings.DeviceWarningPercent, settings.DeviceLowPercent, look);
        return new DeviceNoticeMark(device, size, inks, look);
    }
}

// Draw the battery reading recorded when the notification arrived, even if the device has since disconnected.
internal sealed class DeviceNoticeMark : FrameworkElement
{
    private readonly DeviceBattery _device;
    private readonly string _ring;
    private readonly PanelLook _look;

    internal DeviceNoticeMark(DeviceBattery device, double size, DeviceInks inks, PanelLook look)
    {
        _device = device;
        _ring = inks.Ring(device);
        _look = look;
        Width = Height = size;
        IsHitTestVisible = false;
        AutomationProperties.SetAutomationId(this, "devices.notice.battery.mark");
    }

    protected override void OnRender(DrawingContext drawing)
    {
        double diameter = Width, unit = diameter / 16;
        double stroke = Math.Max(1, 1.5 * unit), icon = Math.Round(9 * unit);
        var middle = new Point(diameter / 2, diameter / 2);
        int? percent = _device.Percent;
        DevicesView.Ring(drawing, middle, diameter, stroke, percent is { } p ? Devices.Clamp(p) / 100.0 : null, _ring, look: _look);
        if (percent is null) drawing.PushOpacity(.5);
        DeviceGlyphs.Draw(drawing, _device.Kind, new Rect(middle.X - icon / 2, middle.Y - icon / 2, icon, icon), _look.Primary);
        if (percent is null) drawing.Pop();
        if (_device.Charging && percent is not null)
            DevicesView.Badge(drawing, middle, (diameter - stroke) / 2, Math.Round(7.5 * unit, MidpointRounding.AwayFromZero), _ring, look: _look);
    }
}
