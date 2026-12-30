<p align="center">
  <img src="NagiCore/icon.png" width="96" height="96" alt="Nagi logo">
</p>

<h1 align="center">Nagi 凪</h1>

<p align="center">
  <a href="https://github.com/McflurryQc/Nagi/releases/latest"><img src="https://img.shields.io/github/release-date/McflurryQc/Nagi?label=release" alt="Release date"></a>
  <a href="https://github.com/McflurryQc/Nagi/releases"><img src="https://img.shields.io/github/downloads/McflurryQc/Nagi/total?label=total%20downloads" alt="Total downloads"></a>
  <a href="https://github.com/McflurryQc/Nagi/releases/latest"><img src="https://img.shields.io/github/v/release/McflurryQc/Nagi?label=latest%20release" alt="Latest release version"></a>
</p>

<p align="center">A feature-packed, controller-first console experience for <a href="https://playnite.link/">Playnite Fullscreen</a>.</p>

![Nagi Home with recently played games, Steam friends, and a live player count](screenshots/home.jpg)

## Installation

Requires Windows and Playnite 10 or later.

1. Open [GitHub Releases](https://github.com/McflurryQc/Nagi/releases) and download **Nagi** (`.pthm`) and **Nagi Core** (`.pext`) from the latest release’s **Assets**.
2. Drag both files into Playnite in Desktop Mode, confirm the installs, and restart.
3. Switch to Fullscreen Mode, select **Nagi** under **Settings → Visuals → Theme**, then restart when prompted.
4. Follow Nagi’s first-run setup. Nagi Core is the only required add-on.

**Recommended add-ons**

- **Extra Metadata Loader** adds game logos and lets you download YouTube trailers in fullscreen once you configure yt-dlp.
- **HowLongToBeat** adds completion time estimates.
- **GameActivity** adds play sessions to Activity and Timeline.
- **Playnite Achievements** adds achievements to game pages and the Achievements section.
- **DiscordBridge** adds Discord chat, servers and voice calls to Friends. Turn on **Show Discord** under **Accounts** to use it.

Nagi recommends these add-ons after setup. You can also find them under **Nagi settings → About → Companion add-ons**. Steam trailer streaming uses the Microsoft Edge WebView2 Runtime.

### Before installing an older version

Close Playnite and copy the entire Nagi Core data folder to a safe location. For a standard installation, open `%APPDATA%\Playnite\ExtensionsData\9b9f6bd5-3100-4149-837e-981c786bdd10` in File Explorer. For portable Playnite, look under its `ExtensionsData` folder.

Version 1.2.1 removes collections and recap dismissals from the shared profile file. After a successful protected save, returning to this version can recover those items and Favorites order for the same profile. Changes to which games are favorites survive. Recovery depends on the per-profile copy and cannot restore a deleted profile or data lost before that copy existed.

If you need to restore the full backup, close Playnite, keep a separate copy of the current folder, then restore the saved folder. This also reverts later Nagi settings and profile changes.

## Features

- **Home and Library** let you jump back into recent games or browse, search, filter, and sort your collection with a controller. Home supports optional square covers and can play trailer previews of the selected game, fading the interface away to show them full screen.
- **Quick menu** opens from anywhere in Nagi. Return to or close a running game, adjust audio, control music, and access profiles, themes, settings, and power controls.
- **Friends and chat** show who’s online on Steam and what they’re playing. Sign in by QR code, get friend activity and message notifications, and chat with quick replies or the on-screen keyboard. With the optional DiscordBridge add-on, Discord friends, messages, servers, and voice calls sit right next to Steam.
- **Steam Store** brings deals, new releases, free games, and your wishlist into fullscreen. Compare Steam prices across PC storefronts with **GG.deals** for current offers, historical lows, and optional keyshop prices. **IsThereAnyDeal** powers the official-shop list in **All prices**, with DRM and platform details where available.
- **Game details** bring together HowLongToBeat estimates, live Steam player counts, trailers, screenshots, Steam news and patch notes, and Steam DLC with the add-ons you already own. Browse Steam and Xbox Game Bar captures or revisit your play history in the timeline.
- **Activity and achievements** show your play sessions, weekly totals, most-played games, achievement milestones, and achievement progress. Achievements use the Playnite Achievements add-on.
- **Launch and session screens** show when a game is starting, and a short pop-up shows your playtime and new achievements after you quit. Use the Guide button to switch between Nagi and a running game.
- **Personalization** includes local profiles with their own favorites and appearance, live previews for palettes and wallpapers, and an idle screen. Nagi shows controller battery status and can switch button prompts automatically. Edit game artwork through SteamGridDB and preview game music on hover through UniPlaySong. Top bar sections and preset tabs can show icons. Performance mode keeps Nagi smooth on low-end PCs.
- **Vibepollo streaming** adds **Exit stream** to the Quick menu and remembers settings for each Moonlight client. Set a client’s Performance mode, Library cover size, and startup profile.

Nagi is available in English and French.

## Screenshots

| Library | Game details |
| --- | --- |
| [![Library and game filters](screenshots/library.jpg)](screenshots/library.jpg) | [![Resident Evil Requiem game overview with HowLongToBeat estimates, friends who play it, and screenshots](screenshots/game-details.jpg)](screenshots/game-details.jpg) |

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

## Optional integrations

<details>
<summary>Sound packs</summary>

Open **Nagi settings → Sound → Browse sound packs** to search or sort DeckThemes packs. Press **X** to preview the highlighted pack and **A** to install and use it. PS4, PS5, Switch, Switch 2, Xbox 360, and Xbox One are featured on the first page.

Downloaded packs appear under **Installed** in the dialog and in **Sound pack**. They work offline, and each profile remembers its selection. Nagi is included with the theme and supplies any missing cues.

To delete a download, highlight it under **Installed**, press **Y**, and confirm **Remove**. Profiles using that pack fall back to Nagi until the pack is installed again or a different sound pack is selected.

</details>

<details>
<summary>Store price comparisons</summary>

Add your **GG.deals key** and **IsThereAnyDeal key** in **Nagi settings → Store**. If a key is missing or rejected, the corresponding price check or shop list uses CheapShark in US dollars. Steam prices use your selected Store currency. [Get a GG.deals API key](https://gg.deals/api/) · [Get an IsThereAnyDeal API key](https://isthereanydeal.com/apps/)

</details>

<details>
<summary>Vibepollo streaming setup</summary>

Verified with Vibepollo 2.18.9.

1. In Vibepollo’s web UI, create an API token with `GET /api/clients/list` to detect clients and `POST /api/apps/close` to end the stream. [Vibepollo API documentation](https://github.com/Xenthio/Vibepollo/blob/master/docs/api.md)
2. In fullscreen, open **Nagi settings → Streaming**. Set **HTTPS port** if it differs from the default of `47990`, then enter the **Vibepollo token**. If Nagi asks you to trust the host certificate, confirm only if the displayed SHA-256 fingerprint matches your host certificate.
3. Connect from Moonlight to register the client. Select it under **Streaming** to set **Stream look** for Performance mode and **Cover size** for Library. With multiple Nagi profiles, you can also choose which **Profile** signs in when Playnite starts from that client. These client settings apply when Vibepollo identifies it as the only connected client.
4. While streaming, choose **Exit stream** in the Quick menu’s power row. Nagi asks for confirmation if a game is running. When Vibepollo closes the streamed app, Playnite quits.

</details>

<details>
<summary>Discord</summary>

1. Install [DiscordBridge](https://github.com/justin-delano/DiscordBridge/releases) from **Companion add-ons** and restart Playnite. Nagi targets version 1.0.0. For a more reliable experience, we recommend **Auto** mode. Sign in to DiscordBridge’s web session with the same account you use in the Discord desktop app.
2. In fullscreen, open **Nagi settings → Accounts → Show Discord**. Each profile starts with this off. If Friends is hidden, enable it under **Top bar**.
3. In **Friends**, press **RB** for Discord or **LB** for Steam. Choose Friends, Messages or Servers. **A** opens a conversation or previews a voice room. Choose **Join voice** to connect. **B** goes back one level and stops at the Discord menu. Press **LB** or select **Steam** to switch back.
4. Press **Up** from the top of the navigation list to focus your Discord account. Press **A** to choose a status when DiscordBridge supports it.
5. In a writable conversation, press **X** to open the fullscreen keyboard. Confirm the draft, then choose **Send**. During a local call, the Friends pill shows a Discord icon. Call controls appear under Discord navigation and in the **Start** menu. From a game, press **Guide** first. When a game and call are both active, the Quick menu uses compact cards.

Press **B** during a conversation or server load to return to its row. If DiscordBridge is still busy, Nagi waits before opening your next selection. A busy call control asks you to try again. Nagi never queues a delayed mute, deafen or hang-up.

If Friends fails to refresh, open Friends in the Discord desktop app and select **Try again** in Nagi. Previously loaded rows stay read-only until the refresh succeeds. If Discord Desktop fails to expand a folder, Nagi can list the servers from DiscordBridge’s folder data. Servers without a known name are numbered in folder order. Opening a server still requires DiscordBridge to reach it.

When you revisit Discord Friends, Messages, Servers or a server’s channels, Nagi shows up to 100 rows from the last successful load while refreshing. Channel previews cover the eight most recently used servers with stable numeric IDs. You can browse cached rows while the list refreshes. Actions become available once DiscordBridge confirms the live list. Nagi keeps up to 64 portraits and the latest 50 messages from each of eight conversations in memory. Reopening a channel or DM with a stable ID shows recent messages in the chat panel. You can scroll while it refreshes. Sending stays disabled until DiscordBridge confirms the conversation. Changing profile, account or source, losing the session or disabling Discord clears this cache.

Discord chats show bot cards with the available author, title and description. DiscordBridge 1.0.0 omits embed footers. Supported JPEG, PNG, WebP and GIF previews appear inline. Discord Desktop sometimes reports a GIF without a link. Nagi shows that the preview is unavailable and updates the row when DiscordBridge supplies it. DiscordBridge pauses animation during games.

A dot on the Discord tab signals unread direct messages. **Messages** counts unread conversations. Each DM shows its unread count or a dot when DiscordBridge only reports unread activity. Friends show a badge when Nagi can identify their DM. Servers and channels never add badges or pop-ups in Nagi.

With **Accounts → Show Discord** on, use **Nagi settings → Friends → Pop-ups → Discord messages and calls** to control DM previews and incoming calls across Nagi, including Home. When someone calls, a dialog shows who it is with **Answer** and **Decline**. Answering uses audio only. It stays on top of Nagi until you choose or the call stops ringing. During a game, press **Guide** to come back to Nagi and answer. Pressing **Guide** again returns to the game, and the dialog is still there when you come back. Previews stay hidden until the game ends. Turning previews off leaves unread badges and Steam preferences unchanged. Apart from calls, only notifications DiscordBridge identifies as direct messages can appear. Discord message cards use the same portrait and **Reply** shortcut as Steam. The sender’s initial appears while their picture loads or if no portrait is available. When **Reply** appears, click the card or press the left stick (**L3**) to open the DM in **Friends → Discord → Messages**. Press **B** to return to Messages. Alerts stay informational when the DM lacks a stable ID, Friends is hidden, or opening the chat would interrupt a draft or dialog.

All enabled profiles use the same Discord session. DiscordBridge can keep local message history and display its own notifications. Disabling Show Discord hides the integration and leaves the Discord session and any call running. [The author describes the account risk of automating Discord](https://github.com/justin-delano/DiscordBridge/tree/v1.0.0#how-it-works).

</details>

## Support me

Nagi is a hobby project to bring a feature-rich console experience to Playnite. It’s free and always
will be. If you enjoy it and want to support me, you can buy me a coffee ☕

[![Support me on Ko-fi](https://img.shields.io/badge/Ko--fi-Support%20me-FF5E5B?logo=ko-fi&logoColor=white)](https://ko-fi.com/mcflurryqc)

## License

[MIT](LICENSE). See [third-party notices](NOTICE.md).
