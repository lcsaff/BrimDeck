namespace BrimDeck.Core;

// What a gesture over the expanded music page does. Saved as numbers, so new members go at the end.
// VolumeUp and VolumeDown change the system volume; PlayerVolumeUp and PlayerVolumeDown change only the current player's volume
// in the system's volume mixer.
public enum MusicGestureAction { None, NextTrack, PreviousTrack, NextPlayer, PreviousPlayer, PlayPause, VolumeUp, VolumeDown, PlayerVolumeUp, PlayerVolumeDown }
