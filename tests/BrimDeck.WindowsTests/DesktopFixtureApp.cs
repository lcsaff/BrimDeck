using System.Windows;
using BrimDeck.Core;

namespace BrimDeck;

// Source-linked presentation helpers read this property only; no production App is started.
public sealed class App : Application
{
    public DeckSettings Settings { get; } = new();
}
