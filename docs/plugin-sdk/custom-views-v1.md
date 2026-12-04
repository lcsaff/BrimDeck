# Custom web views V1

Authors reference BrimDeck.PluginSdk 1.2.0 and declare requiredFeatures: ["custom-webview-v1"]. The protocol remains 1. A plugin can mix a custom page and native settings, or a native page and custom settings; native H1 fields additionally require declarative-ui-v2.

## Manifest and package

Add view: { "type": "web", "entry": "ui/index.html", "bridgeVersion": 1 } to a page or settings contribution. Without View, or with Type declarative, the host uses native controls. A web contribution cannot also have a nonempty Controls collection or a declarative Layout. Unknown types/bridge versions, traversal paths, and entries missing from the authenticated package inventory are rejected.

Keep HTML, CSS, JavaScript, SVG, images and fonts in the plugin payload. brimpack hashes them with the executable and dependencies. Existing exclusions for credentials and local configuration still apply. At runtime, the host serves only inventory-listed files from this installed package version and verifies their length, SHA-256 and filesystem boundaries. It refuses links, executables served as web assets, remote navigation, popups opening external windows, downloads and permissions.

Business networking remains in the independent plugin process. The view can fetch its own packaged JSON/assets. Host WPF objects and arbitrary host methods are not exposed.

## Public JavaScript bridge

The host injects the SDK's brim-view.js before the page script. Its matching brim-view.d.ts is included in the NuGet attachment and sdk/web/. Do not construct private wire messages.

- brimView.sendEvent(name, payload) sends a business event to this plugin instance.
- brimView.onState(listener) receives complete replacement JSON states and returns an unsubscribe function.
- brimView.onContext(listener) receives host context and returns an unsubscribe function.
- brimView.setViewState(value) preserves at most 64 KiB of transient UI state in host memory for reloads. Restore it from context.viewState once when a document initializes. Reassigning an editable element's value on every context update interrupts selection and IME composition.

Subscribe in your page script. SDK messages sent before the first context are bounded and queued. Invalid names, excessive payloads and obsolete document messages are rejected. State sequence/generation and contribution/instance routing are bound by the host; a page cannot choose another plugin as its event target.

The C# business handler is PluginBase.ViewAsync(PluginViewEvent, CancellationToken). The event contains ContributionId, ViewInstanceId, Event, Payload and Generation. Publish a complete state using PluginContext.UpdateViewAsync(instance, generation, JsonNode, cancellation). Snapshots, view-state updates and reloads use the same ordered state. On final disposal, the host sends the lifecycle event closed; release per-instance business resources in that handler. The SDK removes the saved snapshot even if the handler fails. Hidden and reloaded views retain their snapshot. V1 does not provide arbitrary DOM commands.

## Host context and input

View.PreferredWidth (320–1200 DIP) and View.PreferredHeight (160–900 DIP) optionally request a panel size including host navigation. The default web panel is 760×400 DIP. The host clamps hints to its work area, and the settings shell may ignore them. Always lay out the document using the actual context width and height.

Context contains available width/height in DIP, DPI, primary/secondary/surface/accent colors, font family/size, language, visibility, focus and reducedMotion. Size, DPI, theme and focus changes notify the existing document. Use CSS custom properties --brim-primary, --brim-secondary, --brim-surface, --brim-accent and --brim-font.

Respect visible and reducedMotion for Canvas/requestAnimationFrame work. The bridge pauses running CSS animations when appropriate, and the host suspends the Runtime while offscreen. Tab navigation, editing, selection, IME and copy belong to the page. In the floating panel, Escape belongs to the host and collapses the panel; it is not simultaneously delivered as a page action. Settings contexts report their own Escape ownership.

The host retains its outer shell, navigation, expansion/collapse animation, positioning and clipping. Plugins own their internal layout, SVG/Canvas, responsiveness, drag behavior and animation. Package changes can replace these without rebuilding BrimDeck. There is no public arbitrary in-process WPF assembly embedding API.

Use Pointer Events for internal drag/reordering, as the Studio template does. Native HTML Drag and Drop / external file drops are not supported by this V1 WPF composition container: the selected control does not forward the OLE drop target. Microsoft's [composition drag-and-drop guidance](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/overview-features-apis#drag-and-drop) describes that separate forwarding requirement. Pointer capture, movement and release remain page-owned interactions; no plugin-specific drag logic runs in the host.

## Runtime and recovery

The host uses WebView2CompositionControl rather than an HWND-based embedded browser, so WPF overlays and transparent island clipping remain part of the composition. See [Microsoft's WPF guidance](https://learn.microsoft.com/en-us/microsoft-edge/webview2/platforms/wpf). The SDK is pinned to [Microsoft.Web.WebView2 1.0.4370.26](https://www.nuget.org/packages/Microsoft.Web.WebView2/1.0.4370.26).

Install the official Microsoft Edge WebView2 Evergreen Runtime 158.0.4370.45 or newer on Windows 10/11 x64 (host minimum build 19041; this desktop validation used Windows 10 build 19045). This release locks the supported floor to the tested Runtime 158.0.4370.45; older runtimes report webview2-runtime-unsupported. Native plugins do not initialize WebView2. Custom views use isolated ephemeral browser profiles; default business snapshots and transient UI state stay in memory, and package resources are served with no-store.

Runtime absence, unsupported composition, navigation failure and renderer failure appear as explicit plugin-view hosting errors, with a reload action. They are not translated into business-service failures or silently changed into native forms. Reload restores the business snapshot. Disable/uninstall revokes the bridge and disposes only owned controls; it does not kill other active views or shared browser processes.

The independent native business process retains its existing Windows permissions. View isolation does not turn that process into a complete sandbox.

Use templates/custom-webview-plugin from the SDK attachment. The host/SDK/checksum and acceptance evidence must match renderer-ui-contract.json.
