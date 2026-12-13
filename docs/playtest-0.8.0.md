# Root Six Player 0.8.0 local playtest

December 13, 2026. Root 2.1.5, Steam build 22238765. These are local results on Linux with Proton. The hashes below identify the local builds. To verify a download, use `SHA256SUMS` from the [GitHub release](https://github.com/AugusDogus/root/releases/tag/v0.8.0).

## Packaged build

The December 13 rebuild includes the faction sheet and spectator fixes. Both packages contain the same plugin. The original chat and host authority checks preceded these changes. The 739-decision match and both two-spectator matches ran with the final plugin.

| File | SHA-256 |
| --- | --- |
| `RootSixPlayer-0.8.0-x86_64.AppImage` | `ea4ad6f2cdcc13ef9076bd6be876e2ed29aa1b0846db5cfcc3866da42ccb6775` |
| `RootSixPlayer-0.8.0-Setup.exe` | `35bff55cde125f91b04ca14ae3488ad1041c69ee0291f757fd29954168d9174c` |
| `EngineProbe.dll` | `33f2ecaf00736f6ecf4339c830058f5db720ce0c838f1ee331e5500c1b9d1be2` |

The rebuilt Linux AppImage prepared a fresh pair of game copies and generated both sets of bindings offline in 115 seconds. The rules host ran directly from that installation. Seat six sent a chat message and seat one placed the keep. After the host closed, another preparation took 0.17 seconds, left the save byte-for-byte intact and reused both sets of bindings.

After reopening, the host rejected the previous six seat credentials. Each new connection received the same game, roster, chat, private snapshot and pending decision. The test checked hidden hands, the public Riverfolk hand and the shared deck, then placed a sawmill and verified that the save changed.

| Check | Evidence directory under `.lab/test-runs/` |
| --- | --- |
| Both package formats, checksums, Linux license export and 20 launcher captures | `20261213T202122Z-37571b20` |
| Windows Go tests, per-user install, license export and uninstall with an unrelated file preserved under Proton | `20261213T203006Z-4468f7ab` |
| Fresh installation, packaged host, second launch, recovery and next move | `20261213T203039Z-eeb25e3c` |
| Chat, turn clocks and 143 six-seat authority checks | `20261213T185912Z-683ce5e8` |
| 92 Python unit tests, runner isolation, .NET protocol suite, TypeScript checks, Go tests with packaged AppImage replacement, 400 generated lineup cases and 670 native selection cases | `20261213T204803Z-f2b7758c` |
| Full native match with 38 Undo checks, eight private snapshot checks, battles and all three Riverfolk service purchase types. Seat six won and all seats agreed on the results at decision 739. | `20261213T204132Z-aeb9af97` |
| Two players resigned and watched the game through victory. All six seats received the standings live and on rejoin. | `20261213T204421Z-d8f7658d` |
| Host crash at decision five. All six private views and pending choices matched after restart. Old credentials failed. Seat two canceled a move with no change to pieces or scores and successfully retried it. | `20261213T204720Z-e5c0b1fe` |
| Simulated victory on the exact decision limit, then native movement cancellation, lobby seat release, saved options, resignation and legacy spectator recovery | `20261213T191127Z-13ecac90` |

The launcher checks covered 480 × 300, 800 × 500, 1200 × 750, 600 × 680 and 1280 × 640 with and without the local game artwork. The capture test now waits for both sign edges, paper margins and stable text. Checking only the X11 window size once accepted an old, clipped frame. Review the PNGs for legibility and spacing as well.

The final clock check (`20261213T203850Z-b4d1bbed`) simulated one hour of skew. Two restarts preserved the original deadline. Completing the pending choice left 24 of 30 seconds, within one second of the elapsed-time estimate of 23. An expired saved clock handed control to AI. The host rejected all 11 malformed or incompatible cases. Neither tested opening produced simultaneous choices, so simultaneous countdown recovery remains unverified.

One earlier Undo run (`20261213T190459Z-8cbc134b`) reached its 1,500-decision cap without observing a winner. All 1,500 choices were accepted. The final 250 involved all six seats and 41 distinct prompts. The next run (`20261213T190850Z-0e14c3a5`) diverged at decision index 421 despite using the same seed and ended in victory after 1,047 decisions. Treat each run as separate evidence. The first game's outcome is unknown. The driver now polls once after the last permitted move so it can recognize a win on that move. If still unfinished, it records public scores and pending seat numbers and fails the test.

## Steam and graphical verification

Steam was unavailable after a restart. Once signed in, the packaged AppImage opened a copied match with both Vagabonds. All six table rows led to the right player, including the host. Seat order differed from the order shown on the board. Checking those captures exposed an arrow over the Martial Law panel, an Eyrie portrait over the rules, and a quest preview obscuring the Ronin during capture (`20261213T191524Z-b01dc859`).

The corrected lab run (`20261213T193000Z-ac549095`) checked both directions of the page wrap with mouse clicks at 1024 × 768. The arrow targets measured 47.6 pixels across. At 1280 × 800 the Eyrie portrait ended 29 pixels before the rules text, and the Alliance arrow cleared the Martial Law text. The harness now waits for hover cards to close before judging a sheet.

The AppImage with the sheet changes repeated the six account checks, both navigation clicks and the 201-event history journey in the same client (`20261213T193737Z-24d25ba4`). The newest event fit the panel. Scrolling exposed older events, hovering showed the Cobbler card and moving away dismissed it. Switching to chat closed history and switching back closed chat. Clicking the magnifier focused the board on the clearing.

The guest in seat two rejoined with a legacy seat-six name while muted (`20261213T195219Z-a70bea67`). The local filter hid both guest messages and let the next host message through. Unmuting restored the original sender and showed the later one as Player 2 in chat, the table and Banter. The long name fit beside the timestamp. One Marquise reply arrived and backing out sent nothing. All ten menu captures passed the layout checks.

The packaged lobby used two human seats, including a simulated guest, and four AI seats (`20261213T194533Z-b29f1d1d`). It checked host-only start, leaving and rejoining, and sending chat with the mouse in the lobby and on the board. The rendered clock advanced in the final minute. The host returned to the menu and reopened the same save without restarting Root. The fixture sent no invitations and opened no official lobby socket.

The Steam test used the final plugin in both isolated game copies (`20261213T203300Z-af00c9ae`). A single signed-in account opened a SteamNetworkingSockets connection to itself as seat six. The test deliberately closed the transport and observed reconnection. The native Riverfolk control placed one warrior and the host accepted exactly one move. No friends were contacted.

## Watching after a timeout or resignation

The first lobby check stopped after loading the board. Extending it exposed a frozen keep prompt. Seat two had the next turn, but seat one still saw the same choice after another 90 seconds (`20261213T200204Z-4cff865d`). A timed replay on a disposable copy received only the timeout notification (`20261213T201036Z-29a1a777`). A separate resignation test received no live updates after reopening a version 1 save (`20261213T201100Z-0ec6398e`).

Root prepares a separate view for each player, then skips delivery to AI controllers. The mod now delivers the former player's own filtered board updates and suppresses playable choices. The timed replay received the clock dismissal, 22 piece movements and the next clock (`20261213T201828Z-7cc9950a`). Its rejoin snapshot contained the board and clock. Only the guest received a decision.

The final AppImage repeated the entire five-minute lobby journey (`20261213T202218Z-b736f47f`). It showed the clock with 55 seconds left, returned home and reopened the same match. After expiry, only the second seat's clock was active. The old keep prompt disappeared. Opening **Match** showed **Watching the table** and **AI took over**, with no **Resign** button. Returning to the board showed the newly placed pieces. The guest's turn still had 239 seconds left.

For voluntary resignation (`20261213T204527Z-24218274`), the host rejected a move from the resigned seat. After reopening a version 1 checkpoint, all six private views passed the hand and deck checks. The spectator received 3,377 updates including 72 piece movements, received no playable decisions and sent a chat message that reached another seat.

Two spectators followed a full match through 293 human decisions (`20261213T203957Z-3833ac76`). In the repeatable regression (`20261213T204421Z-d8f7658d`), seat two resigned after 40 decisions and seat one after 100. Their streams contained 348 and 257 piece movements respectively, with no playable choices. The AI-controlled Eyrie won with 31 points after 267 human decisions. All six seats received the same standings once during play and again when rejoining. Three checks of the six private snapshots verified hidden hands, the public Riverfolk hand and the shared deck.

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
python3 scripts/safe-test.py python3 scripts/test-session-features.py
python3 scripts/safe-test.py python3 scripts/test-gameplay.py --restart-at 5 --cancel-movement
python3 scripts/safe-test.py python3 scripts/test-gameplay.py --restart-at 250
python3 scripts/safe-test.py python3 scripts/test-gameplay.py --exercise-undo --steps 3000
python3 scripts/safe-test.py python3 scripts/test-gameplay.py --exercise-spectators --steps 3000
python3 scripts/safe-test.py python3 scripts/playtest.py setup
python3 scripts/safe-test.py python3 scripts/playtest.py lineup
```

With Steam running and the paired Vagabond checkpoint described in the [studio guide](../tools/playtest/README.md), use the packaged launcher for these graphical checks. The chat case needs a human Marquise or Eyrie in seat two. All test messages stay in the lab.

```sh
python3 scripts/safe-test.py env -u ROOT_TEST_LAB_CLIENT python3 scripts/test-native-ui.py --table --history --fixture .lab/ui-fixtures/paired-vagabonds.json
python3 scripts/safe-test.py env -u ROOT_TEST_LAB_CLIENT python3 scripts/playtest.py talk --fixture .lab/ui-fixtures/paired-vagabonds.json
python3 scripts/safe-test.py env -u ROOT_TEST_LAB_CLIENT python3 scripts/test-online-lobby.py
python3 scripts/safe-test.py python3 scripts/test-steamworks-game.py
```

Use `report.json`, `stages.json` where available, and `output.log` inside each run. Keep the run directories private. A checkpoint contains all hands, and screenshots can contain chat or player names.

## Remaining checks

Separate-account invitation delivery and reconnects, native Windows display scaling and installer handoff, and six simultaneous graphical clients remain unverified for this build.
