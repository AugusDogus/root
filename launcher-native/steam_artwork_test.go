package main

import (
	"bytes"
	"fmt"
	"image"
	"os"
	"path/filepath"
	"testing"
)

func TestSteamLibraryArtwork(t *testing.T) {
	inst, path := shortcutFixture(t)
	data := t.TempDir()
	s := steamShortcut{exe: filepath.Join(data, "Root Launcher"), options: shortcutFlag}
	plan, err := s.plan(inst)
	if err != nil {
		t.Fatal(err)
	}
	grid := filepath.Join(filepath.Dir(path), "grid")
	if _, err := os.Stat(grid); !os.IsNotExist(err) {
		t.Fatal("planning should never write art before consent")
	}
	closed := func() (bool, error) { return false, nil }
	if err := plan.install(data, closed); err != nil {
		t.Fatal(err)
	}
	base := filepath.Join(grid, fmt.Sprint(plan.id))
	if !bytes.Contains(plan.after, []byte("\x01icon\x00"+base+"_icon.png\x00")) {
		t.Error("missing absolute sidebar icon path")
	}
	for suffix, size := range map[string]image.Point{
		"p.jpg": {600, 900}, ".jpg": {920, 430}, "_hero.jpg": {1920, 620},
		"_logo.png": {1000, 440}, "_icon.png": {256, 256},
	} {
		pic, err := readLauncherImage(base + suffix)
		if err != nil {
			t.Fatal(err)
		}
		if pic.Bounds().Size() != size {
			t.Fatalf("%s has unexpected size %v", suffix, pic.Bounds())
		}
		if _, _, _, a := pic.At(0, 0).RGBA(); filepath.Ext(suffix) == ".png" && a != 0 {
			t.Fatalf("%s lost transparency", suffix)
		}
	}
	if err := os.Remove(base + "_hero.jpg"); err != nil {
		t.Fatal(err)
	}
	repair, err := s.plan(inst)
	if err != nil || !repair.changed() || !bytes.Equal(repair.before, repair.after) {
		t.Fatal("expected an artwork-only repair", err)
	}
	if err := repair.install(data, closed); err != nil {
		t.Fatal(err)
	}
	if !regularFile(base + "_hero.jpg") {
		t.Fatal("missing hero was not restored")
	}
	before, err := os.ReadFile(filepath.Join(data, "steam-shortcuts-42.bak"))
	if err != nil || string(before) != existingEntry {
		t.Fatal("artwork-only repair replaced the shortcut backup")
	}
}

func TestSteamArtworkUpgradesExistingShortcut(t *testing.T) {
	for _, icon := range []string{"blank", "missing", "custom"} {
		t.Run(icon, func(t *testing.T) {
			inst, path := shortcutFixture(t)
			data := t.TempDir()
			old := steamShortcut{exe: filepath.Join(data, "old", "Launcher"), options: shortcutFlag}
			target := steamShortcut{exe: filepath.Join(data, "new folder", "Launcher"), options: shortcutFlag}
			entry := old.encode(1, "")
			base := filepath.Join(filepath.Dir(path), "grid", fmt.Sprint(old.id()))
			wantIcon := base + "_icon.ICO"
			switch icon {
			case "missing":
				entry = bytes.Replace(entry, []byte("\x01icon\x00\x00"), nil, 1)
			case "custom":
				wantIcon = filepath.Join(data, "my own icon.png")
				entry = old.encode(1, wantIcon)
			}
			discoveryWrite(t, path, existingEntry[:len(existingEntry)-2]+string(entry)+"\x08\x08")
			discoveryWrite(t, base+"p.PNG", "my cover")
			discoveryWrite(t, base+"_icon.ICO", "my icon")
			plan, err := target.plan(inst)
			if err != nil || plan.id != old.id() {
				t.Fatal("lost shortcut ID during upgrade", err)
			}
			if err := plan.install(data, func() (bool, error) { return false, nil }); err != nil {
				t.Fatal(err)
			}
			after, err := target.plan(inst)
			if err != nil || after.changed() || after.id != old.id() ||
				!bytes.Contains(after.before, []byte("\x01icon\x00"+wantIcon+"\x00")) ||
				!bytes.Contains(after.before, []byte(quotePath(target.exe))) ||
				!bytes.Contains(after.before, []byte(quotePath(filepath.Dir(target.exe)))) ||
				!bytes.HasPrefix(after.before, []byte(existingEntry[:len(existingEntry)-2])) {
				t.Fatal("launcher or icon did not survive migration", err)
			}
			for suffix, want := range map[string]string{"p.PNG": "my cover", "_icon.ICO": "my icon"} {
				if got, err := os.ReadFile(base + suffix); err != nil || string(got) != want {
					t.Fatal("replaced player artwork", suffix)
				}
			}
			if regularFile(base+"p.jpg") || regularFile(base+"_icon.png") || !regularFile(base+"_hero.jpg") {
				t.Fatal("expected only the missing slots to be filled")
			}
		})
	}
}

func TestSteamArtworkRechecksGrid(t *testing.T) {
	for _, change := range []string{"alternate extension", "same filename", "linked folder"} {
		t.Run(change, func(t *testing.T) {
			inst, path := shortcutFixture(t)
			data := t.TempDir()
			target := steamShortcut{exe: filepath.Join(data, "Launcher"), options: shortcutFlag}
			plan, err := target.plan(inst)
			if err != nil {
				t.Fatal(err)
			}
			grid := filepath.Join(filepath.Dir(path), "grid")
			base := filepath.Join(grid, fmt.Sprint(plan.id))
			if change == "linked folder" {
				if err := os.Symlink(data, grid); err != nil {
					t.Skip("symbolic links unavailable")
				}
				if _, err := target.plan(inst); err == nil {
					t.Fatal("accepted a linked grid folder")
				}
			} else {
				suffix := "_logo.png"
				if change == "alternate extension" {
					suffix = "_logo.webp"
				}
				discoveryWrite(t, base+suffix, "player art")
				defer func() {
					if got, err := os.ReadFile(base + suffix); err != nil || string(got) != "player art" {
						t.Error("replaced new player artwork")
					}
				}()
			}
			if err := plan.install(data, func() (bool, error) { return false, nil }); err == nil {
				t.Fatal("installed stale artwork plan")
			}
			if got, err := os.ReadFile(path); err != nil || string(got) != existingEntry || regularFile(base+"p.jpg") {
				t.Fatal("changed the Library after the grid changed")
			}
		})
	}
}
