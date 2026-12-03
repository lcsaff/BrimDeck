namespace BrimDeck.Core.Mail;

// Where a mailbox is reached. Tls is off only for the tests' local server; every real mailbox is IMAP over TLS (MailProviders.Port).
public sealed record MailEndpoint(string Host, int Port, string UserName, bool Tls = true);

// What signs the user in: the authorization code or app password as typed, or an OAuth access token (Microsoft).
public sealed record MailSecret(string? Password, string? AccessToken = null);

// The saved code or sign-in is missing or can no longer be used: the user has to give it again.
public sealed class MailSecretException(string message) : Exception(message);

// A message new to the inbox, as much of it as a notice shows.
public sealed record MailMessage(uint UidValidity, uint Uid, string FromName, string FromAddress, string Subject, string Preview, DateTimeOffset Date);

// Connecting: signing in. Watching: signed in, new mail is noticed. Retrying: the server could not be reached or dropped the
// connection, and another attempt follows by itself. Refused: the server turned the sign-in down; nothing is tried again until
// the user gives the code again or asks to (several wrong attempts can get an account locked).
public enum MailState { Connecting, Watching, Retrying, Refused }
public sealed record MailStatus(MailState State, string Detail = "");

// What a Microsoft sign-in gives: a short-lived access token for IMAP, and the refresh token that gets the next one. Only the
// refresh token is saved (encrypted, as an authorization code is). Address is the mailbox of the account the user signed in to
// (from the ID token of a sign-in; null on a refresh).
public sealed record MicrosoftTokens(string Access, string Refresh, DateTimeOffset Expires, string? Address = null);
