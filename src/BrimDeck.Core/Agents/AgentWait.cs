namespace BrimDeck.Core.Agents;

// How a sender's wait for a coding agent's approval or question ends (AgentShows.Wait). Tell: nobody waits, the notice only
// tells (AgentAsks.Tell) and the tool asks in its own window. Island: the wait lasts as long as the notice is on the island
// (For), and then ends as an expired one does, though not while a panel is open. Long: the tool shows its own prompt beside
// the island, so the wait lasts up to NoticeProtocol.MaxTimeoutMs, until either is answered.
public enum AgentWaitKind { Tell, Island, Long }

public readonly record struct AgentWait(AgentWaitKind Kind, TimeSpan For);
