# Root Six Player 0.8.0 local playtest

December 13, 2026. Root 2.1.5, Steam build 22238765. These are local results on Linux with Proton. The release files remain local.

## Packaged build

The Linux AppImage prepared a fresh pair of game copies and generated both sets of bindings offline in 174 seconds. The rules host ran directly from that installation. Seat six sent a chat message and seat one placed the keep. After the host closed, another preparation took 0.2 seconds, left the save byte-for-byte intact and reused both sets of bindings.

After reopening, the host rejected the previous six seat credentials. Each new connection received the same game, roster, chat, private snapshot and pending decision. The test checked hidden hands, the public Riverfolk hand and the shared deck, then placed a sawmill and verified that the save changed.

| Check | Evidence directory under `.lab/test-runs/` |
| --- | --- |
| Both package formats, checksums, Linux license export and 20 launcher captures | `20261213T185400Z-f895794c` |
| AppImage replacement and restart, Windows Go tests, install, license export and uninstall under Proton | `20261213T185500Z-9b43c669` |
| Fresh installation, packaged host, second launch, recovery and next move | `20261213T190053Z-4405119f` |
| Chat, turn clocks and 143 six-seat authority checks | `20261213T185912Z-683ce5e8` |
| 90 Python unit tests, runner isolation, .NET protocol suite, TypeScript checks, 400 generated lineup cases and 670 native selection cases | `20261213T190423Z-05c6c285` |
| Full native match with 39 Undo checks, 11 private snapshot checks, battles and all three Riverfolk service purchase types. All six seats agreed on the results at decision 1,047. | `20261213T190850Z-0e14c3a5` |
| Simulated victory on the exact decision limit, then native movement cancellation, lobby seat release, saved options, resignation and legacy spectator recovery | `20261213T191127Z-13ecac90` |

The launcher checks covered 480 × 300, 800 × 500, 1200 × 750, 600 × 680 and 1280 × 640 with and without the local game artwork. The capture test now waits for both sign edges, paper margins and stable text. Checking only the X11 window size once accepted an old, clipped frame. Review the PNGs for legibility and spacing as well.

The clock check simulated one hour of skew. A restart and a second restart preserved the original deadline. Completing the pending choice left 24 of 30 seconds, matching the elapsed time. An expired saved clock handed control to AI. Neither tested opening produced simultaneous choices, so simultaneous countdown recovery remains unverified.

One earlier Undo run (`20261213T190459Z-8cbc134b`) reached its 1,500-decision cap without observing a winner. All 1,500 choices were accepted. The final 250 involved all six seats and 41 distinct prompts. The longer-budget run diverged at decision index 421 despite using the same seed. Treat each run as separate evidence. The first game's outcome is unknown. The driver now polls once after the last permitted move so it can recognize a win on that move. If still unfinished, it records public scores and pending seat numbers and fails the test.

## Native client and match journeys during development

These runs used successive development builds. The UI tests sent input only to a private game window. Guest invitations used a simulated directory. The local Steam transport check used one signed-in account.

| Journey | What the test exercised | Run on December 13 (UTC) |
| --- | --- | --- |
| Home, Join and Resume | Five sizes from 1024 × 768 to 1920 × 1080, including 1920 × 810. Broken and incompatible saves preserved the current page. | `074358Z-9a964aac`, `075335Z-df009747` |
| Setup | One through six human seats, remaining seats AI, settings, seat six and host pickers. Keep, shuffle, cancel and apply through the lobby. | `084240Z-7fe7e3d4`, `090228Z-ee7d8066` |
| Invitations | Failure, retry, pagination, duplicate display names, cancellation and reassignment. Five logical Steam guests on loopback. | `082459Z-2476b1ac`, `075831Z-c48ffcb6` |
| Board | All six faction sheets, public quick replies, mute and unmute, backing out without sending. History scroll, card detail, dismissal and switching panels above the hand. | `092021Z-8f61c369`, `094322Z-4bac7380`, `102820Z-d5895d78` |
| Session | Return to Home, resume in the same client, final standings and return to the final board. | `100225Z-a236984e`, `092616Z-6d303e6b` |
| Gameplay | Cancel movement without displacing pieces or changing scores, then retry. Recruit, Organize and undo Organize. | `105301Z-30256f53`, `184342Z-f5551f6d` |
| Recovery | Stop the host at decision 250. All six private views and pending choices matched after restart. Seat six won at decision 807. Reopen the completed game. | `110315Z-0bdc63b4`, `183504Z-1fb24949` |
| Draft and saves | Recover after the first draft pick with five seats unassigned. Continue through 120 decisions. Reopen a completed version 1 save. | `184557Z-3ab37cf2` |
| Private choices | Continue a saved discard. Only the exploring seat saw the two concealed ruin items. | `110151Z-fb1faec0`, `110218Z-aa5e7605` |

## Performance observations

- An idle response fell from 1,989 to 613 bytes when the client acknowledged the public table. It still included the seat's private offer. Reconnecting forced a full table refresh.
- On the same saved match, the client callback allocated 15,960 and then 1,928 bytes per call across 25 calls in each profile (`095045Z-e2be2f7c`, `105526Z-83f22dd6`). The software renderer was slower in the second run. These samples do not establish a desktop frame rate improvement.
- With 800 × 500 output and synthetic Steam-sized input images, the Go indicator benchmark went from 65.3 ms and 40,381,376 bytes per tick to 6.8 microseconds and zero allocations (`110020Z-7fd25c27`, `185500Z-9b43c669`). This measures repaint work, excluding window presentation.

## Repeat the checks

Follow the [build instructions](development.md) first. Run one bounded job at a time. The fresh test uses a temporary directory and removes its own game copies. The full match runs six logical seats. The [playtest studio](../tools/playtest/README.md) covers the graphical client, measured input and profiling.

```sh
python3 scripts/safe-test.py python3 scripts/test-native-launcher.py --fresh
python3 scripts/safe-test.py python3 scripts/test-selections.py
python3 scripts/safe-test.py python3 scripts/test-loopback.py
python3 scripts/safe-test.py python3 scripts/test-gameplay.py --restart-at 250
python3 scripts/safe-test.py python3 scripts/test-gameplay.py --exercise-undo --steps 3000
python3 scripts/safe-test.py python3 scripts/playtest.py setup
python3 scripts/safe-test.py python3 scripts/playtest.py lineup
```

Use `report.json`, `stages.json` where available, and `output.log` inside each run. Keep the run directories private. A checkpoint contains all hands, and screenshots can contain chat or player names.

## Remaining checks

Steam was closed after the machine restarted. The last graphical game launch reported `NoSteamClient`. The final packaged launcher and rules host ran successfully, but the graphical board journeys predate the final packaging and name fallback changes. Repeat them with Steam running. Separate-account invitation delivery and reconnects, native Windows display scaling and installer handoff, and six simultaneous graphical clients remain unverified for this build.
