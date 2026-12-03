using BrimDeck.Core;
using System.Windows;

namespace BrimDeck.DesktopContracts;

public sealed record DesktopPromptAction(string Label, Func<Task> Invoke);
public sealed record DesktopPrompt(string Key, string Title, string Body)
{
    public int Priority { get; init; }
    public TimeSpan? Duration { get; init; } = TimeSpan.FromSeconds(5);
    public IReadOnlyList<DesktopPromptAction> Actions { get; init; } = [];
    public Func<DeckSettings, bool>? VisibleOn { get; init; }
    public Action? Dismiss { get; init; }
    public Func<IDesktopPromptSurface, CancellationToken, IDesktopPromptVisual>? Presentation { get; init; }
}

// Shape coordinates are unscaled by DPI and local to the monitor in the edge frame.
// MonitorPixels is the actual monitor rectangle, including its desktop origin.
public sealed record DesktopPromptGeometry(EdgeFrame Frame, CollapsedShape Shape, Rect MonitorPixels, double Dpi,
    double Scale, bool Expanded, bool Suppressed, bool Preview)
{
    public string? ProfileId { get; init; }
}

public interface IDesktopPromptSurface
{
    Window Owner { get; }
    FrameworkElement? SurfaceVisual => null;
    DeckSettings Settings { get; }
    DesktopPromptGeometry Geometry { get; }
    Rect? CompactBounds(string contributionId);
    void FadeCompact(Action done);
    void SetCovered(bool covered, bool reveal = false);
    void SetLeaseHeld(bool held);
    void ExtendLease(TimeSpan minimumRemaining);
    void OpenPage(string contributionId, string? itemId, bool keyboard);
    event Action? GeometryChanged;
    event Action? Closed;
}

public interface IDesktopPromptVisual : IDisposable
{
    void Show();
    void Withdraw(bool immediate);
}

// Optional destination for basic prompts published by a contribution.
public interface IDesktopPromptReceiver
{
    void ReceivePrompt(string source, DesktopPrompt prompt);
}

// Optional state for a contributed command. The tray evaluates its label whenever its menu opens.
public interface IDesktopCommandState
{
    bool CanExecute(string id);
    string? Label(string id);
}
