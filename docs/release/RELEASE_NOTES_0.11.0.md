# Trigun AeroOS 0.11.0

This release adds a **street map** under every map, and a **Clear path** button on Mission Control.

## Install or upgrade

1. Download `TrigunAeroOS-<version>-win-x64-setup.exe` and `SHA256SUMS.txt` below.
2. Optional: check the file with `Get-FileHash <file> -Algorithm SHA256` and compare with `SHA256SUMS.txt`.
3. Run the setup file. It upgrades 0.10.0 or 0.9.0 in place and keeps your data.
4. The installer is **not code-signed** yet: on "Windows protected your PC" choose **More info → Run anyway**.

Guides: [user guide](https://github.com/5g-labiiitdmk-trigunrobotic-systems/trigun_aero_os/blob/main/docs/USER_GUIDE.md) (see "The map") · [compatibility](https://github.com/5g-labiiitdmk-trigunrobotic-systems/trigun_aero_os/blob/main/docs/COMPATIBILITY.md)

## New in 0.11.0

- **Street map (OpenStreetMap).** Mission Control and Mission Planner have **Plain / Street**. Street shows the OpenStreetMap map under the route, geofences and flight path. Map pictures are kept on disk, so **places you have viewed before work offline in the field**. View the area at home before going somewhere without internet. Satellite needs a provider key and is not available yet.
- **Clear path.** A button on the Mission Control toolbar removes the flown trail from the map. Recorded flights and the altitude chart are not affected.

## Good to know

- The Street map is the only part of the app that uses the internet. Viewing a new area sends requests to OpenStreetMap's tile server. An administrator can turn it off with `MapTiles:Enabled` = false (deployment guide).
- OpenStreetMap's server is free and shared, so the app follows its usage policy: it downloads only what is on screen, at most two tiles at a time, reuses cached tiles and does not bulk-download areas.
- Map data © OpenStreetMap contributors.

## Known limits

- Real vehicles are receive-only until the [flight-command safety specification](https://github.com/5g-labiiitdmk-trigunrobotic-systems/trigun_aero_os/blob/main/docs/safety/FLIGHT_COMMAND_SAFETY_SPEC.md) is approved. The MODE and ARMED boxes in the top bar are not filled yet.
- The installer and program are not code-signed (S-4). App accounts are not a barrier between Windows users of the same PC (S-1), and the database is not encrypted (S-3).
