using BrimDeck.Protocol;

namespace BrimDeck.Core.Notices;

public static class HookNoticeFallback
{
    // Makes of the ask the notice that only tells.
    public static void Tell(NoticeMessage ask)
    {
        ask.Wait = null; ask.Holds = null; ask.TimeoutMs = null; ask.Actions = null; ask.Questions = null;
        ask.Level = "persistent";
        if (string.IsNullOrWhiteSpace(ask.Body)) ask.Body = Loc.T($"请在 {ask.AppName} 中处理", $"Answer it in {ask.AppName}");
    }
}
