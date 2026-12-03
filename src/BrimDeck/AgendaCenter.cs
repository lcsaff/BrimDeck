using System.Windows;
using BrimDeck.Core;

namespace BrimDeck;

// Shared notice-editor fields use the current planner defaults even when no planner view is open.
internal static class AgendaCenter
{
    private static readonly DeckSettings Defaults = new();
    internal static DeckSettings Habits => (Application.Current as App)?.Settings ?? Defaults;
}
