<div align="center">

<img src="icon.svg" width="112" alt="Apple Music Lyrics icon">

# Apple Music Lyrics

**Synchronized, word-by-word floating lyrics for Apple Music on Windows.**

[![Latest release](https://img.shields.io/github/v/release/BeteixZ/floating-lyrics-wam?label=release&color=ff2f5f)](https://github.com/BeteixZ/floating-lyrics-wam/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/BeteixZ/floating-lyrics-wam/total?color=ff4f8b)](https://github.com/BeteixZ/floating-lyrics-wam/releases)
[![Build](https://img.shields.io/github/actions/workflow/status/BeteixZ/floating-lyrics-wam/build.yml?branch=main&label=build)](https://github.com/BeteixZ/floating-lyrics-wam/actions/workflows/build.yml)
[![License: MITNC-1.0](https://img.shields.io/badge/license-MITNC--1.0-blue)](LICENSE)
![Platform](https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-0078D4)
![.NET](https://img.shields.io/badge/.NET-10-512BD4)

**English** · [简体中文](README.zh-CN.md) · [繁體中文](README.zh-TW.md)

[**Download**](https://github.com/BeteixZ/floating-lyrics-wam/releases/latest) · [Features](#features) · [Quick start](#quick-start) · [FAQ](#faq) · [Release notes](RELEASE_NOTES.md)

<picture>
  <source media="(prefers-color-scheme: dark)" srcset=".github/assets/demo-dark.gif">
  <img src=".github/assets/demo-light.gif" alt="Pure Mode lyrics card with word-by-word highlighting, glowing held words, translations, and the next line" width="720">
</picture>

</div>

Apple Music for Windows has no desktop lyrics. Apple Music Lyrics adds an always-on-top overlay that follows playback: it reads the lyrics Apple Music has already cached, highlights them word by word, shows translations and romanization, and fills the gaps from NetEase Cloud Music, QQ Music, and LRCLIB when Apple's lyrics are missing or incomplete.

## Features

**Lyrics**

- Reads Apple Music's own lyric cache, including word timing, translations, romanization, duet parts, and background vocals
- Optional online lyrics from NetEase Cloud Music, QQ Music, and LRCLIB, preferring whichever source covers the song with word timing and translations
- NetEase and QQ Music can use verified mainland Chinese titles and artist names. The overlay shows only one copy of a line supplied in both Traditional and Simplified Chinese
- Online lyrics are re-timed onto Apple's line starts when Apple has the song, fixing providers whose lines start early or late
- Strict matching with Apple catalog verification: no lyrics is preferred over the wrong lyrics
- Search again, choose a different version or import a local LRC or TTML file with a preview that follows playback

**Display**

- Word-by-word highlighting; held words swell and glow while they are sung, like Apple Music
- Smooth line transitions that switch slightly ahead of the vocal so the new line is readable on time
- Duets shown as two full-size lines, each with its own highlighting and translation
- Romanization below the original line, with offline romaji for Japanese lyrics that have none
- Single-line, two-line, and context layouts

**Window**

- Pure Mode: a borderless card sized to the current lyrics, resizing smoothly and looking ahead before it shrinks
- Click-through, hover fading, and automatic hiding when paused
- Per-monitor DPI awareness and independent positions for normal and Pure Mode

**Customization and privacy**

- Fonts (separately for Latin, Chinese, and translations), colors, glow, opacity, and timing offsets, with per-song offsets
- English, Simplified Chinese, and Traditional Chinese interface; more languages via [JSON language packs](docs/localization.md)
- Updates itself from GitHub Releases: a tray notification when a new version is out, then one click to download, verify, and restart
- Works fully offline when online features are disabled; no accounts, logins, or API keys

## Quick start

**Requirements:** Windows 10 version 19041 or later (or Windows 11), Apple Music for Windows from the Microsoft Store, and the x64 [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0).

1. Download `AppleMusicLyrics-vX.Y.Z-win-x64.zip` from the [latest release](https://github.com/BeteixZ/floating-lyrics-wam/releases/latest).
2. Extract it anywhere and run `AppleMusicLyrics.App.exe`.
3. Play a song in Apple Music. The lyrics appear in the overlay, and the app lives in the system tray.

From then on the app checks for new versions and updates itself: use **Check for updates…** in the tray, or wait for the notification. Settings are kept in `%LOCALAPPDATA%\AppleMusicLyrics` and survive updates. (Versions before 0.9.0 have no updater: exit the old version from the tray and replace its folder by hand once.)

## Using the overlay

| Action | How |
| --- | --- |
| Show/hide, Pure Mode, single-/two-line mode, click-through, Settings | Tray icon menu |
| Move the overlay | Drag it (turn off **Click through** first) |
| Search again or choose another version | Use the tray menu, or right-click the lyrics when click-through is off |
| Import lyrics | **Tray → Choose lyrics… → Import LRC or TTML…**, preview and apply the selected lyrics |
| Lyrics too early or late | **Tray → Timing calibration…** to adjust the default, individual recording or output device |
| Use the keyboard | **Tray → Global shortcuts…** to enable and customize individual shortcuts. All start off |
| Turn word highlighting, translations, or romanization on/off | **Settings → Lyrics** |
| Disable all network access | **Settings → Advanced** |

Every setting is described in [Settings and usage](docs/settings.md).

## Where lyrics come from

When a song plays, the app picks the best lyrics it can find, in this order of preference:

| Priority | Source | Used when |
| :---: | --- | --- |
| 1 | Apple Music (cached) | Apple has the enabled features (word timing, translations) for most of the song |
| 2 | NetEase Cloud Music | It covers clearly more of the song with those features, and is the same lyrics |
| 3 | QQ Music | Same as NetEase, if NetEase has no better result |
| 4 | Apple Music (cached) | A verified match has line timestamps. Other sources can fill gaps on that timeline |
| 5 | LRCLIB | Nothing above is available |

With word highlighting and translations both off, a verified Apple result with line timestamps takes priority. The app looks for synchronized online lyrics, including LRCLIB, when Apple only has untimed text. Lyrics from NetEase or QQ that replace a timed Apple result must match the same lyrics and are aligned to Apple's line timing. [Lyric sources, matching, and privacy](docs/lyric-sources.md)

## FAQ

<details>
<summary><b>No lyrics appear for a song.</b></summary>

The overlay hides when no lyrics match confidently. Try **Search lyrics again** in the tray or **Choose lyrics…** to import a timestamped LRC or TTML file up to 2 MiB. Remembering the version saves a local copy of the parsed lyrics. You can move the original file or switch back to automatic selection at any time. With online lyrics off, downloaded lyrics remain available while caching is enabled.
</details>

<details>
<summary><b>The lyrics are slightly early or late.</b></summary>

Open **Timing calibration…** in the tray. Increase the advance for late lyrics or decrease it for early lyrics. Adjust one recording in 50 ms steps or choose **Use default** to clear its override. The app adds the saved correction for the Windows default playback device, even if Apple Music is routed to another output.
</details>

<details>
<summary><b>There is no translation or word-by-word highlighting.</b></summary>

Both depend on what the sources supply; the app never generates translations or invents word timing. Make sure **Word highlighting** and **Show lyric translations** are on, and that online lyrics are enabled so the app can look for a source that has them.
</details>

<details>
<summary><b>Windows SmartScreen warns about the app.</b></summary>

Release builds are not code-signed, so Windows may show "Windows protected your PC" for a newly downloaded version. Choose **More info → Run anyway** if you downloaded it from this repository's Releases page. The source and the build workflow are public.
</details>

<details>
<summary><b>The app reacts to another player or a browser.</b></summary>

By default it only follows Apple Music's media session. **Allow media sessions outside Apple Music** (Advanced settings) lets other players in, and is off by default for this reason.
</details>

<details>
<summary><b>Does it work offline? What does it send online?</b></summary>

With online features and the automatic update check disabled, it only reads Apple Music's local cache and sends nothing. With them enabled, it sends the song title and artist (and, for some services, album and duration) to Apple's iTunes Search API and the enabled lyric services, and asks GitHub for the latest release version. Details: [Network and privacy](docs/lyric-sources.md#network-and-privacy).
</details>

## Known limitations

- Windows only, and Apple Music must be running for playback tracking.
- NetEase Cloud Music and QQ Music use undocumented interfaces that may change, be region-restricted, or be rate-limited.
- Word timing and translations depend on each source; when missing or mismatched, the app falls back to plain line display.
- Layered transparent windows can show driver-specific edge flicker while Pure Mode resizes.

## Building from source

```powershell
dotnet build AppleMusicLyrics.sln -c Release
dotnet test AppleMusicLyrics.sln -c Release --no-build
./build.ps1   # publishes the app to artifacts/publish/
```

Prerequisites, the publish layout, and the project structure are described in [Development](docs/development.md).

## Contributing

Issues and pull requests are welcome. When reporting a lyrics problem, include the song, artist, and the diagnostic report (tray → **Show diagnostic summary**, or **View diagnostics** for the full report). Keep matching changes accuracy-first and avoid per-frame media, disk, or network I/O.

## License

Project-authored code is source-available under the [MIT + NO CLAUDE License (MITNC-1.0)](LICENSE). Section 2 excludes Anthropic and related parties from the license grant. Independent users may choose their own tools for their own non-Anthropic purposes under Section 2(c).

The QQ Music and NetEase Cloud Music port includes files derived from LyricsKit under the [Mozilla Public License 2.0](licenses/MPL-2.0.txt). See [Third-party notices](THIRD_PARTY_NOTICES.md) for the covered files, fixed upstream revision, credits, and source availability instructions.

Software licenses cover the code. They do not grant authorization to use a music service's private interfaces or rights to reproduce, redistribute, or commercially use returned lyrics.

## Acknowledgments

Inspired by [ddddxxx's LyricsX](https://github.com/ddddxxx/LyricsX) for macOS. The QQ Music and NetEase Cloud Music integrations are ported from [MxIris-LyricsX-Project's maintained LyricsKit fork](https://github.com/MxIris-LyricsX-Project/LyricsKit), building on [ddddxxx's LyricsKit](https://github.com/ddddxxx/LyricsKit). The selected baseline is LyricsKit 1.8.3, commit [`6f071990d0c9c6f48d29284db805990bffb912ed`](https://github.com/MxIris-LyricsX-Project/LyricsKit/tree/6f071990d0c9c6f48d29284db805990bffb912ed), used by the maintained LyricsX v1.8.9 release. Credits and license details are preserved in [Third-party notices](THIRD_PARTY_NOTICES.md).
