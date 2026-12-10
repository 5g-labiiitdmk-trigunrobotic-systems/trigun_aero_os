# UI/UX specification (to do)

The blueprint deferred visual design to a separate UI/UX specification (section 21). That specification has not been written yet.

On 2026-12-10 the owner sent a Mission Control mockup (`design/mission-control-mockup.png` in the project files). Phase 6 uses it as the layout and style reference ([ADR-0012](DECISIONS/0012-desktop-ui-from-owner-mockup.md)):

- Header with status pills, warnings and the user; side menu with nine entries; status bar.
- Mission Control laid out as in the mockup. The other pages reuse its cards, colours and spacing.
- Light lavender background, white rounded cards, purple accent (`Themes/Theme.xaml`).
- No AeroGCS Defence visual styling is reproduced; the mockup is the owner's own.

Still to specify with the owner:

- The other eight screens in detail (they follow the mockup's style but were not drawn).
- Map basemap source and offline cache.
- Flight-control interaction (confirmation, hold-to-act, feedback) as part of the safety specification.
- Dark mode, if wanted, and logo artwork.

Engineering constraints that the design must respect (blueprint section 17): keyboard navigation, screen-reader-friendly controls, Windows display scaling, clear error states, consistent units and coordinate formats, and localization-ready resources.
