package main

import (
	"bytes"
	"errors"
	"os"
	"path/filepath"
	"strings"
	"testing"
)

const testSteamLogin = "\"76561197960265770\" { \"PersonaName\" \"Name with {braces}\" \"Timestamp\" \"42\" }"

func shortcutFixture(t *testing.T) (Installation, string) {
	t.Helper()
	steam := t.TempDir()
	discoveryWrite(t, filepath.Join(steam, "config", "loginusers.vdf"), "\"users\" {\n"+testSteamLogin+"\n}")
	path := filepath.Join(steam, "userdata", "42", "config", "shortcuts.vdf")
	discoveryWrite(t, path, existingEntry)
	return Installation{Steam: steam}, path
}

func TestShortcutSelectsOneProfile(t *testing.T) {
	second := "\"76561197960265771\" { \"MostRecent\" \"1\" }"
	for _, test := range []struct{ logins, want string }{
		{testSteamLogin, "42"},
		{testSteamLogin + second, "43"},
		{strings.Replace(testSteamLogin, "Timestamp", "MostRecent", 1) + second, ""},
		{testSteamLogin + strings.Replace(second, "MostRecent", "Other", 1), ""},
		{second + second, ""},
		{testSteamLogin + strings.Replace(second, "76561197960265771", "76561197960265770", 1), ""},
		{strings.Replace(second, "}", "\"MostRecent\" \"0\" }", 1), ""},
		{strings.Replace(second, "76561197960265771", "12345678901234567", 1), ""},
		{testSteamLogin + " garbage", ""},
	} {
		got, err := shortcutAccount([]byte("\"users\"\n{\n" + test.logins + "\n}"))
		if got != test.want || (err == nil) != (test.want != "") {
			t.Errorf("got %q, %v, want %q", got, err, test.want)
		}
	}
}

func TestShortcutWritesOnlyWhileClosed(t *testing.T) {
	inst, path := shortcutFixture(t)
	data := t.TempDir()
	s := steamShortcut{exe: filepath.Join(data, "Root Launcher"), options: shortcutFlag}
	update, err := s.plan(inst)
	if err != nil {
		t.Fatal(err)
	}
	if err = update.install(data, func() (bool, error) { return true, nil }); err == nil {
		t.Fatal("wrote while Steam was running")
	}
	before, err := os.ReadFile(path)
	if err != nil || string(before) != existingEntry {
		t.Fatal("modified live file")
	}
	closed := func() (bool, error) { return false, nil }
	if err = update.install(data, closed); err != nil {
		t.Fatal(err)
	}
	backup, err := os.ReadFile(filepath.Join(data, "steam-shortcuts-42.bak"))
	if err != nil || !bytes.Equal(backup, before) {
		t.Fatal("missing backup")
	}
	again, err := s.plan(inst)
	if err != nil || again.changed() || again.id != update.id {
		t.Fatal("installation is not idempotent")
	}
	if err = update.install(data, closed); err == nil {
		t.Fatal("stale plan overwrote file")
	}
	if _, err = os.Stat(filepath.Join(inst.Steam, "userdata", "42", "config", "localconfig.vdf")); !errors.Is(err, os.ErrNotExist) {
		t.Fatal("changed Root launch options")
	}
}

func TestShortcutCreatesNewFileAndRejectsLinks(t *testing.T) {
	inst, path := shortcutFixture(t)
	if err := os.Remove(path); err != nil {
		t.Fatal(err)
	}
	data := t.TempDir()
	s := steamShortcut{exe: filepath.Join(data, "Root Launcher"), options: shortcutFlag}
	update, err := s.plan(inst)
	if err != nil || !update.changed() {
		t.Fatal("no initial shortcut", err)
	}
	if err = update.install(data, func() (bool, error) { return false, nil }); err != nil {
		t.Fatal(err)
	}
	foreign := filepath.Join(data, "unrelated")
	if err = os.Rename(path, foreign); err != nil {
		t.Fatal(err)
	}
	if err = os.Symlink(foreign, path); err != nil {
		t.Skip("symbolic links unavailable")
	}
	if _, err = s.plan(inst); err == nil {
		t.Fatal("followed a shortcut file link")
	}
}

func TestShortcutRechecksBeforeRename(t *testing.T) {
	for _, mode := range []string{"Steam reopened", "shortcuts changed", "account changed"} {
		t.Run(mode, func(t *testing.T) {
			inst, path := shortcutFixture(t)
			data := t.TempDir()
			target := steamShortcut{exe: filepath.Join(data, "Root Launcher"), options: shortcutFlag}
			plan, err := target.plan(inst)
			if err != nil {
				t.Fatal(err)
			}
			checks := 0
			want := existingEntry
			err = plan.install(data, func() (bool, error) {
				checks++
				if checks == 2 {
					switch mode {
					case "Steam reopened":
						return true, nil
					case "shortcuts changed":
						want = "new file"
						discoveryWrite(t, path, want)
					case "account changed":
						discoveryWrite(t, filepath.Join(inst.Steam, "config", "loginusers.vdf"), "")
					}
				}
				return false, nil
			})
			if err == nil || checks != 2 {
				t.Fatal("installation did not stop before replacing a changed profile")
			}
			if got, err := os.ReadFile(path); err != nil || string(got) != want {
				t.Fatal("overwrote a concurrent save")
			}
			if _, err := os.Lstat(filepath.Join(filepath.Dir(path), "grid")); !os.IsNotExist(err) {
				t.Fatal("added artwork to a changed profile")
			}
		})
	}
}
