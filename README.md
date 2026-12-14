# Root Six Player

A mod and launcher for private six-player games of [Root](https://store.steampowered.com/app/965580/Root/) with Steam friends, on Windows and Linux.

![A six-player Root match with two Vagabonds on the Mountain map](docs/screenshots/board.png)

## Download

**[Download Root Six Player](https://github.com/AugusDogus/root/releases/latest)**

Make sure you're signed in to Steam and have Root installed. The launcher starts the game for you.

| System | Download and run |
| --- | --- |
| Windows | Run `RootSixPlayer-…-Setup.exe`, then open **Root Six Player** from the Start menu |
| Linux | Download `RootSixPlayer-…-x86_64.AppImage`, allow it to run as a program in file properties, then open it |

If the launcher offers to add a [Steam Library shortcut](#steam-overlay-experimental), choose how to start.

- **Play directly** opens the game without restarting Steam.
- **Restart Steam and add** adds Root Six Player to your Library with its own artwork, then opens the game. Save and close any open games first.

![Root Six Player offering to play directly or restart Steam and add the game and its Library artwork](docs/screenshots/launcher.png)

The launcher prepares separate copies for the board and the rules host, then opens the game. First launch can take a few minutes. The progress window stays open while Root loads the main menu. Everyone in a match should use the same release.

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

![Six Player setup with one human and five AI factions, from Woodland Alliance to Vagabond](docs/screenshots/setup.png)

## Play with friends

1. Choose **Host a game** and leave a human seat open for each friend. Set the map, deck and timer in Game Settings.
2. For a suggested table, open **Lineup**. Use **Keep** to lock a faction and **Shuffle** to change the others. **Use AI** fills one guest seat. **Use lineup** applies the preview. Leave Lineup closed for faction drafts or random factions.
3. Create the room. Choose **Invite friends**, select an open seat and confirm the Steam friend to invite.
4. Friends open the launcher and choose **Join friends** before accepting the invitation. Otherwise Steam opens ordinary Root. Each friend chooses a faction in the waiting room and clicks **Join Game**.
5. Start when all human players have joined and are connected. Keep the host's game running during play.

| Game Settings | Lineup |
| --- | --- |
| ![Map, deck, timer, AI difficulty and faction options](docs/screenshots/settings.png) | ![Six suggested factions with Eyrie Dynasties locked for the next shuffle](docs/screenshots/lineup.png) |

### Steam overlay (experimental)

**Steam friends** opens Friends & Chat from **Join friends** or **Match** when Steam's overlay is available. If it doesn't open, leave the game running and switch to Steam to accept an invitation.

On Windows and native Linux Steam, the launcher can add **Root Six Player** as a separate game in your Library. It includes portrait and wide covers, a banner, a transparent logo and a sidebar icon. Ordinary **Root** keeps its own artwork and launch options.

1. Enable the Steam Overlay in **Steam → Settings → In Game**. Save and close any other games first.
2. Open the installed Windows launcher or the Linux AppImage. Choose **Restart Steam and add**. The launcher waits for Steam to exit, adds the shortcut and asks Steam to open it. If Steam is already closed and the launcher can identify your profile, it adds the shortcut without a restart prompt.
3. Next time, open **Root Six Player** from Steam or use the same launcher. Both use the Library entry. Keep the AppImage in place.

Already have a shortcut with blank artwork? Open the updated launcher from outside Steam once. It fills in missing artwork and keeps your custom images and icon.

**Play directly** skips setup for this launch. Escape cancels. You can also start the launcher with `--direct` to skip the shortcut. If the launcher can't identify a profile or finds a conflicting shortcut, it leaves the Library alone. Start Steam and sign in to play directly. Flatpak and Snap installations use direct launch.

Steam's global overlay setting stays under your control. We verified that **Join friends** opens the overlay through the real Linux Steam client. Live activation on Windows still needs testing.

<details>
<summary>Optional fallback using ordinary Root's Launch Options</summary>

Open **Root → Properties → General → Launch Options**. Keep a copy of any existing options. Enter the full path to the launcher in quotes followed by `--steam -- %command%`. Replace the sample path for your platform below.

| System | Example launch options |
| --- | --- |
| Windows | `"C:\Users\Player\AppData\Local\Programs\Root Six Player\RootSixPlayer.exe" --steam -- %command%` |
| Linux | `"/home/player/Applications/RootSixPlayer.AppImage" --steam -- %command%` |

Use **Play** on ordinary Root in Steam to start the mod. Restore your original launch options to open ordinary Root again.

</details>

### Controller and keyboard

Use the D-pad, left stick or arrow keys to focus a Six Player button. Press the primary button or Enter to select it. Use the secondary button or Escape to go back. On setup, in the lobby and on the board, use View or F6 to open **Lineup**, **Invite friends** or **Match** when visible. Root handles its own setup controls and board actions. Move the mouse to switch back to pointer input.

## At the table

- Open **Match** with the player icon beside chat in the top right. Click a faction row to inspect its sheet. Choose **Results** after the game to see the final standings again.
- **Table talk** and **Banter** send a line to everyone when you click it. Choose **Back to table** to leave without sending. **Mute player** hides that player's messages only for you.
- After a disconnect, let the guest reconnect. The host can use **Manage** to invite them again. **Reassign** invalidates the old invitation. **Resign** permanently hands your faction to the AI.
- Matches save automatically. The host can choose **Resume a game**, find the match by date, map, deck and turn, then send fresh invitations. **Active turn timers keep running while the host is closed.**
- If your individual turn times out, AI takes over your faction. You can still watch moves and use chat, just as you can after resigning. Open **Match** to check who controls each faction. On a shared countdown, Root can make the remaining choices automatically.

## Updates and troubleshooting

The launcher checks for updates when opened. On Windows, it updates the installed launcher and restarts. On Linux, it replaces the AppImage in place and restarts. Keep it in a writable folder and use the same file each time. Updates preserve compatible saved matches. Close Root before updating.

If you have 0.7.6 or earlier, download the current release manually. The older launcher checks the previous repository name.

If Linux reports that FUSE is unavailable, run the AppImage with `--appimage-extract-and-run`.

A failed update check keeps the installed version usable. You can also download the latest launcher from the release page.

If something goes wrong, use **Copy diagnostics** in the **Match** menu or on the error screen. Include that text when [reporting an issue](https://github.com/AugusDogus/root/issues).

## Playtest status

Friends have played earlier builds between separate Steam accounts on Windows and Linux. The [pre-1.0 report](docs/playtest-pre-1.0.md) covers 0.8.2 through 0.8.4 and remaining checks. See the [previous playtest report](docs/playtest-0.8.0.md) for 0.8.0 and 0.8.1.

## Development

[Build and test](docs/development.md) · [CI and releases](docs/launcher-ci.md) · [UI audit](docs/native-ui-audit.md) · [Release notes](RELEASE.md)

[Screenshot provenance](docs/screenshots/README.md). Bundled dependencies include their license notices and corresponding sources where required.
