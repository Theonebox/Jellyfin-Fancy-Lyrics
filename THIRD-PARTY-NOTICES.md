# Third-party notices

Fancy Lyrics ships with, uses, or downloads on request the following third-party software.

## Shipped with the plugin

### YamlDotNet 18.1.0

Reads LRCLIB's word-timed "Lyricsfile" (YAML) format.
<https://github.com/aaubry/YamlDotNet>

MIT License

Copyright (c) Antoine Aubry and contributors

Permission is hereby granted, free of charge, to any person obtaining a copy of this software and
associated documentation files (the "Software"), to deal in the Software without restriction,
including without limitation the rights to use, copy, modify, merge, publish, distribute,
sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all copies or
substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT
NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND
NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM,
DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT
OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.

### LibNMeCab 0.10.2 (NMeCab)

Japanese morphological analysis, used for kanji readings in romanization.
<https://github.com/komutan/NMeCab>

NMeCab - Tsuyoshi Komuta. MeCab - Taku Kudo, and Nippon Telegraph and Telephone Corporation.

Dual-licensed under the GNU General Public License, version 2 or later, **or** the GNU Lesser
General Public License, version 2.1 or later. Fancy Lyrics uses it under the terms of the
**LGPL-2.1-or-later**: `LibNMeCab.dll` is shipped unmodified as a separate file and can be replaced
with any compatible build. Its source code is available at the address above.
Full license text: <https://www.gnu.org/licenses/old-licenses/lgpl-2.1.html>

## Used from Jellyfin (not shipped)

### ICU4N

Chinese (pinyin) and generic script transliteration. Jellyfin ships ICU4N itself; the plugin only
references it. Licensed under the Unicode/ICU license. <https://github.com/NightOwl888/ICU4N>

## Downloaded on request

### IPADIC (LibNMeCab.IpaDicBin 0.10.0)

The Japanese dictionary for NMeCab. Downloaded from nuget.org only when an administrator presses
**Download** on the settings page, verified against the package's SHA-512, and stored in the
plugin's configuration folder. The dictionary data is distributed under the IPADIC license (its
`COPYING` file is included in the download). <https://www.nuget.org/packages/LibNMeCab.IpaDicBin>

## Services

### LRCLIB

Lyrics lookups use the LRCLIB API (<https://lrclib.net>), a free, open lyrics database. Lyrics are
the property of their respective rights holders.
