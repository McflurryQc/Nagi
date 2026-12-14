# Notices

Nagi is released under the MIT License (see `LICENSE`). It bundles or derives from the third-party works listed
below, each under its own license.

## Store trailer playback

- `NagiCore/Trailer/hls.min.js`: hls.js 1.6.19, https://github.com/video-dev/hls.js, Apache License 2.0.
  The upstream notice and license accompany the bundle in `NagiCore/Trailer`.
- Microsoft Edge WebView2 SDK 1.0.3800.47 is distributed under the BSD 3-Clause license. The SDK license and third-party
  notices accompany the built add-on in the `Trailer` folder. The Edge WebView2 Runtime is supplied by Windows or Microsoft.

## Playnite

The theme in `theme\` was generated from Playnite's default fullscreen theme template with Playnite's Toolbox, and
Nagi replaces its views over time.

Playnite, https://github.com/JosefNemec/Playnite, MIT License, Copyright (c) 2020 Josef Nemec.

Assets that came with the template, as Playnite ships them:

- `theme\Images\applogo*`, `theme\Images\custom_cover_background.png`, `theme\Images\ButtonPrompts\`: Playnite's own,
  under its MIT License above.

## Code from Selene

Nagi is written fresh, with Selene and Keven Gauthier's fork of it as reading material. These files are ported on
purpose and keep their origin in a comment at the top.

- `NagiCore\SteamProtocol.cs`, `NagiCore\SteamRules.cs`, `NagiCore\SteamLogin.cs`: Steam's client protocol over a
  WebSocket, the rules of Nagi's Steam login and the QR sign-in, ported from Keven Gauthier's own commits in his fork
  of Selene. `NagiCore\SteamConnection.cs` follows the same fork's connection
  for its protocol details (message numbers, logon fields, token renewal, server list). Keven's code, reused by him
  in Nagi under Nagi's MIT License.
- `NagiCore\ChatStore.cs`: Steam chat (history, live messages, sending, unread, marking read), ported from `ChatData.cs`
  in the same fork (Keven's commits f8adf40 and 9864783), with the chat text rules `PlainText`, `Preview` and
  `Sendable` added to `SteamRules.cs` from that fork's version. Keven's code, reused by him in Nagi under Nagi's MIT
  License.
- `NagiCore\Achievements.cs`: the read of every game for Playnite Achievements 4.3 (`GetCachedGameIds`, then each game
  as its own screen reads it), ported from `AchievementsData.cs` in the same fork (Keven's commit 8b96a53). Keven's
  code, reused by him in Nagi under Nagi's MIT License.
- `NagiCore\BigPicture.cs`: Steam's store opened in Big Picture (the link sent once Big Picture's ready line is in
  Steam's `webhelper.txt`, Steam's windows found by their SDL class, Nagi brought back when Big Picture closes), ported
  from `SteamShop.cs` in the same fork (Keven's commit f0a3a55). Keven's code, reused by him in Nagi under Nagi's MIT
  License.
- `NagiCore\GameTimeline.cs`: the rules of a game's timeline (sessions under a minute left out, a session counted on the
  day it started, play-only days under 30 minutes dropped, "First played" only when the sessions add up to Playnite's
  play time within 10 minutes or 10 %, the library date ending the list only when it is no later than the oldest day),
  after `GameTimeline.cs` in the same fork (Keven's commit 90edc7f). Rewritten for Nagi's types; Keven's design, reused
  by him in Nagi under Nagi's MIT License.
- `NagiCore\QrCode.cs`: the QR code encoder from Selene, https://github.com/mattxslv/Selene, MIT License, Copyright (c)
  2026 Matthew Silva. Its notice follows.
- `NagiCore\TrophySetup.cs`: setting Playnite Achievements up from the couch (its first-time page marked done, the Steam
  account given, the quiet check through its refresh entry, the note that resumes a check cut short, the recheck after
  an update) and Steam desktop's most recent user, from Selene's `SeleneCore\src\AchievementsData.cs` and
  `SeleneCore\SelenePaths.cs`, https://github.com/mattxslv/Selene, MIT License, Copyright (c) 2026 Matthew Silva. Its
  notice follows.

### Selene licence

```
MIT License

Copyright (c) 2026 Matthew Silva

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## Sounds

The sounds in `theme\Audio` are Nagi's own, synthesized by `tools\sounds.ps1`, and under Nagi's MIT License.

## Fonts

- `theme\Fonts\Manrope-*.ttf`: Manrope, https://github.com/googlefonts/manrope, Copyright 2018 The Manrope Project
  Authors, SIL Open Font License 1.1 (full text in `theme\Fonts\Manrope-OFL.txt`). The static Regular, Medium,
  SemiBold, Bold and ExtraBold files, unmodified.

## Icons

The geometries between the "Nagi icons" markers in `theme\Media.xaml` are converted from SVG by
`tools\make-icons.ps1`.

- `NagiIcon*`: Lucide, https://lucide.dev, ISC License, Copyright (c) 2026 Lucide Icons and Contributors. Some are
  derived from Feather, MIT License, Copyright (c) 2013-present Cole Bemis. Both notices follow below.
  The Quick menu adds cast, headphones, music, pause, skip-back, skip-forward and volume-x.
- `NagiPlatform*`: Simple Icons, https://simpleicons.org, CC0 1.0. The logos are trademarks of their owners and are
  used only to show which store or console a game belongs to.
  `NagiPlatformSwitch` uses the Nintendo Switch icon from [Simple Icons 13.21.0](https://github.com/simple-icons/simple-icons/blob/13.21.0/icons/nintendoswitch.svg).

### Lucide licence

ISC License

Copyright (c) 2026 Lucide Icons and Contributors

Permission to use, copy, modify, and/or distribute this software for any
purpose with or without fee is hereby granted, provided that the above
copyright notice and this permission notice appear in all copies.

THE SOFTWARE IS PROVIDED "AS IS" AND THE AUTHOR DISCLAIMS ALL WARRANTIES
WITH REGARD TO THIS SOFTWARE INCLUDING ALL IMPLIED WARRANTIES OF
MERCHANTABILITY AND FITNESS. IN NO EVENT SHALL THE AUTHOR BE LIABLE FOR
ANY SPECIAL, DIRECT, INDIRECT, OR CONSEQUENTIAL DAMAGES OR ANY DAMAGES
WHATSOEVER RESULTING FROM LOSS OF USE, DATA OR PROFITS, WHETHER IN AN
ACTION OF CONTRACT, NEGLIGENCE OR OTHER TORTIOUS ACTION, ARISING OUT OF
OR IN CONNECTION WITH THE USE OR PERFORMANCE OF THIS SOFTWARE.

### Feather licence (for the Lucide icons derived from Feather)

The MIT License (MIT)

Copyright (c) 2013-present Cole Bemis

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.

## Wallpapers

Nagi fetches online wallpapers from wallhaven.cc at run time. No wallpapers ship with Nagi.

## Palettes

The files in `theme\Palettes` other than `nagi.json` take their colors from these published color schemes. Nagi
assigns them to its own color roles and derives the translucent scrim and glass values. For 4.5:1 text contrast, the
muted ink of Everforest and Rosé Pine Dawn is a shade between two of the scheme's own colors.

- `catppuccin-mocha.json`, `catppuccin-latte.json`: Catppuccin, https://github.com/catppuccin/catppuccin, MIT License,
  Copyright (c) 2021-present Catppuccin Org.
- `tokyo-night.json`: Tokyo Night, https://github.com/enkia/tokyo-night-vscode-theme, MIT License, by enkia.
- `nord.json`: Nord, https://github.com/nordtheme/nord, MIT License, Copyright (c) 2016-present Sven Greb.
- `gruvbox.json`: Gruvbox, https://github.com/morhetz/gruvbox, MIT/X11 License, by Pavel Pertsev (morhetz).
- `rose-pine-dawn.json`: Rosé Pine, https://github.com/rose-pine/rose-pine-palette, MIT License, by the Rosé Pine
  contributors.
- `kanagawa.json`: Kanagawa, https://github.com/rebelot/kanagawa.nvim, MIT License, by Tommaso Laurenzi (rebelot).
- `everforest.json`: Everforest, https://github.com/sainnhe/everforest, MIT License, by sainnhe.

### Palettes from Omarchy

These files take their colors from the themes of Omarchy, https://github.com/basecamp/omarchy, read from its
`themes\<name>\colors.toml` at commit c82aef5e (Osaka Jade at 32481c89, before Omarchy replaced it). Background, surface,
ink, accent, green and yellow are the theme's own; Nagi derives the rest as above, takes the muted ink as a shade between
the theme's ink and background for 4.5:1 text, and uses Nagi's or Catppuccin Latte's green and yellow where the theme's
are grey or too faint to read. Frost is Omarchy's Lumon theme. Flexoki Light is based on Flexoki,
https://github.com/kepano/flexoki, MIT License, Copyright (c) 2023 Steph Ango.

- `ethereal.json`, `flexoki-light.json`, `hackerman.json`, `last-horizon.json`, `frost.json`, `lupine.json`,
  `matte-black.json`, `miasma.json`, `osaka-jade.json`, `retro-82.json`, `ristretto.json`, `vantablack.json`,
  `white.json`

```
MIT License

Copyright (c) David Heinemeier Hansson

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```
