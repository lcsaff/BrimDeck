namespace BrimDeck.Core;

public static class TextOverflow
{
    // How far the text overhangs its room, in whole device pixels (scale: device pixels per DIP). The small allowance keeps
    // rounding noise from starting a one-pixel scroll.
    public static double Overflow(double textWidth, double room, double scale)
    {
        if (scale <= 0 || double.IsNaN(textWidth) || double.IsNaN(room)) return 0;
        return Math.Max(0, Math.Ceiling((textWidth - room) * scale - .01) / scale);
    }
}
