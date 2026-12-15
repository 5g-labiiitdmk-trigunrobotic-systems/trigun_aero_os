# ADR-0014: Desktop UI restyled to the owner's design (dark and light themes)

- **Status:** Proposed (the owner asked for the design to be matched "exactly"; the items marked provisional need confirmation)
- **Date:** 2026-12-15
- **Evidence labels:** Documented (owner's Claude Design canvas of 2026-12-15: 9 screens in dark and light, plus a WPF token sheet) / Proposed (items marked provisional)
- **Supersedes in part:** ADR-0012 decision 1 (layout reference). ADR-0012 decisions 2 to 7 still apply.

## Context

On 2026-12-15 the owner sent a new design for every screen and said "it should be exactly same". The design asks for a professional ground-station look: a dark theme by default and a light theme, a theme switch in Settings, a map-first Mission Control, compact instrument-style telemetry, and a token sheet (colours for both themes, type scale, radii, spacing, layout sizes and rules such as "no shadows" and "status colours always with a label").

The design also shows features the application does not have yet: MAVLink and serial link settings, satellite and terrain imagery, flight mode and armed state, vertical speed, mission progress and ETA, pre-flight checks beyond mission validation, an alert toast and an abort confirmation, live fleet state, safety-limit settings and density settings. The flight-control buttons are still bound by ADR-0012 decision 3 (no command code until a safety specification is approved).

## Decision

1. **The design is the visual reference for every screen.** Colours, type, spacing and layout sizes come from the design's token sheet: status strip 28 px, toolbar 30 px, rail 168 px (48 px collapsed), panel headers 24 px, buttons 26 px, control strip 38 px, minimum window width 1,100 px, no shadows.
2. **Two palettes with the same keys.** `Themes/Palette.Dark.xaml` and `Themes/Palette.Light.xaml` hold only `Brush.*` colours with identical keys. `ThemeManager` swaps the merged dictionary at run time, so every palette colour is read with `DynamicResource`. Architecture tests check that both palettes define the same keys and that no XAML reads a palette brush with `StaticResource`. Hand-drawn controls (map, PFD, charts, meters) read brushes when they draw and redraw on a theme change.
3. **The theme is a per-user preference.** Settings offers Dark, Light and "Match Windows". The choice, and whether the rail is collapsed, are saved per Windows user in `Settings/Preferences/<user>.json` under the data root (ADR-0007), through the new `IUserPreferenceStore`. A damaged file reads as empty. Dark is the default.
4. **Fonts and icons.** IBM Plex Sans and IBM Plex Mono (SIL Open Font License 1.1, a permissive licence that allows bundling) are embedded; the licence text ships beside the program. Telemetry numbers use Plex Mono. The design's line icons are stored as vector geometry and drawn by one `IconView` control.
5. **Only real data is shown (provisional, asked on the decision card of 2026-12-15).** Parts of the design with nothing behind them are drawn in place but disabled, or show "—", with a tooltip that says why. Nothing is invented. This covers satellite and terrain map modes, MODE and ARMED in the status strip, link settings other than the test protocol, and density settings.
6. **Flight controls keep ADR-0012 decision 3.** The control strip (Arm, Takeoff, Land, RTL, Pause, ABORT) uses a dashed "unavailable" style, is disabled, and carries the safety-specification tooltip. The abort and RTL confirmation dialogs are not built until the specification is approved.

## Consequences

- The screens match the design in both themes; the CI UI test now captures every screen in dark (01 to 09) and in light (10 to 18).
- Adding a colour means adding it to both palettes, or the architecture test fails.
- The features listed in the context section stay to be built in later tasks, if the owner wants them.

## Owner confirmation needed

- Decision 5: whether the missing features should be built in follow-up tasks or left out of the screens.
- Decision 3: whether the theme should be per Windows user (as built) or one setting for the whole PC.
