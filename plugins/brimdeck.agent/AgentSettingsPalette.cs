namespace BrimDeck.Agent;
internal sealed record AgentSettingsPalette(bool Dark)
{
    public string Surface => Dark ? "#141416" : "#FCFCFD";
    public string Sidebar => Dark ? "#0D0D0F" : "#F3F3F5";
    public string Primary => Dark ? "#F1F1F4" : "#202027";
    public string Secondary => Dark ? "#A5A5AF" : "#62626F";
    // At least 4.5:1 on the surface and on inset fields, where units and hints in this color sit.
    public string Tertiary => Dark ? "#8E8E9A" : "#6B6B78";
    public string Divider => Dark ? "#2D2D33" : "#E0E0E6";
    public string RowDivider => Dark ? "#242429" : "#EDEDF1";
    public string Inset => Dark ? "#25252B" : "#EFF0F4";
    // A segmented control's track on an inset card (the clock's options): a step deeper than the card, as the inset is below the surface.
    public string InsetTrack => Dark ? "#18181C" : "#E3E4EA";
    public string Input => Dark ? "#202026" : "#FFFFFF";
    public string Popup => Dark ? "#222227" : "#FCFCFD";
    public string Border => Dark ? "#42424B" : "#CED1DA";
    // The edge of what takes input (text and number fields, drop-downs, a switch's off track): at least 3:1 against the surface,
    // the inset and the input fill (WCAG 1.4.11, SW-07). Frames and dividers keep the lighter Border.
    public string InputBorder => Dark ? "#6F6F79" : "#848997";
    public string Accent => Dark ? "#88B0EE" : "#347BDF";
    // Text that says something failed or is unavailable.
    public string Negative => Dark ? "#F0A6AA" : "#B12E3A";
    // Text and its dot for something to look at that still works, less well (WeChat closed to the tray, noticed by its flash
    // only; a sensor's stop; a theme about to be overwritten).
    public string Caution => Dark ? "#E8B04B" : "#B7791F";
    // A status dot for something set up and working: at least 3:1 against the surface (WCAG 1.4.11).
    public string Positive => Dark ? "#5DC98C" : "#2F9E5E";
    // A link inside running text: at least 4.5:1 against the surface, so it reads as text and stands apart from it.
    public string Link => Dark ? "#88B0EE" : "#2374DE";
}
