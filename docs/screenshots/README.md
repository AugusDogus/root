# Screenshots

Captured December 14, 2026 on Linux. The game screens show Root 2.1.5 with
the 0.8.3 AppImage running through Proton on a private virtual display.
The board uses a disposable copy of a six-player test match.

| File | Capture |
| --- | --- |
| [board.png](board.png) | Mountain map with two Vagabonds, 1920 × 1080. |
| [launcher.png](launcher.png) | Packaged 0.8.4 AppImage, 800 × 540. The setup prompt uses the Six Player illustration, Steam's cached Root logo and the installed game fonts. The test opens the prompt without restarting Steam. |
| [setup.png](setup.png) | Six seats after applying a suggested lineup with five AI players, 1280 × 720. |
| [settings.png](settings.png) | Game Settings for a private table, 1280 × 720. |
| [lineup.png](lineup.png) | Suggested factions with the third seat locked, 1280 × 720. |

Root's artwork and interface belong to their respective rights holders.

## Refresh the screenshots

Build the [player packages](../development.md#building-the-launcher) and prepare
the [studio's paired Vagabonds fixture](../../tools/playtest/README.md#run-a-journey).
From the repository root, run each check separately with Steam signed in and
Root closed. Adjust the Steam paths if needed.

```sh
python3 scripts/safe-test.py bash -c 'python3 scripts/test-launcher-ui.py --appimage "dist/RootSixPlayer-$(python3 scripts/launcher_release.py)-x86_64.AppImage" --steam "$HOME/.local/share/Steam" --game "$HOME/.local/share/Steam/steamapps/common/Root"'
python3 scripts/safe-test.py python3 scripts/playtest.py screenshots
```

Each command prints its private run directory. Check `root-art-steam-default.png`
from the first run and the four named game screens from the second. Check the
version, window edges, text, and any visible player data. Use only reviewed
test images. Strip image metadata, save the prompt as `launcher.png`, and
keep the game filenames. Update the date, version and [README](../../README.md)
descriptions. Keep logs, saves and the rest of each run private.
