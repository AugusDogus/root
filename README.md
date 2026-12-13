# Root Six Player

A mod and launcher for private six-player games of [Root](https://store.steampowered.com/app/965580/Root/) with Steam friends, on Windows and Linux.

![A six-player Root match with two Vagabonds on the Mountain map](docs/screenshots/board.png)

## Download

**[Download Root Six Player](https://github.com/AugusDogus/root/releases/latest)**

| System | Download and run |
| --- | --- |
| Windows | Run `RootSixPlayer-…-Setup.exe`, then open **Root Six Player** from the Start menu |
| Linux | Download `RootSixPlayer-…-x86_64.AppImage`, allow it to run as a program in file properties, then open it |

Open Steam, sign in and close ordinary Root. The launcher prepares separate copies for the board and the rules host, then opens the game. First launch can take a few minutes. Everyone in a match should use the same release.

![The launcher showing six wooden miniatures and the setup progress panel](docs/screenshots/launcher.png)

## Requirements

| Component | Requirement |
| --- | --- |
| Platform | Windows or Linux, x86_64 |
| Game | Root installed through Steam, version **2.1.5**, build **22238765** |
| Steam | Running and signed in |
| Linux | Proton Experimental and Steam Linux Runtime 4, installed through Steam |

## Features

- Six seats for friends, faction AI, or Clockwork bots.
- Steam invitations and peer-to-peer multiplayer.
- Root's faction selection, maps, decks, and advanced setup.
- In-game chat, turn timers, autosaves, and match recovery.
- All installed gameplay expansions available in the private playtest.

![Root's game settings with map, deck, timer, AI difficulty, and faction options](docs/screenshots/settings.png)

## Play with friends

1. Choose **Host a game** and leave a human seat open for each friend. Set the map, deck and timer in Game Settings.
2. For a suggested table, open **Lineup**. Use **Keep** to lock a faction and **Shuffle** to change the others. **Use AI** fills one guest seat. **Use lineup** applies the preview. Leave Lineup closed for faction drafts or random factions.
3. Create the room. Choose **Invite friends**, select an open seat and confirm the Steam friend to invite.
4. Friends open the launcher and choose **Join friends** before accepting the invitation. Otherwise Steam opens ordinary Root. Each friend chooses a faction in the waiting room and clicks **Join Game**.
5. Start when all human players have joined and are connected. Keep the host's game running during play.

## At the table

- Open **Match** with the player icon beside chat in the top right. Click a faction row to inspect its sheet. Choose **Results** after the game to see the final standings again.
- **Table talk** and **Banter** send a line to everyone when you click it. Choose **Back to table** to leave without sending. **Mute player** hides that player's messages only for you.
- After a disconnect, let the guest reconnect. The host can use **Manage** to invite them again. **Reassign** invalidates the old invitation. **Resign** permanently hands your faction to the AI.
- Matches save automatically. The host can choose **Resume a game**, find the match by date, map, deck and turn, then send fresh invitations. **Active turn timers keep running while the host is closed.**
- If your turn times out, AI takes over your faction. You can still watch moves and use chat, just as you can after resigning. Open **Match** to check who controls each faction.

## Updates and troubleshooting

The launcher checks for updates when opened. On Windows, it updates the installed launcher and restarts. On Linux, it replaces the AppImage in place and restarts. Keep it in a writable folder and use the same file each time. Updates preserve compatible saved matches. Close Root before updating.

If you have 0.7.6 or earlier, download the current release manually. The older launcher checks the previous repository name.

If Linux reports that FUSE is unavailable, run the AppImage with `--appimage-extract-and-run`.

A failed update check keeps the installed version usable. You can also download the latest launcher from the release page.

If something goes wrong, use **Copy diagnostics** in the **Match** menu or on the error screen. Include that text when [reporting an issue](https://github.com/AugusDogus/root/issues).

## Playtest status

Friends have played earlier builds between separate Steam accounts on Windows and Linux. See the [local playtest report](docs/playtest-0.8.0.md) for the current build and remaining checks.

## Development

[Build and test](docs/development.md) · [CI and releases](docs/launcher-ci.md) · [UI audit](docs/native-ui-audit.md) · [Release notes](RELEASE.md)

[Screenshot provenance](docs/screenshots/README.md). Bundled dependencies include their license notices and corresponding sources where required.
