namespace BrimDeck;

public partial class App
{
    internal void CollapseOtherRegisteredPanels(RegisteredPanelWindow opened)
    {
        foreach (var panel in _registeredPanels.Values.Where(panel => panel != opened && panel.Expanded).ToArray())
            panel.SetExpanded(false);
    }
}
