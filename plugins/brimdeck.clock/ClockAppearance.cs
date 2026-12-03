using BrimDeck.Core;

namespace BrimDeck.Clock;

internal sealed record ClockAppearance
{
    public ClockStyle ClockStyle { get; set; }
    public ClockColor ClockColor { get; set; }
    public string ClockCustomColor { get; set; } = ClockColors.DefaultCustom;
    public List<string> ClockGradient { get; set; } = [.. ClockColors.Sunset];
    public bool Clock24Hour { get; set; } = true;
    public bool ClockSeconds { get; set; }
    public bool ClockDate { get; set; }
    public ClockDatePosition ClockDatePosition { get; set; }
    public ClockDateFormat ClockDateFormat { get; set; }
    public ClockWeekday ClockWeekday { get; set; }
}
