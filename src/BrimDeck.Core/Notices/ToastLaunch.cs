namespace BrimDeck.Core.Notices;

// The two attributes of a toast's root element that say what clicking it does.
public readonly record struct ToastLaunch(string Launch, string ActivationType);
