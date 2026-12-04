# Independent custom view example

Requires .NET SDK 10 for authoring, BrimDeck with custom-webview-v1, and the Microsoft Edge WebView2 Evergreen Runtime on the user machine.

Reference only BrimDeck.PluginSdk 1.3.0 from the supplied NuGet attachment. Restore using a NuGet.Config pointing to that attachment, then publish Studio.csproj for win-x64 with self-contained=true. Run the attachment's brimpack.exe with plugin.json and the published payload directory. No host project reference is needed.

The native example declares `navigationIcon: "languages"` to demonstrate the page tab icon. It also works on web page contributions. BrimDeck 1.4.0-alpha.5 and later render the icon. Older compatible hosts show the dot.

ui/ owns the grid, SVG, Canvas, drag ordering, CSS animations and responsive layout. The host injects brimView automatically; use sendEvent, onState, onContext and setViewState. The business process receives PluginViewEvent and publishes complete JSON states with UpdateViewAsync.

Context includes visibility and reducedMotion. Respect both for requestAnimationFrame work. The host also suspends an offscreen Runtime. Session input stays in memory unless the plugin explicitly saves it.

The example includes a custom page with native settings and a native page with custom settings. To make a UI-only v2, change only ui/ assets and the package version. Preserve the package ID; users import the new package without rebuilding BrimDeck.
