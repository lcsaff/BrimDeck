namespace BrimDeck.Core.Agents;

// The key (NoticeMessage.ReplaceId) of the notice an agent's hook sends for an approval or a question, so that BrimDeck knows
// which session an answer on the island belongs to: "agent:<harness>:<session>". One session asks one thing at a time.
public static class AgentKeys
{
    private const string Prefix = "agent:", DonePrefix = "agent-done:", StartPrefix = "agent-start:";

    public static string For(string harness, string session) => BrimDeck.Protocol.AgentKeysWire.For(harness, session);

    // The key of the notice BrimDeck itself posts when a session starts (AgentCenter): "agent-start:<harness>:<session>".
    public static string Start(string harness, string session) => StartPrefix + harness + ":" + session;

    public static (string Harness, string Session)? Ask(string? replaceKey) => Split(replaceKey, Prefix);
    public static (string Harness, string Session)? Done(string? replaceKey) => Split(replaceKey, DonePrefix);
    public static (string Harness, string Session)? Started(string? replaceKey) => Split(replaceKey, StartPrefix);

    // The tool any notice of an agent's session is from: an approval or a question (Ask), a finished turn ("agent-done:<harness>:
    // <session>", AgentKeysWire.Done) or its start (Start). Null for every other notice.
    public static string? Harness(string? replaceKey) => (Split(replaceKey, Prefix) ?? Split(replaceKey, DonePrefix) ?? Split(replaceKey, StartPrefix))?.Harness;

    private static (string Harness, string Session)? Split(string? replaceKey, string prefix)
    {
        if (replaceKey is null || !replaceKey.StartsWith(prefix, StringComparison.Ordinal)) return null;
        int split = replaceKey.IndexOf(':', prefix.Length);
        return split > prefix.Length && split < replaceKey.Length - 1 ? (replaceKey[prefix.Length..split], replaceKey[(split + 1)..]) : null;
    }
}
