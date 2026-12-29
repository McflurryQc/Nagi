# Notices

Nagi is MIT-licensed. See [LICENSE](LICENSE).

## Optional live wallpaper samples

The following locally installed review clips are separate from the theme and plugin packages. Each adaptation retains the indicated license.

### Northern Lights

[Aurora borealis timelapse](https://commons.wikimedia.org/wiki/File:Aurora_borealis_timelapse.webm) by Harriniva Hotels&Safaris, from the silent Wikimedia Commons edit. [CC BY 3.0](https://creativecommons.org/licenses/by/3.0/). A Lapland lake excerpt slowed to 24 fps and crossfaded into a 12-second loop.

### Mountain Mist

[Fog covering mountain time lapse](https://commons.wikimedia.org/wiki/File:Fog_covering_mountain_time_lapse.webm) by Athulvis. [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/). Cropped, resized, color graded, slowed to 24 fps and crossfaded into a 17-second loop.

### Amber Ridge

[Sunset at Naked Creek Overlook, Shenandoah National Park](https://commons.wikimedia.org/wiki/File:Sunset_at_Naked_Creek_Overlook_Shenandoah_National_Park_VA_2024-10-11.60fps.uhd4k.webm) by G. Edward Johnson. [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/). Cropped in time, scaled from UHD, color graded, slowed and played forward and backward over 28 seconds.

## Playnite

Nagi uses Playnite's default fullscreen theme template and its assets in
`theme/Images/` (`applogo*`, `custom_cover_background.png`, and `ButtonPrompts/`).
[Playnite](https://github.com/JosefNemec/Playnite) · MIT License · Copyright (c) 2020 Josef Nemec.

## Selene

[Selene](https://github.com/mattxslv/Selene) inspired Nagi. `NagiCore/QrCode.cs`
and `NagiCore/TrophySetup.cs` include code adapted from Selene under the MIT License below.

The startup focus behavior in `NagiCore/StartupIntro.cs`, `NagiCore/ForegroundWindow.cs`,
and `NagiCore/LaunchWatch.cs` adapts the startup window handoff from Keven's Selene fork.
`NagiCore/ForegroundWindow.cs` also contains the foreground helper moved from `BigPicture.cs`.

Nagi also reuses original code by McflurryQc in `NagiCore/` (`Achievements.cs`, `BigPicture.cs`,
`ChatStore.cs`, `GameTimeline.cs`, `SteamConnection.cs`, `SteamLogin.cs`,
`SteamProtocol.cs`, and `SteamRules.cs`).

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

## Store trailer playback

- `NagiCore/Trailer/hls.min.js` contains [hls.js](https://github.com/video-dev/hls.js) 1.6.19 under Apache License 2.0.
  See `hls-LICENSE.txt` and `APACHE-2.0.txt` alongside the bundle.
- Microsoft Edge WebView2 SDK 1.0.3800.47 uses the BSD 3-Clause license. Its license and third-party
  notices ship in the add-on's `Trailer/` folder.

## Fonts

- `theme/Fonts/Inter-*.ttf`, `theme/Fonts/InterDisplay-*.ttf` · [Inter](https://github.com/rsms/inter) 4.1 ·
  Copyright 2016 The Inter Project Authors · SIL Open Font License 1.1 (`Inter-OFL.txt`).
- `theme/Fonts/Manrope-*.ttf` · [Manrope](https://github.com/googlefonts/manrope) · Copyright 2018 The
  Manrope Project Authors · SIL Open Font License 1.1 (`Manrope-OFL.txt`).
- `theme/Fonts/JetBrainsMono-*.ttf` · [JetBrains Mono](https://github.com/JetBrains/JetBrainsMono) 2.304 · Copyright
  2020 The JetBrains Mono Project Authors · SIL Open Font License 1.1 (`JetBrainsMono-OFL.txt`).
- `theme/Fonts/Nunito-*.ttf` · [Nunito](https://github.com/googlefonts/nunito), static instances served by Google
  Fonts · Copyright 2014 The Nunito Project Authors · SIL Open Font License 1.1 (`Nunito-OFL.txt`).
- `theme/Fonts/IBMPlexSans-*.ttf` · [IBM Plex Sans](https://github.com/IBM/plex) 1.1.0 · Copyright 2017 IBM Corp.
  with Reserved Font Name "Plex" · SIL Open Font License 1.1 (`IBMPlexSans-OFL.txt`).

## Icons

- `NagiIcon*` in `theme/Media.xaml` · [Lucide](https://lucide.dev), ISC License, including icons
  derived from Feather, MIT License. Both notices follow.
- `NagiPlatform*` in `theme/Media.xaml` · [Simple Icons](https://simpleicons.org), CC0 1.0, including
  the [Discord icon](https://github.com/simple-icons/simple-icons/blob/13.21.0/icons/discord.svg) and
  the [Nintendo Switch icon from v13.21.0](https://github.com/simple-icons/simple-icons/blob/13.21.0/icons/nintendoswitch.svg).
  Brand logos are trademarks of their respective owners.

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

## Palettes

These palettes are in `theme/Palettes/`.

- `catppuccin-mocha.json`, `catppuccin-latte.json` · [Catppuccin](https://github.com/catppuccin/catppuccin) · MIT License · Copyright (c) 2021-present Catppuccin Org.
- `tokyo-night.json` · [Tokyo Night](https://github.com/enkia/tokyo-night-vscode-theme) · MIT License · enkia.
- `nord.json` · [Nord](https://github.com/nordtheme/nord) · MIT License · Copyright (c) 2016-present Sven Greb.
- `gruvbox.json` · [Gruvbox](https://github.com/morhetz/gruvbox) · MIT/X11 License · Pavel Pertsev (morhetz).
- `rose-pine-dawn.json` · [Rosé Pine](https://github.com/rose-pine/rose-pine-palette) · MIT License · Rosé Pine contributors.
- `kanagawa.json` · [Kanagawa](https://github.com/rebelot/kanagawa.nvim) · MIT License · Tommaso Laurenzi (rebelot).
- `everforest.json` · [Everforest](https://github.com/sainnhe/everforest) · MIT License · sainnhe.

### Omarchy

`ethereal.json`, `flexoki-light.json`, `hackerman.json`, `last-horizon.json`, `frost.json`,
`lupine.json`, `matte-black.json`, `miasma.json`, `osaka-jade.json`, `retro-82.json`,
`ristretto.json`, `vantablack.json`, and `white.json` use colors from [Omarchy](https://github.com/basecamp/omarchy).
Frost uses Omarchy's Lumon palette. Flexoki Light draws from [Flexoki](https://github.com/kepano/flexoki)
· MIT License · Copyright (c) 2023 Steph Ango.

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
