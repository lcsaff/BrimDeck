# Native presentation H1

The wire protocol stays at 1. Authors using these fields declare requiredFeatures: ["declarative-ui-v2"]. Unknown required features are refused; an old host refuses this feature rather than silently accepting an incomplete page. BrimDeck.PluginSdk 1.1.0 is the fixed H1 author attachment. SDK 1.2.0 also supports H1.

PluginContribution.Layout is optional: flow preserves the legacy layout, split-editor allocates a toolbar and continuous equal-width editor columns, settings-form aligns form labels and descriptions. Omitting Layout preserves the old rendering path for old plugins.

PluginControl adds row and these optional properties:

| Property | Values and meaning |
| --- | --- |
| Variant | default; toolbar/trailing/field-row on row; icon on an icon button; icon-badge on an icon group containing one status/dot; dot on status; editor on non-secret input/output; section on group; hotkey on a single-line non-secret input. |
| Icon | languages, arrow-right-left, copy, scan-text, settings-2, eye, eye-off, radar, plug-zap, shield-check. Icons are accepted on buttons and icon-badge groups. |
| LabelMode | visible (default), accessible. Accessible retains the automation name while removing the visible label row. |
| Description / Placeholder | Optional text. Never put credentials into status values or descriptions. |
| Alignment | start, end, stretch. End children attach to the end of an available row. |

Illegal variants and combinations are rejected. IDs remain unique within each contribution; limits remain 256 controls and eight nesting levels. A narrow toolbar wraps groups while retaining equal editor columns and the configured font size.

PluginControlUpdate retains the original (Id, Value, Append, Enabled) constructor. Tone is neutral (default), positive, negative or muted; Visible defaults to true. Updates preserve absent properties. Snapshot dictionaries $enabled, $tones and $visible describe the accumulated presentation state. Values and these dictionaries are recovered together when the receiver requests a snapshot after a sequence gap. A superseded generation cannot replace current business state.

Icon buttons keep their vector shape when Value changes; the value updates the tooltip and automation name. A read-only output can show ordinary content or plugin-supplied error text with muted tone. The host does not interpret business text to choose colors.

PluginContext.ShowSettingsAsync(contributionId, cancellation) uses show-settings, not show-page. The target must be an active settings contribution owned by the requesting plugin. The host checks ownership, installed/enabled state and cancellation on its Dispatcher.

Panel pages use their actual PanelLook; settings pages use SettingsPalette. Theme changes update brushes and layout in place, preserving editor identity, text, selection, focus and scroll.

Use the release's renderer-ui-contract.json to select an accepted host/SDK combination. A source build or an earlier checkpoint preview is not a published compatibility guarantee.
