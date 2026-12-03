using System.Windows;
using System.Windows.Controls;
using BrimDeck.Core;
using BrimDeck.Core.Agenda;
using BrimDeck.DesktopContracts;

namespace BrimDeck.Agenda;

internal sealed class AgendaViewHost(IDesktopPlatform desktop, string? profile, IAgendaData data) : IAgendaViewHost
{
    public IPanelPalette Look { get; } = desktop.Palette(profile);
    public IAgendaData AgendaData => data;
    public DeckSettings PanelSettings { get; } = desktop.Profile(profile);
    private Control? _typing;
    public void AgendaKeyboard(TextBox box)
    {desktop.ConfigureTextInput(box);box.GotKeyboardFocus+=(_,_)=>_typing=box;}
    public void AgendaBeginTyping(Control box) {_typing=box;desktop.BeginTextInput(box);}
    public void AgendaEndTyping() {if(_typing is {} box)desktop.EndTextInput(box);}
    public void AgendaSettingsEdited() => desktop.SaveProfile(profile, PanelSettings);
    public bool AgendaNoticeKept(string id) => desktop.Provider<INoticesDesktop>()?.Hub.Find(id) is not null;
    public void AgendaOpenNotice(string id)
    {
        if (desktop.Provider<INoticesDesktop>()?.Hub is not { } hub || hub.Find(id) is null) return;
        desktop.Reveal<INoticesDesktop>(id);
        hub.MarkViewed(id);
    }
    public FrameworkElement AgendaSourceIcon(AgendaSource source, double size) =>
        desktop.IconPlate(source.AppName, source.Icon is { } icon && icon.StartsWith("glyph:", StringComparison.Ordinal)
            && BrimDeck.Core.Notices.NoticeGlyphs.Kind(icon[6..]) is { } glyph ? BrimDeck.Core.Notices.NoticeGlyphs.PathData(glyph) : null,
            size, Look.ColorOf("textPrimary"));
}
