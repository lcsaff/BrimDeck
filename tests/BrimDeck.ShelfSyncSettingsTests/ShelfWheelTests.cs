using BrimDeck.Transfer;

internal static class ShelfWheelTests
{
    public static void Run(Action<string, bool> check)
    {
        var origin = DateTimeOffset.Parse("2026-12-03T00:00:00Z");
        int flips = 0, rowPackets = 0;
        bool row = false, enabled = true, live = true;
        ShelfWheelRouting Build() => new(() => live, () => enabled, () => flips++, _ => row, _ => rowPackets++);
        var wheel = Build();
        bool Feed(int delta, bool horizontal, int milliseconds) => wheel.WheelAt(delta, horizontal, origin.AddMilliseconds(milliseconds));
        check("A partial native shelf swipe is consumed without switching early", Feed(60, true, 0) && flips == 0);
        Feed(60, true, 8);
        check("A complete native swipe switches one stacked card", flips == 1);
        Feed(120, true, 16); Feed(30, true, 40);
        check("Coasting native packets do not switch the card back", flips == 1);
        check("Vertical packets remain available to the normal scroll viewer", !Feed(120, false, 50));
        Feed(-60, true, 58); Feed(-60, true, 66);
        check("A diagonal gesture cannot switch even after its horizontal direction reverses", flips == 1);
        Feed(120, true, 500);
        check("A genuine new swipe after quiet switches again", flips == 2);

        wheel = Build(); flips = 0; rowPackets = 0; row = true;
        Feed(60, true, 1000); row = false; Feed(60, true, 1010);
        check("A row-owned gesture stays on that row throughout its coast", rowPackets == 2 && flips == 0);
        Feed(-120, true, 1020);
        check("Reversing from a row endpoint reevaluates routing and switches the page", rowPackets == 2 && flips == 1);
        wheel = Build(); flips = 0; rowPackets = 0; row = false;
        Feed(60, true, 2000); row = true; Feed(60, true, 2010);
        check("A swipe bringing files forward cannot push the newly exposed row", flips == 1 && rowPackets == 0);
        wheel = Build(); flips = 0; rowPackets = 0; enabled = false; row = true;
        check("The file row can still scroll with card swipe switching disabled", Feed(120, true, 3000) && rowPackets == 1 && flips == 0);
        row = false;
        check("Disabled card switching passes a page-owned horizontal packet through", !Feed(-120, true, 3010));
        enabled = true; live = false; wheel = Build();
        check("A held or inactive shelf does not switch cards", !Feed(120, true, 4000) && flips == 0);
    }
}
