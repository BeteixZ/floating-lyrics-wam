# Settings and usage

How to control the overlay and what each setting does. Back to the [README](../README.md).

## Usage and settings

Use the tray icon to show/hide the overlay, open Settings, switch display modes, or toggle click-through behavior. In both Normal mode and Pure Mode, enabling Click through lets mouse input pass through to the window underneath, including while hovering. Disable Click through to interact with and drag the visible card. Normal mode and Pure Mode retain independent positions.

Settings are organized into five tabs, with Apply, Cancel, and Save available on every tab:

| Tab | Settings |
| --- | --- |
| Appearance | Original Latin/Chinese fonts, independent translation font and size, previews, colors, and glow |
| Lyrics | Word highlighting, translations, romanization, timing offset, per-song offsets, and native timing correction |
| Window | Layout, Pure Mode, click-through, and window/background opacity |
| Interaction | Automatic hiding, paused fading, and hover behavior |
| Advanced | Online sources, updates, caching, compatibility, matching, and diagnostics |

Chinese glyphs and Chinese punctuation use the selected Chinese font; Latin text retains its own font. Font changes can be checked in the mixed-text preview and applied to the overlay without restarting. Existing settings files remain usable. Apply saves the current choices immediately; Cancel discards only edits made since the last Apply.

The language selector in the top-right corner defaults to following the Windows display language. It also offers explicit Simplified Chinese, Traditional Chinese, and English. Switching languages previews the interface immediately; Apply or Save retains the choice, and Cancel restores the last applied language. Additional languages can be installed as JSON files in the app's `Languages` folder; see [language packs](localization.md).

Important settings include:

- **Default lyrics advance** calibrates lyrics against audible playback. The playback clock places Apple Music's whole-second reports on the timeline using their publish time, so this setting covers output latency and personal preference.
- **Current track advance** overrides the default for the recording shown when you open Settings. Album, playback app and duration help separate different recordings of the same title. Older artist/title offsets still apply until you adjust that recording or select **Use default**. You can move the slider or adjust by 50 ms at a time. If the song changes, reopen calibration for the new song.
- **Windows default output correction** adds a separate adjustment to the recording or default advance. Each Windows playback endpoint starts at zero. Adjust the current output by up to two seconds in either direction. **Reset** removes its correction. The app follows the system default even when Apple Music is routed elsewhere. Only a hash of the endpoint ID and its adjustment are stored in `settings.ini`. Timing edits preview as you listen. Apply or Save keeps them, and Cancel restores the last applied settings.
- **Apply native timing correction**: honors Apple Music's TTML `lyricOffset` metadata.
- **Compatibility mode**: allows non-Apple media sessions; disabled by default to prevent another player or browser from taking over.
- **Low-confidence candidates**: trades matching accuracy for coverage; disabled by default.
- **Word-by-word highlighting**: uses Apple Music's native TTML word timestamps when Apple supplies them for the whole song; otherwise NetEase YRC or QQ QRC timing is used (see [How lyric selection works](lyric-sources.md#how-lyric-selection-works)). As in Apple Music, each sung word floats up slightly behind a soft-edged highlight, and a word held for a while also rises, swells and glows letter by letter as the highlight passes through it, then settles; words early in a line need a longer hold than the word that ends a phrase. Lyrics without usable word timestamps keep the ordinary line display; word clocks are never synthesized.
- **Show translations**: prioritizes Apple's supplied translation, associated with the original line by its native key. When Apple's lyrics lack translations, a NetEase or QQ result with translations can be used instead. The app does not generate translations. Availability depends on what each source supplies; not every track has translations or word timing.
- **Online lyrics** and **Apple catalog verification** take effect on Apply or Save. Turning either service off cancels its outstanding requests. With online lyrics off and cache retention enabled, the app can still read downloaded lyrics. Disable automatic update checks separately for offline use.
- **Keep lyric cache** retains lyrics from LRCLIB, QQ Music, and NetEase Cloud Music across restarts, including supplied translations, line timing, and word timing. Caching is on by default and respects any saved preference. The shared capacity defaults to 64 MB and can be set from 1 to 1024 MB. When the cache reaches its limit, it removes the least recently used entries. The Advanced tab shows current disk usage and provides a Clear cache action, which also works with caching or online lyrics turned off. Clearing preserves settings and the current lyric display. Changes to retention and capacity apply immediately.
- **Pure mode drag opacity**: controls visibility while repositioning the card.
- **Diagnostic summary**: adds one compact line below the lyrics with the selected source and word/translation coverage. It has no scroll area or log panel. Use **View diagnostics** in the tray or Advanced settings to open the full report in a separate resizable window. That window shows missing-translation reasons and each source's query/retry/failure/selection results, remains independent of overlay opacity and click-through, and opens only when requested.

`CompositionTarget.Rendering` normally tracks the WPF/DWM composition cadence of the active display. The debug FPS value measures actual callbacks; it is not a promise that every system or driver will exactly match the monitor's advertised refresh rate.

## Global shortcuts

Open **Global shortcuts…** in the tray. Check the actions you want, choose a modifier combination and key for each, and save. All shortcuts start disabled. The suggested combinations use Ctrl + Alt with L for visibility, P for click-through, PgUp and PgDn for adjusting this recording earlier and later by 50 ms, R to search again and T for translations. Timing shortcuts require per-song offsets. Actions pause while editing settings or shortcuts. If a combination is already in use, choose another one. The previous settings stay active until the new selection can be registered and saved to `hotkeys.json`.
