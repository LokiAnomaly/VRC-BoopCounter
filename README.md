# VRC BoopCounter

[![License: GPL v3](https://img.shields.io/badge/License-GPLv3-blue.svg)](LICENSE)

A Windows app that counts avatar boops from VRChat over OSC and shows the totals in the chatbox,
with a Windows 11 style interface that follows the system's light or dark theme.

This is a clean-room rewrite, written from VRChat's public OSC protocol and the JSON file formats;
it contains no code from the original app.

## Use

1. Download `BoopCounter-<version>.zip` from the [Releases page](https://github.com/LokiAnomaly/VRC-BoopCounter/releases) and unzip it.
   The `-small` zip needs the .NET Desktop Runtime 10 or newer; the other one needs nothing installed.
2. To keep your counts, copy your `boop_config.json` and `boops.json` next to `BoopCounter.exe`
   (keep a backup first).
3. Close any other boop counter (it would use the same OSC port, 9002), turn on OSC in VRChat
   and start `BoopCounter.exe`.

Keep the app in a folder you can write to (not Program Files): it saves its files next to itself.
`--config <file>` and `--boops <file>` choose other locations.

`-minimized` starts Boop Counter in the notification area. In VRCRouter, put `-minimized` in the Arguments field of
the Boop Counter route. To always start that way, turn on **Settings > Start minimized to the notification area**.
When started minimized, Avalonia window parts are not loaded until you open the window, which keeps memory use down.
Once opened, they stay loaded until you exit. If counting cannot start (for example because the port is in use),
the window is shown anyway.

## Counter page

- **Send to chatbox** shows the current counts in VRChat, also while chat messages are paused.
- **Reset today** sets today's count to zero after a confirmation. **Undo reset** brings it back until the day rolls over.
- **Avatar** shows the avatar's name and whether it sends the boop parameter. The app learns the avatar when VRChat
  reports a change, so switch or reload your avatar if the app was started afterwards. Name and parameters come from
  VRChat's OSC files under `%USERPROFILE%\AppData\LocalLow\VRChat\VRChat\OSC`. If you changed an avatar and the
  result looks outdated, reset the OSC config in VRChat.

## History, chatbox text and tray

- **History** charts the boops per day for the last 30 days. Days are kept in `boops.json` (up to 400).
- **Settings > Chatbox text** changes the message; `{today}`, `{total}`, `{yesterday}` and `{best}` are replaced by the counts.
- Minimizing hides the app in the notification area. Click the icon to reopen it, or right-click it for a menu.
  This can be turned off in Settings. Closing the window quits.

## Special numbers

Turn on **Special number messages** on the Counter page to show the **Special numbers** page. Each entry adds a
message to the chatbox when today's count or the total ends with those digits. Today's count is checked first. If
several entries match, the longest number wins, so the order of the list does not matter. The list is saved as `special_numbers` in `boop_config.json`.

## Combo messages

Turn on **Combo messages** on the Counter page. When enough boops arrive within the time window, a line is put on top
of the chatbox text. The defaults are 5 and 10 boops within 10 seconds; numbers, time and messages are editable on the
Combos page, and `{combo}` shows the current number. The combo remains active until the configurable hold time has
passed since the last boop (15 seconds by default; set it to 0 to keep combos active indefinitely). All boops count
together: VRChat does not say who booped.

## Headset notifications

Under **Settings > Headset notifications**, turn on XSOverlay, OVR Toolkit or both for pop-ups that only you see: on
special numbers, on reaching a new combo level (both need the matching messages turned on), or on every boop. Press
**Save** after changing them. They keep working while chat messages are paused.

- XSOverlay: WebSocket API on `ws://127.0.0.1:42070`.
- OVR Toolkit: WebSocket API on `ws://127.0.0.1:11450/api`. It can also show special numbers and combos on the wrist,
  where they stay until you close them.

## Build

Needs Windows and the .NET 10 or 11 SDK.

    build.cmd          standalone publish\BoopCounter.exe
    build.cmd small    needs the .NET Desktop Runtime

GitHub Actions (`.github/workflows/build.yml`) tests and builds every push to `main` and every pull request.
Pushing a tag such as `v1.0.0` also creates a release with both zips:

    git tag v1.0.0
    git push origin v1.0.0

## Layout

    src/BoopCounter.Core       OSC codec, counting, JSON storage, UDP service (no UI)
    src/BoopCounter.Desktop    Avalonia app
    tests/BoopCounter.Tests    dependency-free tests: dotnet run --project tests/BoopCounter.Tests

## License

Copyright (C) 2026 Loki Δ∇∆ (LokiAnomaly).

Project page: <https://github.com/LokiAnomaly/VRC-BoopCounter>

This program is free software: you can redistribute it and/or modify it under the terms of the
GNU General Public License, version 3 or (at your option) any later version. It is distributed
without any warranty. See [LICENSE](LICENSE). Licenses of the bundled components are in
[THIRD-PARTY-LICENSES.txt](THIRD-PARTY-LICENSES.txt). Not affiliated with VRChat.
