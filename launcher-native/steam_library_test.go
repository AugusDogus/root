package main

import (
	"bytes"
	"context"
	"errors"
	"os"
	"path/filepath"
	"slices"
	"strings"
	"testing"
	"time"

	"golang.org/x/mobile/event/key"
	"golang.org/x/mobile/event/mouse"
)

func TestSteamSetupChoices(t *testing.T) {
	for _, choice := range []libraryAction{playDirect, cancelSetup, addToSteam} {
		t.Run(string(choice), func(t *testing.T) {
			inst, path := shortcutFixture(t)
			data := t.TempDir()
			target := steamShortcut{exe: filepath.Join(data, "Root Launcher"), options: shortcutFlag}
			open := true
			asked := 0
			var calls []string
			final := strings.Replace(existingEntry, "Other Game", "Added while closing", 1)
			client := steamClient{
				running: func() (bool, error) { return open, nil },
				start: func(arg string) error {
					calls = append(calls, arg)
					if arg == "-shutdown" {
						open = false
						return os.WriteFile(path, []byte(final), 0600)
					}
					return nil
				},
				confirm:  func(Installation) (libraryAction, error) { asked++; return choice, nil },
				progress: func(Installation) (func(string), func()) { return func(string) {}, func() {} },
			}
			stop, err := client.setup(context.Background(), inst, data, target)
			if asked != 1 || stop != (choice != playDirect) {
				t.Fatal("unexpected setup choice", stop, err)
			}
			got, readErr := os.ReadFile(path)
			if readErr != nil {
				t.Fatal(readErr)
			}
			if choice != addToSteam {
				if err != nil || len(calls) != 0 || string(got) != existingEntry {
					t.Fatal("Steam changed without consent")
				}
				if _, err := os.Lstat(filepath.Join(filepath.Dir(path), "grid")); !os.IsNotExist(err) {
					t.Fatal("artwork added without consent")
				}
				return
			}
			var launch *libraryLaunch
			if !errors.As(err, &launch) || !slices.Equal(calls, []string{"-shutdown"}) {
				t.Fatal("expected one shutdown and a deferred launch", err, calls)
			}
			if !bytes.HasPrefix(got, []byte(final[:len(final)-2])) || !bytes.Contains(got, []byte(shortcutName)) {
				t.Fatal("did not merge Steam's final save")
			}
			backup, err := os.ReadFile(filepath.Join(data, "steam-shortcuts-42.bak"))
			if err != nil || string(backup) != final {
				t.Fatal("backed up stale shortcuts", err)
			}
			if err = launch.start(launch.url); err != nil || !slices.Equal(calls, []string{"-shutdown", steamGameURL(target.id())}) {
				t.Fatal("wrong launch", calls, err)
			}
			open = true
			stop, err = client.setup(context.Background(), inst, data, target)
			var repeat *libraryLaunch
			if !stop || !errors.As(err, &repeat) || repeat.url != launch.url || asked != 1 || len(calls) != 2 {
				t.Fatal("repeat desktop launch did not reuse the entry", stop, err)
			}
		})
	}
}

func TestLibrarySetupOnlyOnDesktopLaunch(t *testing.T) {
	for _, test := range []struct {
		args      []string
		app, game string
		want      bool
	}{
		{nil, "", "", true},
		{nil, "", "9223372036888330240", false},
		{nil, AppID, "", false},
		{[]string{shortcutFlag}, "", "", false},
		{[]string{"--direct"}, "", "", false},
		{[]string{"--no-update"}, "", "", false},
		{[]string{"--licenses", "output"}, "", "", false},
		{[]string{"--headless"}, "", "", false},
		{[]string{"--steam", "--", "Root.exe"}, "", "", false},
	} {
		if desktopLaunch(test.args, test.app, test.game) != test.want {
			t.Fatalf("unexpected Steam setup decision for %v %q %q", test.args, test.app, test.game)
		}
	}
}

func TestSteamSetupWithClosedClient(t *testing.T) {
	inst, path := shortcutFixture(t)
	data := t.TempDir()
	target := steamShortcut{exe: filepath.Join(data, "Root Launcher"), options: shortcutFlag}
	client := steamClient{running: func() (bool, error) { return false, nil }}
	for i := 0; i < 2; i++ {
		stop, err := client.setup(context.Background(), inst, data, target)
		var launch *libraryLaunch
		if !stop || !errors.As(err, &launch) || launch.url != steamGameURL(target.id()) {
			t.Fatal("did not open installed shortcut", stop, err)
		}
	}
	got, err := os.ReadFile(path)
	if err != nil || bytes.Count(got, []byte(shortcutName)) != 1 {
		t.Fatal("expected a single Steam entry", err)
	}
	if steamGameURL(0x80000000) != "steam://rungameid/9223372036888330240" {
		t.Fatal("incorrect non-Steam game ID")
	}
}

func TestSteamRestartFailure(t *testing.T) {
	for _, mode := range []string{"timeout", "account changed", "save invalid", "start failed"} {
		t.Run(mode, func(t *testing.T) {
			inst, path := shortcutFixture(t)
			data := t.TempDir()
			target := steamShortcut{exe: filepath.Join(data, "Root Launcher"), options: shortcutFlag}
			open := true
			expected := existingEntry
			var calls []string
			client := steamClient{
				running:  func() (bool, error) { return open, nil },
				confirm:  func(Installation) (libraryAction, error) { return addToSteam, nil },
				progress: func(Installation) (func(string), func()) { return func(string) {}, func() {} },
				start: func(arg string) error {
					calls = append(calls, arg)
					if arg == "-shutdown" {
						switch mode {
						case "timeout":
							return nil
						case "start failed":
							return errors.New("cannot start Steam")
						case "account changed":
							discoveryWrite(t, filepath.Join(inst.Steam, "config", "loginusers.vdf"), strings.Replace("\"users\" {"+testSteamLogin+"}", "76561197960265770", "76561197960265771", 1))
							discoveryWrite(t, filepath.Join(inst.Steam, "userdata", "43", "config", "shortcuts.vdf"), existingEntry)
						case "save invalid":
							expected = "incomplete"
							discoveryWrite(t, path, expected)
						}
						open = false
					}
					return nil
				},
			}
			ctx := context.Background()
			if mode == "timeout" {
				short, cancel := context.WithTimeout(ctx, 100*time.Millisecond)
				defer cancel()
				ctx = short
			}
			stop, err := client.setup(ctx, inst, data, target)
			var launch *libraryLaunch
			want := []string{"-shutdown"}
			if !open {
				want = append(want, "-silent")
			}
			if !stop || err == nil || errors.As(err, &launch) || !slices.Equal(calls, want) {
				t.Fatal("unsafe recovery after shutdown", calls, err)
			}
			got, err := os.ReadFile(path)
			if err != nil || string(got) != expected {
				t.Fatal("unexpected shortcut write")
			}
		})
	}
}

func TestSteamShortcutUpdateHandoff(t *testing.T) {
	direct := launcherHandoff{executable: "update"}.command("linux", 123, nil)
	if !slices.Equal(direct.Args, []string{"update", "--no-update"}) {
		t.Fatal("desktop update would offer Library setup again")
	}
	h := launcherHandoff{executable: "update", steamGame: shortcutFlag}
	flags := []string{shortcutFlag}
	if args := h.command("linux", 123, flags).Args; !slices.Equal(args, []string{"update", shortcutFlag}) {
		t.Fatal(args)
	}
	windows := h.command("windows", 123, flags)
	if !slices.Contains(windows.Env, steamUpdateGame+"="+shortcutFlag) || slices.Contains(windows.Args, shortcutFlag) {
		t.Fatal("Setup lost the shortcut marker or received a launcher flag")
	}
	t.Setenv(steamUpdateGame, shortcutFlag)
	if slices.Contains(gameEnvironment("steam-menu", GameOptions{}), steamUpdateGame+"="+shortcutFlag) {
		t.Fatal("update marker leaked to Root")
	}
}

func TestSteamPromptConsent(t *testing.T) {
	p := steamPrompt{focus: playDirect}
	layout := launcherLayout{scale: 1}
	mouseEvent := func(direction mouse.Direction, x float32) libraryAction {
		return p.pointer(layout, mouse.Event{Button: mouse.ButtonLeft, Direction: direction, X: x, Y: 474})
	}
	if mouseEvent(mouse.DirRelease, 450) != "" || mouseEvent(mouse.DirPress, 450) != "" || mouseEvent(mouse.DirRelease, 200) != "" {
		t.Fatal("release or drag confirmed a choice")
	}
	press := func(code key.Code) libraryAction { return p.keyboard(key.Event{Code: code, Direction: key.DirPress}) }
	if press(key.CodeReturnEnter) != playDirect || press(key.CodeTab) != "" || press(key.CodeEscape) != cancelSetup {
		t.Fatal("unsafe default or cancel")
	}
	if press(key.CodeReturnEnter) != addToSteam || press(key.CodeLeftArrow) != "" || press(key.CodeSpacebar) != playDirect {
		t.Fatal("keyboard navigation failed")
	}
	if mouseEvent(mouse.DirPress, 450) != "" || mouseEvent(mouse.DirRelease, 450) != addToSteam {
		t.Fatal("explicit click failed")
	}
}
