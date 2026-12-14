package main

import (
	"bytes"
	"image"
	"image/color"
	"os"
	"path/filepath"
	"testing"
)

func TestRootLetteringRejectsModifiedBundle(t *testing.T) {
	game := t.TempDir()
	dir := filepath.Join(game, "Root_Data", "StreamingAssets", "aa", "StandaloneWindows64")
	if err := os.MkdirAll(dir, 0700); err != nil {
		t.Fatal(err)
	}
	// Long enough to reach every compressed block, but the wrong content.
	if err := os.WriteFile(filepath.Join(dir, "fonts_assets_all.bundle"), make([]byte, 1500000), 0600); err != nil {
		t.Fatal(err)
	}
	if lettering, err := rootLettering(game); err == nil || lettering != nil {
		t.Fatal("changed font bundle was accepted")
	}
}

func TestMenuLetteringFallsBackBeforeDrawingPartialText(t *testing.T) {
	atlas := image.NewAlpha(image.Rect(0, 0, 12, 12))
	for y := 2; y < 10; y++ {
		for x := 2; x < 10; x++ {
			atlas.SetAlpha(x, y, color.Alpha{255})
		}
	}
	m := menuLettering{atlas, map[rune]menuGlyph{
		'A': {source: image.Rect(2, 2, 10, 10), bearing: image.Pt(0, -8), advance: 10},
	}}
	canvas := image.NewRGBA(image.Rect(0, 0, 64, 32))
	before := bytes.Clone(canvas.Pix)
	at := image.Pt(32, 20)
	for _, text := range []string{"AB", "AAA"} {
		if m.draw(canvas, at, text, 37, 20, color.White) || !bytes.Equal(before, canvas.Pix) {
			t.Errorf("expected a complete fallback for %q", text)
		}
	}
	if !m.draw(canvas, at, "AA", 37, 20, color.White) ||
		canvas.RGBAAt(25, 16).A != 255 || canvas.RGBAAt(35, 16).A != 255 ||
		canvas.RGBAAt(31, 16).A != 0 || canvas.RGBAAt(35, 21).A != 0 {
		t.Fatal("the two glyphs should be centered and separated above the baseline")
	}
}
