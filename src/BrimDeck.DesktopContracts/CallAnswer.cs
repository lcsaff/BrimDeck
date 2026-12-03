namespace BrimDeck.Native;

// How the user answers a ringing call from the notices page: declines it, answers it as the caller asked (video for a video
// call), or answers a video call with voice only (where the call window offers that, as Feishu's does).
public enum CallAnswer { Decline, Accept, Voice }
