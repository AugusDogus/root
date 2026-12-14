package main

import (
	"crypto/sha256"
	"encoding/binary"
	"fmt"
	"image"
	"image/color"
	"image/draw"
	"math"
	"os"
	"path/filepath"

	"github.com/pierrec/lz4/v4"
	xdraw "golang.org/x/image/draw"
)

// Root ships Luminari as a TextMesh Pro distance field.
// Only the installed game's verified glyphs are used. A different build
// falls back to the same text renderer as the body copy.
type menuLettering struct {
	atlas  *image.Alpha
	glyphs map[rune]menuGlyph
}

type menuGlyph struct {
	source  image.Rectangle
	bearing image.Point
	advance int
}

func rootLettering(game string) (*menuLettering, error) {
	file, err := os.Open(filepath.Join(game, "Root_Data", "StreamingAssets", "aa", "StandaloneWindows64", "fonts_assets_all.bundle"))
	if err != nil {
		return nil, err
	}
	defer file.Close()

	// Build 22238765. The character tables are in UnityFS block 0, and
	// the 512 × 512 atlas spans blocks 22–24. Verify before decompressing.
	const blockSize = 128 * 1024
	parts := [...]struct{ offset, size int }{
		{592, 32586}, {1281311, 59850}, {1341161, 55591}, {1396752, 55551},
	}
	var compressed [len(parts)][]byte
	hash := sha256.New()
	for i, part := range parts {
		compressed[i] = make([]byte, part.size)
		if _, err := file.ReadAt(compressed[i], int64(part.offset)); err != nil {
			return nil, err
		}
		hash.Write(compressed[i])
	}
	if fmt.Sprintf("%x", hash.Sum(nil)) != "74da175d0a30c9b5c294170a39b46e40708eaa7cbe7b0650ab6cc848ed508edb" {
		return nil, fmt.Errorf("Root menu lettering does not match build %s", GameBuild)
	}
	blocks := make([]byte, len(parts)*blockSize)
	for i, src := range compressed {
		n, err := lz4.UncompressBlock(src, blocks[i*blockSize:(i+1)*blockSize])
		if err != nil {
			return nil, fmt.Errorf("decoding Root lettering at offset %d: %w", parts[i].offset, err)
		}
		if n != blockSize {
			return nil, fmt.Errorf("Root lettering at offset %d returned %d bytes, expected %d", parts[i].offset, n, blockSize)
		}
	}

	// Both the texture and glyph rectangles use bottom-left coordinates.
	atlas := image.NewAlpha(image.Rect(0, 0, 512, 512))
	pixels := blocks[blockSize+23776:]
	for y := range 512 {
		copy(atlas.Pix[y*512:(y+1)*512], pixels[(511-y)*512:])
	}
	// The two consecutive TextMesh Pro tables map characters to glyph
	// indices, then to texture rectangles and baseline offsets.
	var tables struct {
		Glyphs [194]struct {
			Index               uint32
			_                   [2]float32
			Left, Top, Advance  float32
			X, Y, Width, Height int32
			_                   [3]uint32
		}
		_          uint32
		Characters [194]struct {
			_     uint32
			Char  rune
			Index uint32
			_     float32
		}
	}
	if _, err := binary.Decode(blocks[111980:], binary.LittleEndian, &tables); err != nil {
		return nil, err
	}
	byIndex := make(map[uint32]menuGlyph, len(tables.Glyphs))
	for _, g := range tables.Glyphs {
		x, y := int(g.X), 512-int(g.Y)
		byIndex[g.Index] = menuGlyph{
			source:  image.Rect(x, y-int(g.Height), x+int(g.Width), y),
			bearing: image.Pt(int(g.Left), -int(g.Top)),
			advance: int(g.Advance),
		}
	}
	glyphs := make(map[rune]menuGlyph, len(tables.Characters))
	for _, c := range tables.Characters {
		glyphs[c.Char] = byIndex[c.Index]
	}
	return &menuLettering{atlas, glyphs}, nil
}

// Draw a heading at the same baseline as the fallback face. Scale the
// signed distances before thresholding so small labels keep smooth edges.
func (m *menuLettering) draw(dst *image.RGBA, at image.Point, text string, size float64, maxWidth int, tint color.Color) bool {
	if m == nil {
		return false
	}
	const em = 37
	scale := size / em
	width := 0
	for _, r := range text {
		g, ok := m.glyphs[r]
		if !ok {
			return false
		}
		width += g.advance
		if float64(width)*scale > float64(maxWidth) {
			return false
		}
	}
	scaled := func(x int) int { return int(math.Round(float64(x) * scale)) }
	pen := 0
	ink := image.NewUniform(tint)
	for _, r := range text {
		g := m.glyphs[r]
		if !g.source.Empty() {
			src := g.source.Inset(-2)
			pos := g.bearing.Add(image.Pt(pen-width/2-2, -2))
			box := image.Rect(scaled(pos.X), scaled(pos.Y), scaled(pos.X+src.Dx()), scaled(pos.Y+src.Dy())).Add(at)
			mask := image.NewAlpha(box)
			xdraw.BiLinear.Scale(mask, box, m.atlas, src, draw.Src, nil)
			for i, sample := range mask.Pix {
				// The five-pixel padding gives a twelve-pixel distance range.
				mask.Pix[i] = uint8(min(255, max(0, 128+(float64(sample)-128)*12*scale)))
			}
			draw.DrawMask(dst, box, ink, image.Point{}, mask, box.Min, draw.Over)
		}
		pen += g.advance
	}
	return true
}

func (theme *launcherTheme) heading(canvas *image.RGBA, l launcherLayout, at image.Point, label string, size float64, ink color.Color) {
	if theme.lettering.draw(canvas, at, label, size*l.scale, canvas.Bounds().Dx(), ink) {
		return
	}
	face := theme.face(l, size)
	defer face.Close()
	centeredText(canvas, face, at, label, ink)
}
