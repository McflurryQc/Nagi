<p align="center">
  <img src="NagiCore/icon.png" width="96" height="96" alt="Nagi logo">
</p>

<h1 align="center">Nagi 凪</h1>

<p align="center">A feature-packed, controller-first console experience for <a href="https://playnite.link/">Playnite Fullscreen</a>.</p>

![Nagi Home with recently played games, Steam friends, and a live player count](screenshots/home.jpg)

## Installation

Requires Windows and Playnite 10 or later.

1. Open [GitHub Releases](https://github.com/McflurryQc/Nagi/releases) and download **Nagi** (`.pthm`) and **Nagi Core** (`.pext`) from the latest release’s **Assets**.
2. Drag both files into Playnite in Desktop Mode, confirm the installs, and restart.
3. Switch to Fullscreen Mode, select **Nagi** under **Settings → Visuals → Theme**, then restart when prompted.
4. Follow Nagi’s first-run setup. It checks for **Extra Metadata Loader**, **HowLongToBeat**, and **GameActivity**, and offers to install any that are missing.

## Features

- **Home and Library** let you jump back into recent games or browse, search, filter, and sort your collection with a controller.
- **Quick menu** opens from anywhere in Nagi. Return to or close a running game, adjust audio, control music, and access profiles, themes, settings, and power controls.
- **Steam Friends and chat** show who’s online and what they’re playing. Send messages with quick replies or the on-screen keyboard.
- **Steam Store** brings deals, new releases, free games, your wishlist, and price comparisons into fullscreen.
- **Game details** surface HowLongToBeat estimates, live Steam player counts, trailers, screenshots, and captures.
- **Activity and achievements** show your play sessions, weekly totals, most-played games, and achievement progress. Achievements use the Playnite Achievements add-on.
- **Personalization** includes local profiles, color palettes, wallpapers, and Xbox, PlayStation, or Nintendo button prompts.

## Screenshots

| Library | Game details |
| --- | --- |
| [![Library and game filters](screenshots/library.jpg)](screenshots/library.jpg) | [![Game overview with HowLongToBeat and live player count](screenshots/game-details.jpg)](screenshots/game-details.jpg) |

| Steam Friends | Steam Chat |
| --- | --- |
| [![Steam Friends grouped by status](screenshots/friends.jpg)](screenshots/friends.jpg) | [![Steam Chat with quick replies and an on-screen keyboard](screenshots/chat.jpg)](screenshots/chat.jpg) |

| Steam Store | Activity |
| --- | --- |
| [![Steam Store browsing with game prices and discounts](screenshots/store.jpg)](screenshots/store.jpg) | [![Activity with playtime totals and most-played games](screenshots/activity.jpg)](screenshots/activity.jpg) |

| Themes and wallpapers | Nagi settings |
| --- | --- |
| [![Nagi theme customization with a wallpaper preview and the Use button hint](screenshots/themes-wallpapers.jpg)](screenshots/themes-wallpapers.jpg) | [![Nagi settings with appearance, controls, sound, and streaming categories](screenshots/nagi-settings.jpg)](screenshots/nagi-settings.jpg) |

### Quick menu

![Quick menu over the Library with Hollow Knight running and Return to game and Close game controls at the top](screenshots/quick-menu.jpg)

<details>
<summary>Optional Vibepollo streaming setup</summary>

Verified with Vibepollo 2.18.9.

In Vibepollo’s **Clients → API Tokens**, create a token limited to
`GET /api/clients/list`. In Playnite Desktop Mode, open **Add-ons → Generic →
Nagi Core**, enter the token and your local HTTPS port (47990 by default),
then choose **Test connection**. If Vibepollo uses a self-signed certificate,
compare the SHA-256 fingerprint shown by Nagi with your host certificate.
Confirm the match, test again, and save.

In Nagi fullscreen, open **Nagi settings → Streaming**. Connect once
from Moonlight to add a device. Choose **Stream look** to enable Performance
mode for that device, or change its **Cover size** in Library. The overrides
apply only while that device is the sole connected client and Nagi can read
the host.

</details>

## License

[MIT](LICENSE). See [third-party notices](NOTICE.md).
