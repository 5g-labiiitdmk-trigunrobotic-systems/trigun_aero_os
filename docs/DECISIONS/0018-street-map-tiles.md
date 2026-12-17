# ADR-0018: OpenStreetMap street map with an offline tile cache

- **Status:** Proposed
- **Date:** 2026-12-17
- **Evidence labels:** Documented / Observed / Proposed / Assumption / Unknown (blueprint section 2)

## Context

The maps had no background ("No basemap", K-4). The owner asked "what about the location map" and agreed (2026-12-17) to an OpenStreetMap street map with an offline cache, with satellite imagery later (it needs a provider account and key).

OpenStreetMap's public tile server is free but has a usage policy (Documented, https://operations.osmfoundation.org/policies/tiles/): a valid User-Agent that identifies the app, visible attribution "© OpenStreetMap contributors" linking to the copyright page, at most 2 download connections, tiles cached locally according to the HTTP cache headers, and **no bulk downloading or pre-fetching of areas**. It is offered without guarantees and can block clients.

## Decision

1. **A Street layer (Proposed)** on every map, chosen with Plain / Street on Mission Control and Mission Planner and remembered per Windows user. Default: Street when enabled. Satellite stays disabled.
2. **Tiles in XYZ / Web Mercator**, drawn under the mission, fence and track. Each tile's corners go through the same projection as the overlays, so they line up. A coarser tile stands in while one loads. A ground-colour wash keeps the overlays readable.
3. **Disk cache** in `%ProgramData%\TrigunAeroOS\Maps\TileCache\<server>\z\x\y.tile`, with the expiry, ETag and Last-Modified per tile. Fresh tiles are reused with no request. Expired ones are revalidated (If-None-Match / If-Modified-Since). Offline, out-of-date tiles are still shown, so **places viewed before work in the field without internet**. Default cache limit 500 MB, oldest removed first.
4. **Policy behaviour:** the User-Agent is `TrigunAeroOS/<version> (desktop ground control station[; contact])`; at most 2 downloads at a time; one download per tile; only tiles on screen are fetched; downloads pause 30 s after a network failure and 5 minutes after HTTP 403/429/503; nothing above zoom 19; the credit is drawn on the map and opens the copyright page when clicked.
5. **Settings (`MapTiles`)**: `Enabled`, `UrlTemplate` (https with {z}/{x}/{y}), `Attribution`, `AttributionUrl`, `MaxZoom`, `MaxConcurrentDownloads` (1–4), `DefaultCacheDays`, `MaxCacheMegabytes`, `Contact`. `Enabled: false` stops all contact with tile servers.

## Consequences

- The app is no longer fully offline when Street is on: viewing a new area sends tile requests to the tile server, which can see the PC's internet address and roughly which area is being looked at. Organisations that must not contact outside servers set `MapTiles:Enabled` to false.
- Preparing a field site offline is done by viewing it, with the internet, at the zoom levels needed before going. A real "download this area" feature is **not** offered on OpenStreetMap's server (the policy forbids it). It needs a provider that allows it (a paid tile service or our own tile server); switching is a settings change of `UrlTemplate`, `Attribution` and limits.
- The public server can be slow or block heavy users. For a product with many users, a paid or self-hosted tile service is the expected next step.

## Owner decisions needed

1. Confirm OpenStreetMap's public server for now, and the Street-by-default choice.
2. Choose a provider (and pay for a key) for satellite imagery and for downloading whole areas for offline use.
3. Optional: a contact e-mail or web address to put in the User-Agent (`MapTiles:Contact`), as OpenStreetMap recommends.
