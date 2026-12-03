using System.Text.Json.Serialization;
using BrimDeck.Protocol;

namespace BrimDeck.Core.Agents;

// What a coding agent's session is doing, as its hooks report it (NoticeMessage of type "agent").
public enum AgentState { Started, Working, Approval, Question, Done, Idle, Ended }

// One session of a coding agent. Harness is the tool's id (AgentHarnessIds), Name the name it is shown by; Project the folder
// it works in (its last part); Prompt what it was last asked; Message what it said last. Since: when its current task began,
// the start of the working turn (a wait for the user within it does not start it again); the collapsed row counts from it.
public sealed record AgentSession(string Harness, string Name, string Id, AgentState State, string Project, string Prompt, string Message,
    DateTimeOffset StartedAt, DateTimeOffset UpdatedAt)
{
    [JsonIgnore] public string Key => Harness + "\u0001" + Id;
    public DateTimeOffset Since { get; init; } = UpdatedAt;
    // While it waits for the user: the mark of the tool call it waits on (NoticeMessage.Call), when its hook gave one.
    public string? Call { get; init; }
    // The file the tool writes the session to, when its hook names one (AgentTranscripts).
    public string? Transcript { get; init; }
    // The session's name in its tool, read from the tool's own files (AgentTitles); null when none was read.
    public string? Title { get; init; }
    // The first prompt BrimDeck saw, which names the session when its tool gives no name.
    public string FirstPrompt { get; init; } = "";
    // Its turns as BrimDeck saw them, the oldest first, the newest last (at most AgentSessions.TurnLimit).
    public IReadOnlyList<AgentTurn> Turns { get; init; } = [];

    // What the notices page calls the session: its name in its tool, else its first prompt, else its folder, else its tool.
    [JsonIgnore] public string Shown => Title is { Length: > 0 } title ? title : FirstPrompt.Length > 0 ? FirstPrompt : Project.Length > 0 ? Project : Name;

    // The state the notices page shows: a finished turn stays finished there until the next prompt, while the collapsed row lets
    // it go idle after a while (AgentSessions.DoneFor).
    [JsonIgnore] public AgentState PageState => State == AgentState.Idle && Turns.Count > 0 && Turns[^1].End == AgentTurnEnd.Done ? AgentState.Done : State;
}

// How a turn ended: it still runs (or waits for the user), it finished, the user stopped it, or the session fell silent with no
// word of how it ended (a terminal closed, BrimDeck not running then).
public enum AgentTurnEnd { Running, Done, Stopped, Unknown }

// One turn of a session: the prompt that started it, when it started and ended, how, and the last thing the agent said in it.
public sealed record AgentTurn(string Prompt, DateTimeOffset StartedAt, DateTimeOffset? EndedAt, AgentTurnEnd End, string Reply);
