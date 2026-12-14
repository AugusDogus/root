# Native playtest studio

The local studio runs the actual Windows client on the private Proton lab. A single session keeps the client open across inputs, screenshots and profiles. It never needs desktop access or a change to an agent's settings.

## Prepare

Use the [Linux development setup](../../docs/development.md) and a prepared `.lab/native-session-probe`. Install Xvfb, xauth, xdotool, ImageMagick with `import`, Python with Pillow, .NET 10 and Bun. Run from the repository root. Build the plugin again after C# edits and refresh the embedded lab client before graphical checks.

```sh
python3 scripts/safe-test.py bash -c 'bash scripts/build-probe.sh && python3 scripts/package-launcher.py --lab-client'
python3 scripts/safe-test.py bash -c 'cd tools/playtest && bun install --frozen-lockfile --ignore-scripts'
python3 scripts/safe-test.py bash -c 'DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1 .lab/sdk/dotnet run --project tools/steam-protocol-tests -p:UseSharedCompilation=false && cd tools/playtest && bun run check'
python3 scripts/safe-test.py bash -c 'python3 scripts/test-native-window.py && python3 scripts/test-studio.py'
```

The fast package reuses the release payload checks and refreshes only the isolated Linux lab client. The packaged AppImage remains the default outside the studio. The Tear test sends 400 generated tables to the real C# planner, checking the initial pick and the shuffle against an independent exhaustive search. It uses fixture faction rules. Retain the failing seed and minimized input for a regression case.

## Run a journey

```sh
python3 scripts/safe-test.py bash -c 'cd tools/playtest && bun run smoke'
python3 scripts/safe-test.py bash -c 'cd tools/playtest && bun run smoke --board'
python3 scripts/safe-test.py bash -c 'cd tools/playtest && bun run smoke --history --disconnect'
python3 scripts/safe-test.py env ROOT_TEST_LAB_CLIENT=1 python3 scripts/playtest.py setup
python3 scripts/safe-test.py env ROOT_TEST_LAB_CLIENT=1 python3 scripts/test-window-maximize.py
python3 scripts/safe-test.py env ROOT_TEST_LAB_CLIENT=1 python3 scripts/playtest.py controller --fixture .lab/ui-fixtures/paired-vagabonds.json
python3 scripts/safe-test.py env ROOT_TEST_LAB_CLIENT=1 python3 scripts/playtest.py profile --fixture .lab/ui-fixtures/paired-vagabonds.json
```

The first three journeys exchange real JSON-RPC messages over stdio. The first checks four humans, two AI, a narrow window, Fill, Keep, Shuffle, Cancel and profiling. The second starts a fresh private table through the waiting room with five AI opponents. The third loads a disposable untimed copy of `.lab/ui-fixtures/paired-vagabonds.json` and closes stdin while the client is open. To create that optional fixture, pass a six-seat native paired Vagabond configuration to `scripts/test-native-configuration.py` with `--export-checkpoint .lab/ui-fixtures/paired-vagabonds.json` under the test wrapper.

The maximize test also needs `python-xlib`. It sends the size and maximize flags together on the private Xvfb display to reproduce clipping seen on COSMIC. It compares Unity’s render size with the actual window before accepting Root’s display prompt, checks the three bottom buttons and repeats after restore. Before enabling the fix for another Wine major version, check `WM_WINE_WINDOW_STATE_CHANGED` in Wine’s `include/ntuser.h` and its handler in `dlls/win32u/message.c`.

The controller journey supplies simulated Steam launch arguments to the isolated launcher, then feeds individual button edges from an unattached InControl device into Six Player. It also sends real keyboard and pointer events on the private Xvfb display. Check the focus outline, the overlay fallback, the last lineup row, a return from a confirmation and the transition back to the board. The launcher must stay alive until the client quits. This test does not attach a physical pad, contact a friend or open Steam on the desktop.

Review the PNGs in the run directory printed by the wrapper. Each studio PNG has a JSON record of the screen, frame, detected controls and layout findings. Check actual pixels for fading controls, overlap, hover cards, contrast, word wrapping and partially drawn transitions. A clean list of findings covers only measured invariants. Screenshots, logs and new board saves can contain private information. Keep them in the ignored lab directory.

## Interactive use

For an MCP stdio client, run `bun tools/playtest/studio.ts` from the repository root. The server starts the bounded service when an agent opens a lab. Allow several minutes for a cold start. Only one job can own the lab. End with `close_lab`. Closing stdin, losing the controller or four minutes of idle time also releases the session. The worker stops accepting requests after 30 minutes.

| Tool | Input and result |
| --- | --- |
| `open_lab` | Choose `scene` from `home`, `setup`, `lineup`, `board` or `history`. Only setup and lineup accept `humans` from 1 to 6. |
| `inspect_lab` | Get a new local screenshot path and currently reachable controls. |
| `press_control` | Send a control's exact `name` from the last result. A new raycast must still find that control. |
| `resize_lab` | Use `size` of `1024x768`, `1280x720`, `1280x800`, `1920x810` or `1920x1080`. |
| `profile_lab` | Sample at least 24 rendered frames. Inspect the named sections in `profile`. |
| `close_lab` | Wait for the isolated launcher descendants and game to exit. |

The Effect server validates tool data and serializes requests. A one-client Unix socket in a private directory connects it to the Python worker. The worker rechecks the service, test mode, prefix, Xvfb display and button geometry. The controller has no tool for arbitrary input, file paths, console commands, contact selection, invitations, sending chat, browsing arbitrary saves or installing updates.

## Profiling

```sh
python3 scripts/safe-test.py bash -c 'cd tools/playtest && bun run profile'
```

Strobe measures a cold setup journey, including startup, actions, screenshots and shutdown. The measured worker and descendants share one of the service's available CPUs to stay within its quota. The benchmark keeps the machine's power settings and reserves no CPUs. The two custom setup metrics report the session callback median and 95th percentile in microseconds. The per-screen JSON reports milliseconds and managed allocations. A single cold check is a smoke test. For comparisons, repeat the same scene, fixture, build mode, resolution and CPU policy and inspect load warnings. Software rendering makes these timings unsuitable for predicting desktop frame rates.
