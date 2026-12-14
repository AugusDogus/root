# Pre-1.0 local playtest

These checks cover the changes in 0.8.2 through 0.8.4. Earlier development packages still used the 0.8.1 version number. They used Root 2.1.5, Steam build 22238765, on Linux with isolated Proton prefixes. Each run ID refers to a private directory under `.lab/test-runs/`. Saves, screenshots and network traces can contain player data. Keep them local.

## Expansion games

### Packaged host

All 20 seeded tables passed in `20261214T011115Z-9d025795`. Six scripted seats polled concurrently. Each table played 120 decisions, including a saved host restart at decision 60. Each restart verified all six private views, pending choices, settings and seat identities, and rejected all previous credentials. The 2,400 decisions covered 158 distinct prompts. Every seat made at least eight decisions in each game.

The lineups included all ten playable factions, six paired Vagabond tables, all nine Vagabond characters, all 13 hirelings, all six landmarks, all four maps, both decks and both setup modes. The sweep measures which options appeared in the setup. Interactions between abilities vary during play.

The earlier sweep `20261214T003426Z-7a9e954f` failed to start seeds 104 and 108. The generator had the wrong hireling exclusions for the Duchy, Hundreds and Keepers. It now follows Root's faction catalog. Both cases passed the native validator and the restart checks above.

Run `20261214T013148Z-e032a915` played six more games through victory, with the same concurrent polls and no autosaves. Across 13,538 accepted decisions the driver saw 218 distinct prompts and checked all six private views 139 times. The native logs included 58 battles. All six players received identical standings in each game, both live and after rejoining. No simultaneous human decisions appeared in these games or the opening sweep.

| Seed | Map | Decisions | Distinct prompts | Six-seat privacy checks | Winners reported by Root |
| --- | --- | ---: | ---: | ---: | --- |
| 106 | Mountain | 1,143 | 128 | 12 | Riverfolk Company, 31 VP |
| 113 | Lake | 3,633 | 99 | 37 | Marquise de Cat, 30 VP, and both Vagabonds |
| 119 | Lake | 2,947 | 106 | 30 | Lord of the Hundreds, Dominance at 10 VP |
| 103 | Winter | 936 | 80 | 10 | Riverfolk Company, 30 VP |
| 110 | Autumn | 3,807 | 142 | 39 | Corvid Conspiracy, Dominance at 17 VP |
| 116 | Mountain | 1,072 | 94 | 11 | Riverfolk Company, 37 VP |

### AI and Clockwork

All eight packaged tables in `20261214T030628Z-eabb55ba` passed a host restart. They covered 851 scripted decisions and 102 distinct prompts, excluding the computer players' own actions. The host restored each human seat's view and pending decision, kept the AI factions and difficulties, rejected obsolete credentials and refused human joins to computer seats.

Four games reached game over. The Marauder table took 72 scripted decisions, the solo game against five AI opponents took 78, the host playing the second Vagabond against five AI opponents took 47, and two scripted players against four Clockwork factions took 174. The other four tables each passed 120 decisions, including one with two scripted players, two ordinary AI opponents and two Clockwork factions. These tests check control and recovery. The six scripted games above also compare every final result.

### Earlier full games

The native host ran all six factions. Scripted players made legal choices through separate authenticated connections. Every 100 decisions the harness checked private information for all six seats. It compared the live standings and every winner with fresh snapshots after rejoining.

| Seed | Map | Decisions | Distinct prompts | Six-seat privacy checks | Winner |
| --- | --- | ---: | ---: | ---: | --- |
| 106 | Mountain | 1,181 | 130 | 12 | Riverfolk Company, 31 VP |
| 113 | Lake | 1,078 | 80 | 11 | Woodland Alliance, 30 VP |
| 119 | Lake | 1,587 | 99 | 16 | Lord of the Hundreds, Dominance at 11 VP |

Run `20261214T000434Z-8d3d3bb6` included a paired Vagabond table in seed 113. All standings matched. These continuous games ran before concurrent polling and the correction to the faction and hireling exclusions. They skipped autosaves. An earlier run of 106 exposed a Protector choice with only a target prompt. A subsequent replay exposed a required hireling action with no available destination. The host now tolerates a missing selection prompt. The test player acknowledges the required source with an empty optional target, including when Undo is offered. The named `protector` case preserves the original table independently of the generator.

Run `20261214T010905Z-a9bb1978` replayed a copy of the checkpoint where the old driver stopped in `20261213T235426Z-8ab531c3`. The packaged host accepted the required selection and 119 more decisions across all six seats, including another save and restart. The original checkpoint stayed untouched.

## Host and performance

With the earlier host, a single partial request held up six other polls for over two seconds (`20261214T001344Z-588114be`). With nonblocking reads and writes they finished in 14 ms in `20261214T001409Z-9cc45dd7`. All 157 native checks passed, including resuming the partial request, the receive deadline, a disconnected sender and the 64 KiB boundary. A separate .NET test paused a 4 MiB reply while another client read its own response, then verified the complete original reply without repeating the request.

The same run measured 15 writes of a 4,879,724-byte checkpoint under .NET 10. Median serialization time dropped from 26.05 ms with a second JSON document to 6.87 ms with validated native JSON. Managed allocation per write changed from 456 to 376 bytes with warm pools. The benchmark writes to a null stream and excludes Unity state capture, disk writes and file replacement.

### Native frame samples

Runs `20261213T235455Z-caa52236` and `20261214T005854Z-637073d3` sampled 25 session callbacks per screen at 1280 × 800. The board used a copy of the same paired Vagabond save. Times include the private lab's readiness instrumentation. Allocations are managed bytes on the callback thread.

| Screen | Earlier median, ms | Packaged median, ms | Earlier bytes per call | Packaged bytes per call |
| --- | ---: | ---: | ---: | ---: |
| Home | 0.200 | 0.234 | 3,224 | 3,224 |
| Setup | 0.236 | 0.273 | 2,692 | 2,715 |
| Board | 0.477 | 0.519 | 6,073 | 3,481 |
| Match | 0.509 | 0.576 | 6,435 | 3,843 |

On the board and in Match the idle Steam callback went from 2,144 bytes per call to zero. Chat went from 488 to 40 bytes. Session medians increased slightly. The software-rendered board took 720 ms between frames in the packaged run, compared with 693 ms before. Both runs had occasional callback spikes around 50 ms. These short CPU-limited samples show lower allocation on the board. They do not establish a frame-rate improvement on a gaming PC.

## Multiplayer and recovery

The native selection suite passed 673 cases in `20261214T001916Z-cddb4f2a`. After a save and restart, all six private snapshots and pending decisions matched and the next placement succeeded. A separate resigned player kept watching after legacy save recovery, received 3,266 updates including 81 movements, and could chat. The lobby rejected duplicate factions, missing players and guest start requests.

Run `20261214T030558Z-d5f73ae8` passed 165 checks against the native host. Dropping just the newline of a legal keep placement left the original turn and choice playable after reconnecting. With one request stalled, a second connection completed the placement. Finishing the stalled request returned `NoSuchSelection`, and the next prompt was still the sawmill. In a separate test, all six polls finished in 29 ms while a partial request remained open.

Run `20261214T001916Z-cddb4f2a` connected five guests through SteamNetworkingSockets to the local Steam account. A simulated authority accepted ten moves per guest. It dropped ten acknowledgments, cut ten off mid-message and delayed another ten. The clients recovered 20 snapshots. The authority saw each of the 50 moves exactly once. The host refused to reassign a disconnected seat with an unfinished move. The actual overlay was disabled. The converted Steam callback handled simulated activation. The .NET suite separately exercised 500 deterministic disconnect and delayed-reply schedules.

### Spectators and host crashes

In `20261214T025615Z-b265cb90`, seats two and one resigned after 40 and 100 decisions. Both watched the rest of the match without receiving playable choices. Seat two received 8,569 updates including 224 piece movements. Seat one received 5,171 updates including 135 movements. After 197 scripted decisions the AI-controlled Eyrie won at 32 VP. All six seats received matching results during play and when rejoining.

Run `20261214T025750Z-fa94c5f5` forcibly stopped the isolated rules host after 250 decisions with autosaving enabled. On restart, the game, roster, private views and pending decisions matched at all six seats. The old invitations failed. The Riverfolk Company won with 34 VP after 503 decisions. The game passed six periodic privacy checks, then recovered again after a second forced exit at victory.

In `20261214T030536Z-42fed8a2` a separate host opened a copy of the finished checkpoint. All six snapshots and standings matched the pre-crash results. Hand visibility was correct and the 5,798,060-byte save was unchanged.

### Six graphical seats

Run `20261214T003247Z-f33269ac` stopped before launching a second graphical client. The projected memory use exceeded the service limit. Run `20261214T010221Z-4c052c87` used the same private host throughout and opened the six 1280 × 800 clients **one at a time**. The first client placed the keep through Root's own control. Later clients joined that game and watched further scripted placements. Each client reached the correct local account with six players, consumed its new events, caught up to the host cursor and drained the native message queue. Each group checked six private views and saved a board capture. All six captures showed a rendered map. Peak service memory was 6.01 GiB. These clients used local sockets.

### Stale pieces after a lost move reply

Run `20261214T002659Z-acb4ce78` exposed a gap in the original test. After a host restart and a truncated reply, the Riverfolk guest had the right turn counter and the host had exactly two warriors in the clearing. The actual board still showed one. Root initializes a board from a snapshot, but an existing board needs its missed movement messages. The transport and host checks reproduced this in `20261214T003830Z-7845a1b1` and passed after the fix in `20261214T003850Z-8bb219d3`.

Rejoining clients now request their own events since the last received cursor. When those events are unavailable the client reopens the local playmat with the current snapshot. The first reload raced the menu scene and stalled in `20261214T003925Z-10aaf2cf`. After waiting for Root's landing scene, `20261214T004554Z-e60ae56b` recovered with one board reload and one visible warrior. The test now reads the rendered stack counts and requires the native selection control to be ready for the next placement.

The packaged game passed the original two-warrior case in `20261214T005213Z-97f4f685`. The guest reconnected three times across both sessions. The host restored all six seats and rejected all six stale credentials. After the second placement the test cut the acknowledgment. The client caught up without reopening the board or submitting again. Both the visible counter in the screenshots and the native stack label changed from one to two. The next selection was ready.

Run `20261214T015832Z-6912216c` repeated the fallback on the packaged game. The proxy omitted the cursor from the rejoin to force a snapshot after a lost reply. The board reopened exactly once. The host and guest agreed on a single warrior and the next choice was ready. In both cases the Steam sockets connected to the same account. The fault was injected between the Steam host and local rules process.

## Native controls and timers

The controller run `20261214T001453Z-eb530bd5` and packaged repeat `20261214T015351Z-59528a55` drove a simulated InControl device and real keyboard events on the private display. At 1024 × 768 the controller navigated Home, Join, the overlay fallback and Lineup, pinned the sixth seat and canceled without changing the setup. At 1280 × 720 it opened Match, reached all six faction rows and canceled resignation twice. Reopening the confirmation focused Cancel. Mouse takeover cleared focus. All six measured layouts passed visual and geometry checks.

The previous run `20261213T235805Z-e9d32c00` showed that Escape could dismiss Match and open Root’s Settings at the same time. The private menu now consumes that press and release. The next two presses opened and closed the native settings screen. The launcher took simulated Steam launch arguments, stayed alive with the board and closed with it. These controller tests did not request the live overlay or send invitations.

Run `20261214T014955Z-fcf0893b` used the packaged AppImage and a simulated friend directory. View opened the invitation list from the lobby. The controller moved from Cancel to Send, backed out and reopened the confirmation on Cancel. Mouse input then tested paging, duplicate names, a long name, a failed send, a successful resend and reassigning a reserved seat. The room could start only after the replacement joined and confirmed. The test captured 13 screens.

Run `20261214T020123Z-2ea292d9` loaded a paired Vagabond save through the AppImage. Each of six rows led to the correct faction sheet. The arrows wrapped in both directions at 1024 × 768. On the 1280 × 800 board the test scrolled the 201-event history, opened and dismissed a card preview, switched to chat and back, then zoomed to a board event. Visible rows stayed in order with no overlap or truncation. Colored text met the 4.5 to 1 contrast check against the paper. Opening either panel hid the other one.

Run `20261214T001916Z-cddb4f2a` covered the Fast and Slow clocks. Both normal and advanced openings had one pending decision. A separate fixture gave seats one, three and six independent copies of the native opening choice. Root created the shared countdown. After a save and reload, the fixture cleared seat three, saved again and shortened the remaining wait. Only seats one and six received native automatic responses, both on the host thread. Five inconsistent group configurations and eleven malformed timer or checkpoint cases were rejected. This exercises the real timer with constructed turns. It does not establish which factions produce simultaneous decisions in ordinary play.

## Local packages

These files carry the existing 0.8.1 version for local testing. Their hashes identify this rebuild only.

| File | SHA-256 |
| --- | --- |
| `RootSixPlayer-0.8.1-x86_64.AppImage` | `febd2299062e52b96b4e132d6c26354bbdf58481ce666b39186d81c275e4a5c9` |
| `RootSixPlayer-0.8.1-Setup.exe` | `c2428bb5fe7eec030493fc491c4c6049773ea6de402384c2810fd2b343617fb1` |
| `EngineProbe.dll` | `1b6d1048cd6043730bc39cd94dfc5fa5f4aacd7ab0dd07c4d18f9597b7e6fe5e` |

Run `20261214T004902Z-e2ebc240` verified both packages, the Go tests including AppImage replacement and a fresh AppImage setup. Offline preparation of two copies took 123 seconds. The host saved a keep placement and chat. On a second launch the launcher reused the bindings and preserved the save byte for byte. All six new credentials restored the correct private views. All six previous credentials failed. The next sawmill placement succeeded.

Run `20261214T005757Z-313fe5e2` passed the Windows Go tests under Proton, installed the per-user package, extracted the dependency notices and sources, then uninstalled it. An unrelated file in the same directory survived. Run `20261214T005832Z-89e04aed` checked the AppImage progress window at five sizes with installed and fallback artwork, including offline startup and long update text. The playtest studio passed its type check and 1,555 assertions.

Run `20261214T020931Z-9948b504` passed the packaging, window, studio, isolation, resource budget and diagnostics tests. The native lobby model, timers, chat and 162 loopback checks also passed. A computer restart interrupted the final Steam stress repeat. Its report still says `running`, but the service ended without a completion record. Only the earlier completed Steam run counts as a pass.

Final offline verification `20261214T032020Z-7eaee526` checked the installer and AppImage against `SHA256SUMS`. The compiled plugin, launcher payload, lab host and both copies prepared from the AppImage all matched the plugin hash above. Package integrity, Go and .NET tests, 96 Python tests, runner isolation, TypeScript and the 400 generated lineup cases passed. Steam remained closed after the reboot, so the five-guest stress repeat on the final plugin is still outstanding. The two packaged Steam board recovery cases above completed before the reboot.

### Steam Library setup

Run `20261214T035457Z-404e5652` rebuilt the local 0.8.1 packages with the separate Library entry and revised overlay help.

| File | SHA-256 |
| --- | --- |
| `RootSixPlayer-0.8.1-x86_64.AppImage` | `e591ebae1b012cbd8f8542fe6ccfbe6d39e0c8eb4123192580f9356ddaa670a7` |
| `RootSixPlayer-0.8.1-Setup.exe` | `0718e13d0fa597f183f0020d0e35e8d8f62c0453f02bf5407e268fd61cdbb08b` |
| `EngineProbe.dll` | `b97c7075ed9597be07c55fac5033f8535a8fb9d3be0a347930142d705c56a656` |

Run `20261214T035816Z-fb3d65ea` exercised the AppImage and the installed Windows EXE under Proton's Wine. Both used disposable Steam profiles and a stand-in client. Keyboard confirmation triggered a graceful shutdown request, a backup, a separate shortcut with overlay permission and the expected launch URL. Reopening with the client running and closed reused the entry. The generated options reached the launcher's build check and rejected the deliberately unsupported game fixture without another handoff. A separate read-only preview in `20261214T035225Z-9ff21640` accepted the local Steam file format and preserved the original file.

Run `20261214T035541Z-410059d7` verified both package checksums, prepared fresh copies from the AppImage in 125 seconds and started the real rules host. The second launch reused the bindings and preserved the save byte for byte. The resumed host restored six private views, rejected the old credentials and accepted the next placement.

Run `20261214T035850Z-9e4dcae5` passed the Windows Go suite, installer and uninstall checks under Proton. Run `20261214T035946Z-45bc08e7` checked the AppImage prompt with keyboard and pointer input, installed art and fallback art. Run `20261214T040026Z-dbbd3db5` passed the Linux Go suite including AppImage replacement, Go vet for both platforms, package and plugin checksums, 49 Python tests and runner isolation. These checks used no live Steam client.

### Live Linux Steam client

Run `20261214T040932Z-52c91a9c` launched through the installed Steam client and received two overlay activations. The first close was confirmed. The second close was inconclusive. The game also played audible sound during this test. Root had opened an ALSA playback device despite Unity's mute flag. The Linux launcher now disables both Wine audio drivers for muted launches. The bounded service hides sound devices and the default desktop audio sockets, checks access before starting a test and requests a muted game even when testing the normal shortcut.

The audio regressions failed in `20261214T042136Z-df0cb539` and passed in `20261214T042203Z-8dc01fcd`. Run `20261214T042232Z-0a773a92` verified the restrictions inside the service, a nested sandbox and Steam Linux Runtime 4. Run `20261214T042349Z-5231846a` rebuilt both packages, checked their hashes and repeated the shortcut tests with the stand-in clients. The plugin hash was unchanged.

| Rebuilt file | SHA-256 |
| --- | --- |
| `RootSixPlayer-0.8.1-x86_64.AppImage` | `61b260cab44195aee6da525bdaff8b809211a3113c08427e5432ef42d626b5fa` |
| `RootSixPlayer-0.8.1-Setup.exe` | `01c7a82d2595b56dce465dfd24f468727a479c331c93bf0b439527c0a4a473b6` |

Run `20261214T042609Z-77463d3f` tested the rebuilt AppImage with native Linux Steam, Proton, WineD3D and software rendering on a private Xvfb display. The installed client started closed. Steam used a copy-on-write view of its real user data. The installed Root directory was read-only and the launcher used disposable copies. The private display had its own runtime directory and no sound card.

- The launcher added **Root Six Player**, preserved the other entries byte for byte and made a matching backup. Steam launched the AppImage with `--steam-shortcut`. Root reached the menu in 60 seconds.
- **Join friends → Steam friends** and Escape produced two complete `GameOverlayActivated_t` pairs in order, true, false, true, false. After the first close the test brought Root to the front and verified the Join screen and keyboard focus. After the second close, Escape dismissed Join. Steam windows obscured part of the capture under Xvfb, so automatic foreground restoration and overlay readability on a composited desktop still need checking.
- After closing Root with Alt+F4, the test reopened the AppImage with Steam running. Steam launched the same shortcut again without a restart prompt. The menu returned in 25 seconds. **Quit game** closed Root and the launcher. Steam recorded both game processes being removed on each launch.
- Both game launches had the Wine audio drivers disabled. Root, Steam and the overlay had no open sound device handles or access to the desktop audio sockets. The game reported silent software output. Steam exited normally. The original shortcuts, launcher manifest, saves and installed Root executable retained their checksums.

No persistent shortcut was installed and no invitations were sent. Only the stand-in clients tested **Restart Steam and add** during first setup. The live test did not exercise the Match button, another account or native Windows.

Run `20261214T043208Z-b1a0e774` then passed the Linux Go suite, 39 Python tests and the shell runner isolation check. The rebuilt AppImage prepared fresh copies offline in 123 seconds. A second launch reused the bindings and preserved the save. The packaged host restored all six private views, rejected old credentials and accepted the sawmill placement. The temporary Steam test copies and backups were removed after verification.

### Steam Library artwork

Run `20261214T050904Z-c8e4cdb1` caught writes to the grid after a change of profile or artwork. Setup now checks the grid again before saving the shortcut and adds missing images only after the shortcut is in place. Run `20261214T050944Z-100734b9` passed the Linux Go suite, Go vet for both platforms and both package checksums. Its shortcut test stopped when the launcher detected desktop Steam alongside the stand-in client.

The test now uses Bubblewrap to isolate the client processes and network. Run `20261214T051232Z-ad68b934` passed with desktop Steam open. The AppImage and the Windows installation under Proton's Wine each placed five byte-identical images in the test profile and set the correct absolute sidebar icon path. Repeated launches reused the entry. The Windows Go suite, installer, package and uninstall checks passed. Run `20261214T051420Z-68cb2b25` verified keyboard and pointer choices, scaling and both themes in the setup window.

| Local build | SHA-256 |
| --- | --- |
| `RootSixPlayer-0.8.1-x86_64.AppImage` | `56a4784688bea536607fbd28edba1ed29dae8b7962d4177cddd2fbb8e9a2e20d` |
| `RootSixPlayer-0.8.1-Setup.exe` | `2d30954698853ad350b11d01c5900bfdaeceffdace24207411534026794b88b0` |

A separate installation used the launcher's setup code without launching a game. After a graceful restart, native Linux Steam signed in again. The five files matched the bundled artwork. Only the blank icon field changed in the existing shortcuts file. The original backup, installed game executable, preparation manifest and saves retained their checksums. The artwork was previewed at desktop and mobile widths and with a wide banner crop. The live Steam window and native Windows display still need visual confirmation.

### 0.8.2 release checks

Run `20261214T052145Z-816606b1` reproduced the startup flash with the previous AppImage. The launcher closed the progress window as soon as the game process started, before the main menu was available. Run `20261214T052232Z-22b6cc11` rebuilt the mod and both launchers. With a delayed stand-in game, the Linux AppImage and installed Windows launcher under Wine each cleared the previous readiness marker, kept the progress window visible, closed it on the new menu signal and stayed connected until the stand-in exited. The test also checked the Library artwork and backup, repeated launches, incompatible game detection and AppImage replacement. The launcher still stops waiting after 90 seconds without terminating a slow game.

Run `20261214T052357Z-443e6074` verified release metadata, local asset checksums, 98 Python tests, runner isolation, the .NET protocol suite and the playtest studio. Windows Go tests, installer and uninstall checks passed under Proton. Run `20261214T052457Z-4aa3a5f0` repeated the Steam stress test with the 0.8.2 plugin. Five guests on one Steam account completed 50 simulated moves with no duplicate submissions, recovered 20 snapshots and protected the seat with a pending move. No invitations were sent.

### 0.8.3 release checks

Run `20261214T060206Z-014504dd` reproduced the clipped setup screen on 0.8.2. When the simulated window manager sent the new size and both maximize flags together, Unity rendered 2000 × 1174 inside a 1920 × 948 window. Runs `20261214T060317Z-32d954d4` and `20261214T060741Z-cb238ca1` passed after the Wine 11 X11 fix.

Run `20261214T061947Z-3ba82b21` packaged both launchers, checked their hashes, tested AppImage replacement and exercised the launcher with installed and fallback artwork. Run `20261214T062232Z-deb9e335` launched the packaged 0.8.3 AppImage on a private Xvfb display. Unity matched the actual window at 1920 × 948, 1280 × 800 and 1920 × 948 again, before accepting each display prompt. Focus stayed on Root. Back, Reset and Create Game remained reachable and Back returned to the main menu. This test used the real Proton client with simulated desktop events.

Run `20261214T062358Z-70ee212c` opened Game Settings, locked a faction in Lineup, applied the six seats and resumed the paired Vagabonds checkpoint. All four layout checks passed. The [README game screenshots](screenshots/README.md) use these captures.

Run `20261214T062653Z-955cb5bb` passed 98 Python tests, runner isolation, the .NET protocol suite and the shortcut tests with disposable Steam clients on Linux and Windows under Proton. Both launchers kept progress visible until the menu signal and stayed connected until the stand-in game closed.

### 0.8.4 launcher artwork

The first two runs used development builds still labeled 0.8.3. Run `20261214T071318Z-4b4a9321` built both packages. The AppImage passed the [window checks](launcher-ci.md#startup-window) with installed and fallback fonts and logos. Both packages passed the disposable Steam shortcut tests. The Windows installer, license export and uninstall passed under Proton.

Run `20261214T071549Z-b185cd98` opened the Windows prompt and progress window under Proton's Wine on a private display. Both used the installed game fonts and Steam's cached logo. The default and keyboard-selected prompts matched the Linux captures pixel for pixel. The loading screens also matched outside the moving indicator. This check did not start Root or restart Steam.

Run `20261214T072820Z-24f53af3` built 0.8.4, verified both package checksums and passed AppImage replacement and window checks. The [README setup prompt](screenshots/launcher.png) comes from this AppImage. Run `20261214T073117Z-06c46085` passed Windows launcher tests, installation, license export and uninstall under Proton.

The first Windows shortcut test in `20261214T072820Z-24f53af3` selected direct play and timed out on the fixture's unsupported game build. The test now waits for the gold diamonds to move from **Play directly** to **Restart Steam and add** before pressing Enter. Both disposable Steam clients passed in `20261214T073229Z-de88956d`, including shortcut creation, artwork, backup, repeat launches and the handoff to the game. Run `20261214T073309Z-9472ebf6` passed 98 Python tests, runner isolation, Go vet for both platforms and the .NET protocol suite.

## Checks requiring other hardware or players

This lab had one signed-in Steam account, no native Windows machine and no physical controller available to the isolated display. The following checks still need volunteers. Use matching packages and a disposable game. Record the build, platform, seat, step and outcome. Keep invitation codes, account details, chat and hands private.

1. Install on native Windows and Linux. With the overlay enabled, choose **Restart Steam and add**. Verify that Steam opens **Root Six Player** and ordinary **Root** still opens unmodified. Open **Steam friends** from Join and Match. Close the overlay and check that focus returns to the correct screen. Test with Steam Input and a physical controller. Cancel an invitation with Send highlighted, reopen it and check that Cancel has focus. Move the mouse and confirm that the highlight clears.
2. Have a Linux host invite a Windows guest with a different Steam account. Reverse roles for a second game. Confirm that accepting an invitation opens the intended seat, that a reconnected guest keeps that seat and that a replaced invitation fails. Test over different networks.
3. Disconnect a guest during a placement. On rejoin, compare the public piece count and available action with the host. The move should either have happened once or still be available. Save, close the host, resume and invite the same guests again. Verify that the timer retained its deadline.
4. Play a six-person Windows and Linux table through victory. Have each person verify their own private hand after rejoining. Compare all six standings and winners, including any coalition or Dominance win.

## Repeat the checks

Use the [development setup](development.md) and the [native playtest studio](../tools/playtest/README.md). Run each command separately through the bounded runner from the repository root. The lab enforces an 8 GiB memory limit, reserves another 8 GiB for the desktop and uses muted private displays. Keep Steam signed in for the graphical and Steam transport checks. The crash test interrupts only the dedicated service's test host and writes disposable saves in the run directory.

```sh
python3 scripts/safe-test.py bash scripts/build-probe.sh
python3 scripts/safe-test.py python3 scripts/package-launcher.py
python3 scripts/safe-test.py python3 scripts/test-steam-shortcut.py
python3 scripts/safe-test.py bash -c 'cd dist && sha256sum --check SHA256SUMS'
python3 scripts/safe-test.py env GOMAXPROCS=2 go -C launcher-native test -p 1 ./...
python3 scripts/safe-test.py env DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1 .lab/sdk/dotnet run --project tools/steam-protocol-tests -p:UseSharedCompilation=false
python3 scripts/safe-test.py bash -c 'cd tools/playtest && bun run check'
python3 scripts/safe-test.py python3 scripts/test-gameplay-driver.py
python3 scripts/safe-test.py python3 scripts/test-ci-packaging.py
python3 scripts/safe-test.py python3 scripts/test-native-window.py
python3 scripts/safe-test.py python3 scripts/test-studio.py
python3 scripts/safe-test.py python3 scripts/test-runner-isolation.py
python3 scripts/safe-test.py python3 scripts/test-test-budget.py
python3 scripts/safe-test.py python3 scripts/test-test-diagnostics.py
python3 scripts/safe-test.py python3 scripts/test-loopback.py
python3 scripts/safe-test.py python3 scripts/test-native-communications.py
python3 scripts/safe-test.py python3 scripts/test-native-communications.py --chat
python3 scripts/safe-test.py python3 scripts/test-selections.py
python3 scripts/safe-test.py python3 scripts/test-recovery.py
python3 scripts/safe-test.py python3 scripts/test-gameplay.py --exercise-spectators --steps 3000
python3 scripts/safe-test.py python3 scripts/test-gameplay.py --restart-at 250 --steps 3000
python3 scripts/safe-test.py python3 scripts/test-session-features.py
python3 scripts/safe-test.py python3 scripts/test-six-clients.py --batch-size 1
python3 scripts/safe-test.py python3 scripts/test-online-authority.py --model
python3 scripts/safe-test.py python3 scripts/test-online-authority.py
python3 scripts/safe-test.py python3 scripts/test-online-lobby.py --invitations
python3 scripts/safe-test.py python3 scripts/test-steamworks.py
python3 scripts/safe-test.py python3 scripts/test-steamworks.py --stress
python3 scripts/safe-test.py bash -c 'python3 scripts/test-native-launcher.py --fresh --data "$ROOT_TEST_RUN_DIR/release-lab"'
```

For an independent check of a finished game, set `GAME` to the run directory from the successful `--restart-at 250` command. The test works on a copy.

```sh
python3 scripts/safe-test.py python3 scripts/test-completed-recovery.py "$GAME/checkpoint.json" "$GAME/recovery-before.json"
```

Set `RUN` to the final directory name printed by the fresh preparation command. The following tests use the plugin extracted from that AppImage. The test validates both copies against the preparation manifest before starting a game.

```sh
python3 scripts/safe-test.py python3 scripts/test-steamworks-game.py --prepared-run "$RUN" --resume --lose-ack
python3 scripts/safe-test.py python3 scripts/test-steamworks-game.py --prepared-run "$RUN" --lose-ack --snapshot-only
python3 scripts/safe-test.py python3 scripts/test-dlc.py --prepared-run "$RUN" --seeds 100 101 102 103 104 105 106 107 108 109 110 111 112 113 114 115 116 117 118 119
python3 scripts/safe-test.py python3 scripts/test-dlc.py --prepared-run "$RUN" --continuous --to-victory --seeds 106 113 119 103 110 116
python3 scripts/safe-test.py python3 scripts/test-dlc.py --prepared-run "$RUN" ai-base ai-expansions ai-marauder ai-mixed ai-vagabonds ai-solo ai-vagabond-host clockwork
python3 scripts/safe-test.py env ROOT_DLC_TEST_SEED=106 python3 scripts/test-dlc.py --prepared-run "$RUN" --to-victory protector
```

For the serializer benchmark, append `-- --profile-save PATH` to the .NET command, using a private lab checkpoint. For the board checks, set `FIXTURE` to a paired-Vagabond test checkpoint created through the studio. The graphical tests use a disposable copy.

```sh
python3 scripts/safe-test.py python3 scripts/playtest.py controller --fixture "$FIXTURE"
python3 scripts/safe-test.py python3 scripts/playtest.py profile --fixture "$FIXTURE"
python3 scripts/safe-test.py python3 scripts/test-native-ui.py --table --history --fixture "$FIXTURE"
python3 scripts/safe-test.py python3 scripts/test-window-maximize.py
python3 scripts/safe-test.py python3 scripts/test-launcher-ui.py --appimage dist/RootSixPlayer-0.8.4-x86_64.AppImage --steam "$HOME/.local/share/Steam" --game "$HOME/.local/share/Steam/steamapps/common/Root"
python3 scripts/safe-test.py bash -c 'env GOOS=windows GOARCH=amd64 CGO_ENABLED=0 GOMAXPROCS=2 go -C launcher-native test -c -p 1 -o "$ROOT_TEST_RUN_DIR/windows.test.exe" && python3 scripts/test-windows-exe.py --unit-tests "$ROOT_TEST_RUN_DIR/windows.test.exe"'
```
