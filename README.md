# Maple Session Ledger

A downloadable Windows companion for MapleStory training and personal shop research. Select a game window, draw rectangles around the HUD values you care about, and see the recognized text alongside your metrics.

**[Download the Windows x64 app](https://github.com/nguyen0319/maple-session-ledger/releases/latest)** · [What gets stored](#what-gets-stored) · [Build it yourself](#build-it-yourself)

## First session

1. Download MapleLedger.exe from Releases. The unsigned app runs without an installer or administrator privileges. Windows 10 or 11 x64 and an installed Windows OCR language are required. The English language pack works with the English game client.
2. Open the game in a window. Ledger looks for MapleStory by its window title or process name. Click **Find MapleStory**, or choose any visible window from the list. The selector remains available for private-server clients with a different process name.
3. Pick a field and click **Select text region**. Drag around that field on the frozen preview. Include a few pixels of padding. The preview lets you check that Windows can capture the game correctly.
4. For a HUD like **EXP [76.79%]**, choose **EXP %** and select just the percentage. Use **EXP** for a numeric EXP balance. Add **Map** around the minimap title and optionally calibrate level, mesos, HP, MP, HP potion quantity, MP potion quantity, a quest-stage label or the game's loot-message area.
5. Open **Visible monsters**, enter monster names as they appear in your game, and select a scan area covering the playfield and nameplates. The tab counts matching visible nameplates on any map. For visual kill counts, open **Drops & kills** and choose a local folder of death-frame PNGs exported from your own client files. The expected layout is `folder\\Monster Name\\die_000.png` and so on; the folder name must match the monster name in the watchlist.
6. Click **Start session** and bring the game to the front. Tracking pauses on focus loss. **Stop** saves the session summary. Map visits, quest stage changes and session summaries can be reviewed in their tabs. Regions are tied to the selected window size. Recalibrate after changing UI scale or HUD position.

### Training metrics

EXP gain, EXP/hour, percentage per hour and estimated minutes to level use confirmed balance changes and observed foreground time. Positive and negative meso balance changes are reported separately with the net. Since OCR samples the balance every 1.2 seconds, a gain and a spend between samples can collapse into one net change. Map visits show duration, EXP gain, average rate, highest observed roughly one-minute rate, meso totals and potion decreases. Selecting the level field helps rebase at rollover. EXP earned between the last reading before a level-up and the first reading afterward is unknown. Large gaps and focus changes also start a new baseline. Stage tracking records the text visible in a selected region and when it changed.

Numeric readings must parse and repeat across two samples. HUD OCR sampling is approximately every 1.2 seconds and slower if OCR takes longer. A fast-changing or blurry counter can therefore be undercounted. HP and MP fields record observed decreases and increases in the displayed bars. These are resource changes, not potion-only totals: damage, skills, regeneration and potions can all affect them. Potion usage separately measures decreases in the selected inventory stack; transferring or selling potions also reduces it. Meso gains include any positive balance change, not only monster loot. An unconfigured counter contributes zero to historical totals.

### Visible monster names

The monster scanner uses local OCR on the user-selected playfield region and compares recognized text with the saved name list. It works across maps when nameplates are visible and readable. It reports matching name lines in the current frame and the last screen position where each name appeared. OCR can miss small, covered, animated or low-contrast nameplates.

### Drops and kills

The **Loot feed** field reads visible game messages locally. It records new lines that look like item or meso pickup notices, including the recognized text, map and time. It does not identify an uncollected ground item merely because its sprite appears on the map. Meso balance tracking remains a separate total.

Visual kill counts use optional death-frame templates from the user's own game installation. Export transparent PNGs for each watched monster's `die` animation, organized as `<template folder>/<exact monster name>/die_*.png`. The app compares those local images with the selected game window near a recently seen nameplate. It schedules frame checks every 150 ms while the game is in front and the templates are loaded, then records a visual match with its score and screen position. The app does not unpack WZ/MS archives itself; use a compatible local extractor to export the frames. The matching is intentionally local: no game sprites are bundled or sent anywhere, and no MeowDB sprite data is scraped. This requires that the exported frames match the game client and render scale. Missing or mismatched templates mean kills will be undercounted; overlapping sprites can still make a match ambiguous. Visible nameplates alone are not treated as kills.

MeowDB's Sporewood page reports a 1.35-second death fade; that timing informed the 150 ms scan cadence, not an included sprite. Source: [NiaDB Sporewood page](https://meowdb.com/msclassic/monsters/63). Its [reuse policy](https://meowdb.com/reuse) allows individual facts with attribution but requires permission for automated crawling or republishing database bundles. This app uses exported files from the user's local client instead.

### Personal market

Calibrate **Shop item** and **Shop price** on the same row. With tracking stopped, click **Read shop listing**, inspect the recognized item and price, then confirm to save. Use **Personal market** to search your observations, filter by a price ceiling, or look up an inventory item in your own history. The index stores observed asking prices. Keep per-unit and bundle-price observations consistent.

This release covers local training statistics, visible monster-name sightings, quest-stage history and a personal market. Community rankings, a shared market feed, automatic full-shop indexing, background price notifications and bundled quest walkthroughs are outside this release.

## What gets stored

Click **Open data folder**, or enter this path in File Explorer:

    %LOCALAPPDATA%\MapleSessionLedger

| File | Contents |
| --- | --- |
| regions.json | Window dimensions, selected field names and pixel rectangles, personal monster-name list, and the local death-frame folder path |
| session-*.jsonl | Session times, selected rectangles, OCR text from selected fields, visible monster sightings, pickup notices, visual kill matches and derived metrics |
| shops.jsonl | Item names, prices and UTC timestamps for listings you confirmed |

The app requests the selected window's client image using Windows PrintWindow. A frame exists only in memory during calibration or sampling; when death templates are enabled, frames are also checked every 150 ms and discarded after matching. Only the chosen rectangles and optional monster scan area go through Windows' local OCR. Matched monster labels, pickup text and their screen positions are stored in session files. Text in a selected rectangle is stored as read, so keep conversation or names outside your regions unless you want those words in your session file.

The app has no account, analytics, updater, remote API, keyboard hook or game-input feature. The release includes no recordings, game art, templates or private training data. Imported death frames remain in the folder you chose; the app stores only that folder path and match events. Session files are plaintext under your Windows account. You can copy them for backup, or close the app and delete individual sessions, listings or the whole folder. Downloading a release visits GitHub. Using the app requires no network connection.

## Build it yourself

Install the Windows SDK and use Windows PowerShell or PowerShell 7 in this folder:

    .\build.ps1 -Test

The script uses the installed .NET Framework C# compiler and Windows SDK metadata. There are no downloaded runtime packages. The executable is written to build\MapleLedger.exe. The test opens its own sample window, captures it, reads a known numeric balance through Windows OCR and checks number parsing, focus-gap rebasing and counter deltas. Releases include a SHA-256 checksum. The executable is unsigned.

**Implementation guide.** Capture.cs enumerates windows, captures an explicitly selected window and runs OCR. Core.cs and Stats.cs define counters and aggregation. App.cs contains the region picker, session controls, file writes, history, personal market and self-test.

## Project background

An independent implementation informed by the public feature descriptions on [maplestory.watch](https://maplestory.watch/about) and its [published data policy](https://maplestory.watch/privacy). That service describes on-device video processing and server-side sharing of shop observations. This project keeps its personal market on the user's PC. It has no affiliation with that site or with Nexon. MapleStory is a trademark of its respective owner.

MIT licensed. When reporting a bug publicly, check screenshots and logs for character names, shop details and other personal information first.
