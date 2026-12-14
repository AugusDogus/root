package main

import (
	"bytes"
	"encoding/binary"
	"hash/crc32"
	"testing"
)

// Steam writes binary KeyValues and changes the casing of keys across releases.
// Keep a handwritten entry with custom tags and opaque bytes independent of the encoder.
const existingEntry = "\x00shortcuts\x00\x000\x00" +
	"\x02appid\x00\x08\x80\x10\xf7\x01appname\x00Other Game\x00\x01exe\x00\"/old path/Game\"\x00" +
	"\x01launchoptions\x00--custom\x00\x02FutureField\x00\x00\x00\x00\x00" +
	"\x00tags\x00\x010\x00Favorites\x00\x08\x08\x08\x08"

func TestSteamShortcutMerge(t *testing.T) {
	target := steamShortcut{exe: "/Games/林/Root Launcher.AppImage", options: "--appimage-extract-and-run --steam-shortcut"}
	entry, id, err := target.merge([]byte(existingEntry), steamGrid{dir: "grid"})
	if err != nil {
		t.Fatal(err)
	}
	quoted := `"` + target.exe + `"`
	expected := crc32.ChecksumIEEE([]byte(quoted+"Root Six Player")) | 0x80000000
	if id != expected || !bytes.HasPrefix(entry, []byte(existingEntry[:len(existingEntry)-2]+"\x001\x00")) {
		t.Fatal("wrong shortcut ID or the previous shortcut changed")
	}
	for _, field := range []string{
		"\x02appid\x00" + string(binary.LittleEndian.AppendUint32(nil, id)),
		"\x01AppName\x00Root Six Player\x00", "\x01Exe\x00" + quoted + "\x00",
		"\x01LaunchOptions\x00" + target.options + "\x00",
		"\x02AllowOverlay\x00\x01\x00\x00\x00", "\x02AllowDesktopConfig\x00\x01\x00\x00\x00",
	} {
		if !bytes.Contains(entry, []byte(field)) {
			t.Fatalf("missing field %q", field)
		}
	}
	again, sameID, err := target.merge(entry, steamGrid{dir: "grid"})
	if err != nil || id != sameID || !bytes.Equal(again, entry) {
		t.Fatalf("second launch changed the shortcut: %v", err)
	}
}

func TestSteamShortcutRejectsDamagedAndConflictingFiles(t *testing.T) {
	target := steamShortcut{exe: "/Root.AppImage", options: "--steam-shortcut"}
	original := []byte(existingEntry)
	for size := 0; size < len(original); size++ {
		if _, _, err := target.merge(original[:size], steamGrid{dir: "grid"}); err == nil {
			t.Fatalf("accepted a shortcut file truncated to %d bytes", size)
		}
	}
	for _, input := range [][]byte{
		append([]byte(existingEntry), 0),
		bytes.Replace(original, []byte("Other Game"), []byte("Root Six Player"), 1),
		bytes.Replace(original, []byte("\x000\x00\x02appid"), []byte("\x00+0\x00\x02appid"), 1),
		append(bytes.Clone(original[:len(original)-2]), []byte("\x000\x00\x01appname\x00duplicate key\x00\x08\x08\x08")...),
		bytes.Replace(original, []byte("\x02FutureField"), []byte("\x0fFutureField"), 1),
	} {
		if _, _, err := target.merge(input, steamGrid{dir: "grid"}); err == nil {
			t.Fatal("a damaged or user-owned shortcut could be replaced")
		}
	}
}

func TestSteamShortcutFollowsMovedLauncher(t *testing.T) {
	target := steamShortcut{exe: "/old/Root.AppImage", options: "--steam-shortcut"}
	data, id, err := target.merge(nil, steamGrid{dir: "grid"})
	if err != nil {
		t.Fatal(err)
	}
	data = bytes.Replace(data, []byte("\x00tags\x00\x08"), []byte("\x00tags\x00\x010\x00Games\x00\x08"), 1)
	target.exe = "/new path/Root.AppImage"
	updated, kept, err := target.merge(data, steamGrid{dir: "grid"})
	if err != nil || id != kept || bytes.Contains(updated, []byte("/old")) ||
		!bytes.Contains(updated, []byte(target.exe)) || !bytes.Contains(updated, []byte("Games")) ||
		bytes.Count(updated, []byte("Root Six Player")) != 1 {
		t.Fatalf("moved launcher lost its ID or tags: %v", err)
	}
}
