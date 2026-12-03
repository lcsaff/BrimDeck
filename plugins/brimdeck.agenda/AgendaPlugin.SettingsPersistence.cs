using System.Text.Json.Nodes;
using BrimDeck.Core;
namespace BrimDeck.Agenda;
public sealed partial class AgendaPlugin
{
    public bool CanResetSettings(string contributionId,string group)=>contributionId=="brimdeck.agenda.settings";
    public void ResetSettings(string contributionId,string group,string? profileId,PanelPalette currentPalette)
    {
        if(!CanResetSettings(contributionId,group))return;
        var defaults=new DeckSettings();
        EditAgendaSettings(settings=>
        {
            settings.AgendaStripMode=defaults.AgendaStripMode;settings.AgendaStripEvents=defaults.AgendaStripEvents;
            settings.AgendaStripTodos=defaults.AgendaStripTodos;settings.AgendaStripNote=defaults.AgendaStripNote;
            settings.AgendaStripEventForm=defaults.AgendaStripEventForm;settings.AgendaStripTodoForm=defaults.AgendaStripTodoForm;
            settings.AgendaWeekStart=defaults.AgendaWeekStart;settings.AgendaEventMinutes=defaults.AgendaEventMinutes;
            settings.AgendaRemindTimed=defaults.AgendaRemindTimed;settings.AgendaRemindAllDay=defaults.AgendaRemindAllDay;
            settings.AgendaSnoozeMinutes=defaults.AgendaSnoozeMinutes;settings.AgendaLeftTodos=defaults.AgendaLeftTodos;
            settings.AgendaDoneTodos=defaults.AgendaDoneTodos;settings.AgendaFromNotices=defaults.AgendaFromNotices;
        });
    }
    private void EditAgendaSettings(Action<DeckSettings> change)
    {
        if(_context is not {} context||context.Lifetime.IsCancellationRequested)return;
        var settings=Habits.Copy();
        var before=PluginSettings.Read(settings,"brimdeck.agenda",null);
        change(settings);
        var after=PluginSettings.Read(settings,"brimdeck.agenda",null);
        var saved=context.ReadSettings(null)?.AsObject()??new JsonObject();
        foreach(var pair in after)
            if(!JsonNode.DeepEquals(pair.Value,before[pair.Key]))saved[pair.Key]=pair.Value?.DeepClone();
        context.WriteSettings(null,saved);_center?.ApplySettings();
    }
}
