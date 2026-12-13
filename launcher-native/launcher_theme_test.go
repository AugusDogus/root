package main

import (
	"bytes"
	"image"
	"image/color"
	"image/png"
	"os"
	"path/filepath"
	"strings"
	"testing"

	"golang.org/x/image/font"
)

func TestRootArtworkSupportsSteamCacheLayouts(t *testing.T) {
	for _, directory := range []string{AppID, filepath.Join(AppID, "content-hash"), "."} {
		t.Run(directory, func(t *testing.T) {
			cache := t.TempDir()
			name := "logo.png"
			if directory == "." {
				name = AppID + "_" + name
			}
			path := filepath.Join(cache, directory, name)
			if err := os.MkdirAll(filepath.Dir(path), 0700); err != nil {
				t.Fatal(err)
			}
			file, err := os.Create(path)
			if err != nil {
				t.Fatal(err)
			}
			art := image.NewRGBA(image.Rect(0, 0, 2, 2))
			art.Set(0, 0, color.White)
			if err := png.Encode(file, art); err != nil {
				t.Fatal(err)
			}
			if err := file.Close(); err != nil {
				t.Fatal(err)
			}
			loaded := cachedRootArt(cache, "logo.png")
			if loaded == nil || loaded.Bounds() != art.Bounds() {
				t.Fatal("Root artwork was not found in Steam's cache")
			}
		})
	}
}

func TestStatusFitsThePanelByPixelWidth(t *testing.T) {
	missing := t.TempDir()
	theme := loadLauncherTheme(missing, missing)
	for _, size := range []image.Point{{480, 300}, {800, 500}, {1024, 500}, {1200, 900}, {1600, 1000}} {
		layout := fitLauncher(size)
		face := theme.face(layout, 23)
		defer face.Close()
		width := layout.rect(104, 0, 592, 1).Dx()
		for _, status := range []string{
			"Finishing setup (1 of 2). This can take a few minutes.",
			"Downloading Root Six Player 4294967295.4294967295.4294967295...",
			"Opening " + strings.Repeat("W", 34),
			strings.Repeat("willow path ", 100),
			strings.Repeat("W", 4096),
		} {
			lines := statusLines(face, status, width)
			if len(lines) == 0 || len(lines) > 2 {
				t.Fatalf("%v unexpected line count %d", size, len(lines))
			}
			for _, line := range lines {
				if font.MeasureString(face, line).Ceil() > width {
					t.Fatalf("%v exceeds paper width %d: %s", size, width, line)
				}
			}
			if len(status) < 100 && strings.ReplaceAll(strings.Join(lines, ""), " ", "") != strings.ReplaceAll(status, " ", "") {
				t.Fatalf("lost text %q at %v", status, size)
			}
		}
	}
}

func TestProgressRepaintMatchesFreshScene(t *testing.T) {
	missing := t.TempDir()
	theme := loadLauncherTheme(missing, missing)
	for _, size := range []image.Point{{800, 500}, {480, 300}, {800, 500}, {520, 645}, {300, 180}, {129, 76}} {
		canvas := image.NewRGBA(image.Rectangle{Max: size})
		theme.paint(canvas, "Preparing your game (1 of 2)…", 0)
		start := bytes.Clone(canvas.Pix)
		changed := theme.paint(canvas, "Preparing your game (1 of 2)…", 19)
		if changed.Empty() || changed.Dy() > size.Y/10 || bytes.Equal(start, canvas.Pix) {
			t.Fatalf("expected a small moving indicator at %v, got %v", size, changed)
		}
		want := image.NewRGBA(canvas.Bounds())
		theme.paint(want, "Preparing your game (1 of 2)…", 19)
		if !bytes.Equal(canvas.Pix, want.Pix) {
			t.Fatalf("stale indicator at %v after a partial update of %v", size, changed)
		}
		theme.paint(canvas, "Preparing your game (1 of 2)…", 27)
		theme.paint(canvas, "Opening Root...", 9)
		fresh := image.NewRGBA(canvas.Bounds())
		reference := loadLauncherTheme(missing, missing)
		reference.paint(fresh, "Opening Root...", 9)
		if !bytes.Equal(canvas.Pix, fresh.Pix) {
			t.Fatalf("a status change left stale pixels at %v", size)
		}
	}
}

func TestLauncherRendersWithoutGameArt(t *testing.T) {
	missing := t.TempDir()
	theme := loadLauncherTheme(missing, missing)
	if theme.font == nil || theme.forest != nil || theme.logo != nil || theme.shelf == nil {
		t.Fatal("missing game files must select the bundled font and original artwork")
	}
	for _, dimensions := range []image.Point{{800, 500}, {1200, 750}, {480, 300}} {
		theme.paint(image.NewRGBA(image.Rectangle{Max: dimensions}), "Finishing setup (1 of 2). This can take a few minutes.", 0)
	}
}

func BenchmarkLauncherPulse(b *testing.B) {
	missing := b.TempDir()
	theme := loadLauncherTheme(missing, missing)
	// Reproduce the Steam cache dimensions with synthetic, non-square art.
	theme.forest = image.NewRGBA(image.Rect(0, 0, 1920, 620))
	theme.logo = image.NewNRGBA(image.Rect(0, 0, 1280, 720))
	buffer := image.NewRGBA(image.Rect(0, 0, 800, 500))
	const status = "Finishing setup (1 of 2). This can take a few minutes."
	theme.paint(buffer, status, 0)
	b.ReportAllocs()
	b.ResetTimer()
	for i := 0; i < b.N; i++ {
		theme.paint(buffer, status, i+1)
	}
}

func TestRootMenuFontRejectsChangedGameBytes(t *testing.T) {
	game := t.TempDir()
	directory := filepath.Join(game, "Root_Data")
	if err := os.Mkdir(directory, 0700); err != nil {
		t.Fatal(err)
	}
	file, err := os.Create(filepath.Join(directory, "resources.assets"))
	if err != nil {
		t.Fatal(err)
	}
	if _, err := file.WriteAt(make([]byte, 118812), 29078616); err != nil {
		t.Fatal(err)
	}
	file.Close()
	if _, err := rootMenuFont(game); err == nil {
		t.Fatal("changed font bytes must not be parsed")
	}
}
