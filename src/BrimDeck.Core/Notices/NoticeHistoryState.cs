namespace BrimDeck.Core.Notices;

// Unreadable: the file is there but damaged (not BrimDeck's, not decryptable); "clear" replaces it. Unavailable: the file or
// its folder cannot be reached right now (in use, offline, a drive not mounted); BrimDeck reads it again later and writes
// nothing over it meanwhile (core-M4). Denied: the file is there but this account may not read it (made by BrimDeck running
// as administrator, say); it is read again later like Unavailable, and "clear" may replace it (C-L15). Refused: the folder,
// or the file in it, is a link, or the folder is not the user's own (sec-M1, S1); nothing is read from or written to it.
public enum NoticeHistoryState { Empty, Loaded, Unreadable, Unavailable, Refused, Denied }
