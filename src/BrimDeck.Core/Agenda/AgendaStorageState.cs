namespace BrimDeck.Core.Agenda;

// How reading agenda.json went. Empty: there is no file yet. Loaded: read. Recovered: the file could not be understood; it was
// renamed (KeptAs) and the planner starts empty. Unavailable (the file is in use, the drive does not answer) and Denied (no
// permission): nothing was read, and nothing may be written until a later reading succeeds.
public enum AgendaReadState { Empty, Loaded, Recovered, Unavailable, Denied }

public sealed record AgendaRead(AgendaReadState State, AgendaData Data, string? KeptAs = null)
{
    // The file may be written over: it was read, or there was none (left), or it was moved aside.
    public bool Writable => State is AgendaReadState.Empty or AgendaReadState.Loaded or AgendaReadState.Recovered;
}
