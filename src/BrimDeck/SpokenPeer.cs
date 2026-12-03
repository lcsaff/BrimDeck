using System.Windows;
using System.Windows.Automation.Peers;

namespace BrimDeck;

// What a screen reader gets from a drawn element: one text with the name, since the element draws its readings instead of holding controls.
internal sealed class SpokenPeer : FrameworkElementAutomationPeer
{
    private readonly Func<string> _name;
    public SpokenPeer(FrameworkElement owner, Func<string> name) : base(owner) => _name = name;
    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Text;
    protected override string GetClassNameCore() => Owner.GetType().Name;
    protected override string GetNameCore() => _name();
    protected override bool IsContentElementCore() => true;
    protected override bool IsControlElementCore() => true;
}
