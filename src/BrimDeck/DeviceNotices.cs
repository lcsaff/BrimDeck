using System.Windows;
using System.Windows.Media;
using BrimDeck.Core;
using BrimDeck.Core.Notices;
using BrimDeck.Native;

namespace BrimDeck;

// A device notice's mark, drawn as the collapsed row draws a device (DeviceStrip) and as large as a notice's icon: the ring whose arc
// is the charge, in the device's color for its state (DeviceInks), the device's icon in its middle, faint with no reading, and the
// bolt at its lower right while charging. Every part is placed from the element's own middle.
internal sealed class DeviceNoticeMark : FrameworkElement
{
    private readonly DeviceBattery _device;
    private readonly double _scale;
    private readonly string _ring;
    private readonly PanelLook _look;

    public DeviceNoticeMark(DeviceBattery device, double size, double scale, DeviceInks inks, PanelLook look)
    {
        _device = device; _scale = scale; _look = look; _ring = inks.Ring(device);
        Width = size; Height = size;
        IsHitTestVisible = false;
    }

    protected override void OnRender(DrawingContext drawing)
    {
        // The collapsed row's proportions: a ring of 16 with a stroke of 1.5, an icon of 9 and a bolt of 7.5, taken to this size.
        double ring = Width, grow = ring / (16 * _scale), stroke = Math.Max(1, 1.5 * _scale * grow), icon = Math.Round(9 * _scale * grow);
        var middle = new Point(ring / 2, ring / 2);
        int? percent = _device.Percent;
        DevicesView.Ring(drawing, middle, ring, stroke, percent is { } p ? Devices.Clamp(p) / 100.0 : null, _ring, look: _look);
        if (percent is null) drawing.PushOpacity(.5);
        DeviceGlyphs.Draw(drawing, _device.Kind, new Rect(middle.X - icon / 2, middle.Y - icon / 2, icon, icon), _look.Primary);
        if (percent is null) drawing.Pop();
        if (_device.Charging && percent is not null)
            DevicesView.Badge(drawing, middle, (ring - stroke) / 2, Math.Round(7.5 * _scale * grow, MidpointRounding.AwayFromZero), _ring, look: _look);
    }
}
