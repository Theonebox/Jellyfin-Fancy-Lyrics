<p align="center"><img src="images/logo.png" alt="Fancy Lyrics" width="128"></p>

# Fancy Lyrics for Jellyfin

An Apple Music style lyrics screen for the Jellyfin web client. Big, bold lines glide into place
with spring physics, words light up as they are sung, held notes ripple letter by letter, and the
album art turns into a slowly moving, blurred background. It works with the lyrics you already
have, estimates word timing for lyrics that are only timed per line, finds missing lyrics on
[LRCLIB](https://lrclib.net), and can go through your whole library to download the best lyrics
available for every song.

Inspired by Apple Music's lyrics view and the [Spicy Lyrics](https://github.com/Spikerko/spicy-lyrics)
extension for Spotify. No code is shared with either.

> **Created with AI.** This plugin, including its code, design and documentation, was written
> with an AI assistant (Anthropic's Claude), directed and tested by the maintainer. Please
> report anything that doesn't work as expected in
> [Issues](https://github.com/Theonebox/Jellyfin-Fancy-Lyrics/issues).

## Contents

- [Features](#features)
- [Requirements](#requirements)
- [Installation](#installation)
- [Getting started](#getting-started)
- [Using the lyrics view](#using-the-lyrics-view)
- [Lyric files and formats](#lyric-files-and-formats)
- [Where lyrics come from](#where-lyrics-come-from)
- [The "Download best lyrics" task](#the-download-best-lyrics-task)
- [Lyrics timing (offset)](#lyrics-timing-offset)
- [Romanization](#romanization)
- [Settings reference](#settings-reference)
- [How it works](#how-it-works)
- [Data and privacy](#data-and-privacy)
- [Files the plugin creates](#files-the-plugin-creates)
- [Updating and uninstalling](#updating-and-uninstalling)
- [Troubleshooting](#troubleshooting)
- [Known limitations](#known-limitations)
- [HTTP API](#http-api)
- [Building from source](#building-from-source)
- [Third-party software](#third-party-software)
- [Version history](#version-history)

## Features

**The lyrics view**

- **Word-by-word highlighting.** Each word fills with a soft gradient as it is sung and rises a
  touch. Uses the word timing in enhanced LRC files (Jellyfin parses it for you).
- **Letter wave on held notes.** Words held for 0.9 s or longer fill letter by letter; each
  letter swells, lifts and glows at the moment it is sung, then settles.
- **Estimated word timing.** Most lyrics are only timed per line. Those still fill word by word:
  the plugin estimates when each word is sung from its syllables and the time until the next
  line. Estimated words get a wider, softer edge so the guess doesn't look exact.
- **Spring scrolling.** Every line has its own spring; lines below the active one start moving a
  little later, so the list moves in a wave. Lines further from the active one blur and fade.
- **Sung lines fade out.** Finished lines keep their fill and fade from white to dim, instead of
  switching off.
- **Moving album-art background.** Three heavily blurred copies of the cover rotate at different
  speeds, so its colours drift and mix. A new song's art cross-fades in.
- **Interlude dots.** During instrumental breaks (an intro, an empty line in the LRC, or a long
  silence after the last word), three dots pop in, fill up, breathe, and dissolve as the next line
  starts.
- **Duets and backing vocals.** Lines marked `v1:` / `v2:` (or `F:` / `M:` / `D:`) put the second
  singer on the right. Parts in parentheses become a smaller backing-vocal row under the line.
- **Click to seek.** Click any line to jump there. Scroll with the wheel or touch to look around;
  auto-follow resumes after a moment.
- **Fullscreen ("cinema") mode** with its own playback controls (progress bar, previous,
  play/pause, next). Controls and cursor hide when idle.
- **Romanization** of Japanese, Korean, Chinese, Cyrillic, Greek and other scripts, filling in
  time with the original.
- **Lyrics timing.** Lyrics a bit early or late? Nudge them; the offset is saved per song for
  everyone, without touching the lyric file.
- **Exact timing.** Follows the audio element's own clock every frame (not the ~4 updates a
  second the web client reports), so highlighting is accurate to the frame.
- Respects Jellyfin's layout: the now-playing bar stays usable underneath. Honours the device's
  "reduce motion" setting (all animation off).

**Lyrics sources**

- Uses whatever lyrics Jellyfin has: `.lrc` / `.elrc` / `.txt` files and embedded tags.
- **LRCLIB on demand:** when a song without lyrics is opened, the view looks it up on LRCLIB,
  preferring word-timed lyrics, and (optionally) keeps them.
- **LRCLIB as a Jellyfin lyric downloader** ("LRCLIB (Fancy Lyrics)") for the "Search lyrics"
  dialog and Jellyfin's own lyric task, with word timing preserved.
- **"Download best lyrics" scheduled task:** goes through the whole library and gets the best
  lyrics LRCLIB has for each song (word-timed > line-timed > plain), filling in missing lyrics and
  upgrading worse ones.

## Requirements

- Jellyfin **12.4** (the plugin targets ABI 12.4.0.0, .NET 10).
- The **Jellyfin web client** (browser, or apps that use the web client, such as Jellyfin Media
  Player and the desktop app). Native apps (Android TV, iOS, Finamp, …) draw their own lyric
  screens and are not affected.
- For LRCLIB features: outgoing HTTPS access from the server to `lrclib.net`.
- For Japanese kanji romanization: a one-time 13.5 MB download from `api.nuget.org` (optional).

## Installation

### From the plugin repository (recommended)

1. In Jellyfin, open **Dashboard → Plugins → Repositories** (or **Catalog → ⚙ Repositories**,
   depending on your version) and add:

   - Name: `Fancy Lyrics`
   - URL: `https://raw.githubusercontent.com/Theonebox/Jellyfin-Fancy-Lyrics/main/manifest.json`

2. Open the **Catalog**, find **Fancy Lyrics** and install it.
3. **Restart Jellyfin.**
4. Reload the web client in your browser (the plugin adds a small script to it).

### Manually

1. Download `FancyLyrics_<version>.zip` from the
   [Releases](https://github.com/Theonebox/Jellyfin-Fancy-Lyrics/releases) page.
2. Create a folder `Fancy Lyrics_<version>` in Jellyfin's `plugins` folder (for example
   `/var/lib/jellyfin/plugins/`, `%ProgramData%\Jellyfin\Server\plugins\` or, in Docker, the
   `plugins` folder of your config volume) and unzip everything into it. It contains
   `Jellyfin.Plugin.FancyLyrics.dll`, `YamlDotNet.dll`, `LibNMeCab.dll`, `meta.json` and
   `banner.png`.
3. Restart Jellyfin and reload the web client.

## Getting started

1. Play a song that has lyrics and click the **lyrics button** in the now-playing bar (or go to
   `#/lyrics`). The Fancy Lyrics view opens instead of Jellyfin's plain list.
2. Open **Dashboard → Plugins → Fancy Lyrics** to adjust settings (see
   [Settings reference](#settings-reference)).
3. Optional but recommended:
   - Under **Lyrics from LRCLIB**, leave "Look up missing lyrics" on.
   - Under **Download best lyrics**, press **Run now** once to fill in your library.
   - If you listen to Japanese music, press **Download** under **Romanization → Japanese
     dictionary**.

## Using the lyrics view

| Control | What it does |
|---|---|
| **⌄** (top left) or <kbd>Esc</kbd> | Close the lyrics view (Esc first closes the timing panel if it's open) |
| **Timing button** (⏱, top right) | Open the lyrics timing panel; shows the current offset (e.g. `+0.4`) when one is set |
| **あ/A** (top right) or <kbd>R</kbd> | Romanization on/off (only shown for songs that have it; remembered per browser) |
| **⛶** (top right) or <kbd>F</kbd> | Fullscreen with built-in playback controls |
| <kbd>[</kbd> / <kbd>]</kbd> | Lyrics 0.1 s earlier / later (saved for the song) |
| Click a line | Seek to it |
| Mouse wheel / touch drag | Scroll freely; auto-follow resumes after ~3 s |
| Fullscreen: <kbd>←</kbd> / <kbd>→</kbd> on the progress bar | Seek 5 s back / forward |

What you'll see:

- **Word-timed lyrics:** each word fills exactly as sung; held notes ripple letter by letter.
- **Line-timed lyrics:** words fill on an estimate (softer edge). Turn estimation off for
  line-at-a-time highlighting.
- **Plain (untimed) lyrics:** a calm, scrollable list.
- **No lyrics:** "Looking for lyrics on LRCLIB…" (if enabled), then the lyrics, "Instrumental",
  or "No lyrics for this song". Lyrics found on LRCLIB show a small "Lyrics from LRCLIB" credit.
- On wide screens: cover, title, artist and album on the left, lyrics on the right. On narrow
  screens: a compact header with the lyrics below.

Troubleshooting from the browser console: `FancyLyrics.debug()` returns the view's clock
(playback position, lyric time, offset) and the active line.

## Lyric files and formats

Fancy Lyrics reads lyrics through Jellyfin, so anything Jellyfin understands works. The examples
below use made-up text.

**Line-timed LRC** (the most common):

```
[00:12.40]Lanterns drifting on the water
[00:16.10]Every light a wish we made
```

**Enhanced (word-timed) LRC:** a timestamp before each word, and optionally one at the end of the
line (when the last word ends). This enables exact word-by-word highlighting and the letter wave.

```
[00:12.40]<00:12.40>Lanterns <00:13.05>drifting <00:13.70>on <00:13.90>the <00:14.10>water<00:15.20>
```

**Instrumental breaks:** an empty timed line marks the end of singing; if the next line is at
least 3.5 s later, interlude dots appear.

```
[00:58.00]Last line of the verse
[01:02.50]
[01:14.00]First line after the solo
```

**Duets:** start a line with a voice marker. The first voice stays left, the second goes right.
Lines without a marker keep the previous line's voice. Markers are never shown.

```
[00:20.00]v1: I'll keep the porch light on
[00:24.00]v2: I'll find my way back home
```

`F:`, `M:` and `D:` work the same way.

**Backing vocals:** a part in parentheses at the end of a line, or a whole line in parentheses
(it goes under the line before it, and lights up at its own time):

```
[00:30.00]Two lights burning (two lights burning)
[00:34.00]Two hearts turning
[00:36.50](turning, turning)
```

The duet and backing-vocal layout can be switched off in the settings.

## Where lyrics come from

1. **Your library.** Lyric files next to the music (`Song.lrc`, `Song.elrc`, `Song.txt`), lyrics
   Jellyfin downloaded into its metadata folder, and lyrics embedded in the audio file's tags.
2. **LRCLIB, on demand.** When the lyrics view opens on a song without lyrics (setting: *Look up
   missing lyrics*). The plugin first tries an exact match (title, artist, album, length within
   2 s), then a search filtered to songs within 3 s of the right length, and picks word-timed over
   line-timed over plain. With *Keep the lyrics that were found* on, they are saved like any
   downloaded lyrics.
3. **LRCLIB as a lyric downloader.** The plugin registers "LRCLIB (Fancy Lyrics)" with Jellyfin.
   Enable it per library (**Dashboard → Libraries → (music library) → Lyric downloaders**) to use
   it in the item's **Search lyrics** dialog and Jellyfin's own **Download missing lyrics** task.
4. **The "Download best lyrics" task** (below).

Word-timed LRCLIB lyrics come from its "Lyricsfile" format; the plugin converts them to enhanced
LRC, which Jellyfin stores and parses like any other lyric file, so the word timing survives.

**Which file wins?** Jellyfin uses one lyric source per song, and a lyric file **next to the music
file** always wins over one in Jellyfin's metadata folder, which in turn wins over lyrics embedded
in the tags. This matters for upgrades, see below.

## The "Download best lyrics" task

**Dashboard → Scheduled Tasks → Fancy Lyrics → Download best lyrics**, or **Run now** on the
plugin's settings page (which also shows progress and the last run's results).

For every song in your libraries it:

1. Rates the current lyrics: none, plain, line-timed or word-timed.
2. Skips songs that already have word-timed lyrics (nothing is better).
3. Skips songs it asked LRCLIB about recently that had nothing better then (see *Ask LRCLIB again
   after*).
4. Asks LRCLIB and takes the best version: word-timed, then line-timed, then plain.
5. Saves it if it's better than what the song has:
   - **No lyrics, embedded lyrics, or lyrics in Jellyfin's metadata folder:** saved through
     Jellyfin (into its metadata folder, or next to the music if the library is set to save lyrics
     with media).
   - **A lyric file next to the music** (usually your own): left alone, unless *Also replace lyric
     files in music folders* is on. Then the old file is renamed to `<name>.lrc.bak` (or `.txt.bak`)
     and the new lyrics are written as `<song file name>.lrc`. Restoring is a rename away.

Defaults: runs **weekly on Sunday at 3 am**, upgrades worse lyrics, never touches files in music
folders, re-checks a song after **30 days**.

LRCLIB is a free service, so the task is deliberately gentle: one request at a time, at most ~85
requests a minute (below LRCLIB's stated limit for identified clients), and it backs off when
LRCLIB asks it to. A first run on a large library takes a while (roughly 1–2 requests per song);
later runs are fast because songs that are already best or recently checked are skipped. A
cancelled run keeps what it learned.

The results of the last run (added, upgraded, already best, nothing better, your files kept,
skipped, failed) are shown on the settings page and written to the Jellyfin log.

## Lyrics timing (offset)

If a song's lyrics are consistently early or late, open the **timing panel** (⏱ button) and use
the slider (±5 s), the −0.5 / −0.1 / +0.1 / +0.5 buttons, **Reset**, or <kbd>[</kbd> /
<kbd>]</kbd>.

- **Positive = lyrics later** (lyrics appear too early → go **+**; too late → go **−**), the same
  way Jellyfin's subtitle offset works for videos.
- The offset is **saved per song on the server** and applies for everyone, on every device using
  the web client. The lyric file is never changed.
- Clicking a line to seek takes the offset into account.
- Administrators can restrict saving to administrators (*Let all users save lyrics timing*).
- Limits: ±10 s through the API, ±5 s on the slider (use the buttons/keys beyond that).

## Romanization

Non-Latin lyrics get a smaller Latin-letter row under each line. With word timing (real or
estimated), the romanized words fill in step with the original. Each user switches it with the
**あ/A** button or <kbd>R</kbd>; administrators can turn the feature off entirely.

| Script | Method | Example |
|---|---|---|
| Japanese | Kanji readings from **MeCab** (NMeCab with the IPADIC dictionary), modified Hepburn; particles as spoken (は → *wa*, を → *o*), long vowels with macrons, verb endings joined | 東京の空は今日も青い → *tōkyō no sora wa kyō mo aoi* |
| Japanese, no dictionary | Kana only; kanji is left as written | |
| Korean | Revised Romanization with the main sound changes (linking, nasalization, liquidization) | 별처럼 빛나 → *byeolcheoreom binna* |
| Chinese | Hanyu Pinyin with tone marks (ICU) | 明天会更好 → *míng tiān huì gèng hǎo* |
| Cyrillic | BGN/PCGN style (Russian, plus Ukrainian, Belarusian, Serbian and Macedonian letters) | Снежная дорога → *Snezhnaya doroga* |
| Others (Greek, Arabic, Hebrew, Thai, …) | ICU's script transliteration | |

The language is decided once per song: any kana → Japanese (so a line of only kanji is still read
as Japanese), otherwise Hangul → Korean, Han → Chinese, Cyrillic → Cyrillic, other non-Latin
letters → generic. Lines are romanized in context (whole words), then matched to the timed words,
so 東京 becomes one word *tōkyō* that fills across both characters.

**Japanese dictionary.** Reading kanji needs a dictionary, which is too large to bundle. On the
settings page, **Download** fetches `LibNMeCab.IpaDicBin 0.10.0` from nuget.org (13.5 MB), checks
it against the package's published SHA-512, and unpacks it (≈50 MB) into the plugin's configuration
folder. **Remove** deletes it.

Limits: Chinese characters with several readings sometimes get the wrong one; Japanese readings are
only as good as the dictionary (names and slang may be off); rarer Korean sound changes aren't
applied.

## Settings reference

**Dashboard → Plugins → Fancy Lyrics.** Most settings apply the next time a user's web client
loads.

| Setting | Default | What it does |
|---|---|---|
| Use Fancy Lyrics instead of the built-in lyrics view | On | Off: Jellyfin's own lyrics page |
| Moving album-art background | On | Off: the cover, blurred and still |
| Word-by-word highlighting | On | Off: a line at a time |
| ↳ Estimate word timing for line-timed lyrics | On | Word-by-word fill for line-timed lyrics too |
| Interlude dots during instrumental breaks | On | |
| Duet layout and backing vocals | On | Off: voice markers are hidden but ignored; parentheses stay inline |
| Let all users save lyrics timing | On | Off: only administrators can save offsets |
| Offer romanization | On | Off: no romanization button or rows |
| Japanese dictionary | Not installed | Download / Remove (see [Romanization](#romanization)) |
| Look up missing lyrics when a song is played | On | LRCLIB lookups from the lyrics view |
| ↳ Keep the lyrics that were found | On | Save them in the library |
| Download best lyrics: Upgrade worse lyrics | On | Off: the task only fills in songs without lyrics |
| ↳ Also replace lyric files in music folders | **Off** | Allows replacing files next to the music (old file kept as `.bak`) |
| Ask LRCLIB again about a song after (days) | 30 | 1–365 |

The task's schedule is changed in **Dashboard → Scheduled Tasks** like any other task.

## How it works

**Server side (the plugin DLL)**

- Adds a `<script>` tag to the web client's `index.html`: rewritten as it is served (works with
  read-only installs and Docker) and, where the file is writable, also patched on disk (covers
  proxies and cached pages). The tag is removed again when the plugin is uninstalled.
- Serves the client script and stylesheet, and a small API (see [HTTP API](#http-api)).
- An `ILyricProvider` (LRCLIB), discovered by Jellyfin automatically.
- An `IScheduledTask` (Download best lyrics), discovered automatically.
- Romanization services (ICU4N, which ships with Jellyfin; NMeCab; built-in Korean and Cyrillic
  converters), saved offsets and task state as small JSON files.

**Client side (`fancy-lyrics.js`)**

- Watches the web client's routes; on `#/lyrics` it draws its own view on top of Jellyfin's page
  (below the now-playing bar and dialogs).
- Finds the web client's internal playback manager through its module registry (it isn't exposed
  globally) for the current song, seeking, play/pause and next/previous. If it can't be found
  (a future web client), it logs a warning and leaves Jellyfin's own lyrics page in place.
- **Clock:** for local playback it reads the `<audio>` element's `currentTime` directly every
  frame. (The playback manager's time only updates about four times a second, measured at a median
  137 ms, up to ~300 ms, behind.) For transcoded streams that started mid-song it learns the
  stream offset; for remote-controlled sessions it smooths the reported time between updates.
- Lyrics come from Jellyfin's `/Audio/{id}/Lyrics` (lines, start times, word cues), or from the
  plugin's LRCLIB endpoint when there are none.
- Rendering is DOM + CSS: each line is moved by its own spring (transform), words are painted with
  a gradient clipped to the text whose edge (`--fl-fill`) moves as they're sung, the lit colour is
  a registered CSS property so it can fade, and everything else is CSS transitions and animations
  on one shared set of easing curves. Lines that aren't moving aren't touched.

## Data and privacy

- **LRCLIB** (lrclib.net) receives a song's **title, artist, album and length** when a lookup
  happens (on demand, the lyric downloader, or the task). Requests identify themselves as
  `Jellyfin-FancyLyrics/<version> (Jellyfin plugin)`. No user information is sent. Turn the
  LRCLIB settings off (and don't run the task) to send nothing.
- **nuget.org** is contacted only when an administrator downloads the Japanese dictionary.
- Everything else stays on your server. Offsets are stored per song, not per user. The
  romanization preference is stored in each browser (`localStorage`).

## Files the plugin creates

In Jellyfin's plugin configuration folder (`<config>/plugins/configurations/`):

| Path | What |
|---|---|
| `Jellyfin.Plugin.FancyLyrics.xml` | The settings |
| `FancyLyrics/offsets.json` | Saved lyric offsets (song id → milliseconds) |
| `FancyLyrics/lyrics-scan.json` | What the task learned per song (when checked, best quality found) |
| `FancyLyrics/lyrics-scan-summary.json` | The last task run's results |
| `FancyLyrics/ipadic/` | The Japanese dictionary, if downloaded |

Lyrics saved from LRCLIB go where Jellyfin saves downloaded lyrics (its metadata folder, or next
to the music if the library saves lyrics with media). With *Also replace lyric files in music
folders* on, the task writes `<song>.lrc` next to the music and keeps the old file as `.bak`.

The web client's `index.html` gets one `<script data-fancy-lyrics …>` tag (when writable).

## Updating and uninstalling

- **Update:** install the new version from the catalog (or replace the files), restart Jellyfin,
  reload the web client. Settings, offsets, task state and the dictionary are kept.
- **Uninstall:** Dashboard → Plugins → Fancy Lyrics → Uninstall, then restart. The script tag is
  removed from `index.html`. Lyrics that were saved stay in your library. The plugin's
  configuration files (table above) stay until you delete them.

## Troubleshooting

**The lyrics view doesn't change.** Restart Jellyfin after installing, then reload the browser
(hard refresh: <kbd>Ctrl</kbd>+<kbd>F5</kbd>). Check that "Use Fancy Lyrics…" is on. In the
browser console, `FancyLyrics` should exist; a `[Fancy Lyrics]` warning explains if the playback
manager couldn't be found.

**Behind a reverse proxy or with a custom web client.** The script is added both on the fly and on
disk; if neither works (for example a separately hosted web client), add this before `</body>` of
your `index.html`: `<script data-fancy-lyrics defer src="../FancyLyrics/Web/fancy-lyrics.js"></script>`
(adjust the path so it reaches your Jellyfin server's `/FancyLyrics/Web/fancy-lyrics.js`).

**Lyrics are early or late.** Use the timing panel. If every song is off by the same amount, check
for transcoding or audio output latency (Bluetooth adds 100–300 ms).

**No lyrics are found on LRCLIB.** LRCLIB matches on title, artist and length; wrong tags (e.g.
"Track 01", "Artist feat. Someone") or a much longer/shorter file (live versions, extra silence)
prevent matches. Fix the tags and run the task again (or *Forget checked songs*).

**The task says "your files kept".** Those songs have a lyric file next to the music that's worse
than LRCLIB's. Jellyfin always prefers that file, so upgrading means replacing it; enable *Also
replace lyric files in music folders* if you want that (the old file is kept as `.bak`).

**Kanji isn't romanized.** Download the Japanese dictionary on the settings page.

**Animations stutter.** The background is the heaviest part; turn off *Moving album-art
background*. Devices set to "reduce motion" get no animation at all.

**Where's the log?** Dashboard → Logs; plugin lines start with `Fancy Lyrics:`.

## Known limitations

- Web client only (see [Requirements](#requirements)).
- The plugin hooks into the web client's internals (its route and playback manager). A major web
  client change may need a plugin update; until then it falls back to Jellyfin's own lyrics page.
- Word-level timing needs word-timed lyrics; most lyrics are line-timed and get estimated timing,
  which follows the pace of a line but can't pin individual words.
- LRCLIB's word-timed "Lyricsfile" format isn't formally documented; if it changes, lyrics fall back
  to line timing instead of failing.
- Lyric offsets are per song, not per lyric file: if a song's lyrics are replaced, re-check its
  offset.
- Spicy Lyrics' syllable data comes from its own service and isn't available to this plugin.

## HTTP API

All endpoints are under the server's base URL. "User" = any signed-in user; "Admin" =
administrators.

| Method & path | Access | Purpose |
|---|---|---|
| `GET /FancyLyrics/Web/{fancy-lyrics.js\|fancy-lyrics.css}` | Anonymous | Client script and styles |
| `GET /FancyLyrics/ClientConfig` | User | Settings the client needs |
| `GET /FancyLyrics/Lyrics/{itemId}` | User | Lyrics for a song, from the library or LRCLIB |
| `GET /FancyLyrics/Offsets/{itemId}` | User | Saved offset (`{ "OffsetMs": 0 }`) |
| `PUT /FancyLyrics/Offsets/{itemId}` | User/Admin (setting) | Save an offset (clamped to ±10 000 ms; 0 removes it) |
| `POST /FancyLyrics/Romanization` | User | Romanize rows: `{ "Rows": [{ "Text": "…", "Segments": [[from,to], …] }] }` |
| `GET/POST/DELETE /FancyLyrics/Romanization/Dictionary` | Admin | Japanese dictionary status / install / remove |
| `GET /FancyLyrics/LyricsTask` | Admin | Task state, progress and last run |
| `POST /FancyLyrics/LyricsTask/{Run\|Cancel\|Forget}` | Admin | Run, stop, or forget checked songs |

## Building from source

Requirements: .NET 10 SDK.

```powershell
git clone https://github.com/Theonebox/Jellyfin-Fancy-Lyrics.git
cd Jellyfin-Fancy-Lyrics
dotnet build Jellyfin.Plugin.FancyLyrics.csproj -c Release
```

The output (`bin/Release/net10.0/`) contains `Jellyfin.Plugin.FancyLyrics.dll`, `YamlDotNet.dll` and
`LibNMeCab.dll`; copy all three into a folder under Jellyfin's `plugins` folder.

Scripts:

- `build-release.ps1 -Changelog "…"` builds `FancyLyrics_<version>.zip` (DLLs, `meta.json`,
  banner) and adds the version to `manifest.json` with its MD5 checksum. The version comes from the
  project file; upload the zip to a GitHub release tagged `v<major>.<minor>`.
- `install-dev.ps1` builds and copies the plugin into a local test server at `..\Jellyfin\data\plugins\FancyLyrics_dev`
  (version 99, so it takes precedence over an installed release). Stop the test server first.

Project layout:

| Path | What |
|---|---|
| `Plugin.cs`, `PluginConfiguration.cs`, `PluginServiceRegistrator.cs` | Plugin entry point, settings, services |
| `Configuration/configPage.html/.js` | The settings page (with the animated preview) |
| `Web/fancy-lyrics.js/.css` | The lyrics view (client) |
| `Services/` | Script injection, saved offsets |
| `LrcLib/` | LRCLIB client, matching, Lyricsfile → enhanced LRC, lyric provider, on-demand fetch, the scheduled task |
| `Romanization/` | Romanizer, kana/Korean/Cyrillic converters, Japanese dictionary manager |
| `Controllers/` | HTTP API |
| `images/` | Logo and banner |

## Third-party software

Shipped with the plugin:

- **[YamlDotNet](https://github.com/aaubry/YamlDotNet)** (MIT) — reads LRCLIB's word-timed
  Lyricsfile format.
- **[NMeCab / LibNMeCab](https://github.com/komutan/NMeCab)** (GPL-2.0-or-later OR LGPL-2.1-or-later)
  — Japanese morphological analysis for kanji readings.

Used from Jellyfin (not shipped): **ICU4N** (ICU license) for Chinese and generic transliteration.

Downloaded on request: **IPADIC** dictionary data for NMeCab (`LibNMeCab.IpaDicBin`, IPADIC license),
from nuget.org.

Lyrics are provided by **[LRCLIB](https://lrclib.net)**, a free, open lyrics database. Lyrics are
the property of their respective rights holders.

See [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

## Version history

**1.0.0.0** — First release.

- Lyrics view: word-by-word highlighting (real and estimated), letter wave on held notes, spring
  scrolling, moving album-art background, interlude dots, duets and backing vocals, click to seek,
  fullscreen mode with its own controls, reduce-motion support.
- Exact audio clock (frame-accurate highlighting).
- Lyrics timing: per-song offset, saved for everyone.
- Romanization: Japanese (with optional dictionary), Korean, Chinese, Cyrillic and more.
- LRCLIB: lyrics on demand, lyric downloader with word timing, and the "Download best lyrics"
  scheduled task.
- Settings page with live preview, task status and Japanese dictionary management.

Development milestones before 1.0 (not released): 0.1 concept page · 0.2 lyrics view and line sync
· 0.3 word fill, dots, background · 0.4 duets, backing vocals, fullscreen · 0.5 LRCLIB · 0.6
estimated word timing · 0.7 romanization · 0.8 timing offset, exact clock, animation overhaul.
