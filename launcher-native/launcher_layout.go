package main

import (
	"image"
	"image/color"
	"image/draw"
	"math"
	"strings"
	"unicode"
	"unicode/utf8"

	"golang.org/x/image/font"
	"golang.org/x/image/font/opentype"
	"golang.org/x/image/math/fixed"
)

const (
	launcherWidth  = 800
	launcherHeight = 540
	panelTop       = launcherHeight - 180
)

type launcherLayout struct {
	scale float64
	x, y  float64
}

func fitLauncher(size image.Point) launcherLayout {
	w, h := float64(size.X), float64(size.Y)
	scale := min(w/launcherWidth, h/launcherHeight)
	return launcherLayout{scale, (w - launcherWidth*scale) / 2, (h - launcherHeight*scale) / 2}
}

func (l launcherLayout) point(x, y float64) image.Point {
	return image.Pt(int(math.Round(l.x+x*l.scale)), int(math.Round(l.y+y*l.scale)))
}

func (l launcherLayout) rect(x, y, width, height float64) image.Rectangle {
	return image.Rectangle{Min: l.point(x, y), Max: l.point(x+width, y+height)}
}

func (theme launcherTheme) face(l launcherLayout, size float64) font.Face {
	face, err := opentype.NewFace(theme.font, &opentype.FaceOptions{
		Size: max(1, size*l.scale), DPI: 72, Hinting: font.HintingFull,
	})
	if err != nil {
		// The theme always contains a parsed, known font and a positive size.
		panic(err)
	}
	return face
}

func centeredText(dst draw.Image, face font.Face, at image.Point, value string, tint color.Color) {
	drawer := font.Drawer{Dst: dst, Src: image.NewUniform(tint), Face: face}
	drawer.Dot = fixed.P(at.X-drawer.MeasureString(value).Ceil()/2, at.Y)
	drawer.DrawString(value)
}

// The progress window has a two-line status area. Prefer a word break, but
// let a long unbroken version or path wrap without crossing the paper edge.
func statusLines(face font.Face, message string, width int) []string {
	const ellipsis = "…"
	limit := fixed.I(width)
	message = strings.Join(strings.Fields(message), " ")
	var lines []string
	for message != "" && len(lines) < 2 {
		var advance fixed.Int26_6
		var previous rune
		lastSpace, end := 0, len(message)
		for i, char := range message {
			if unicode.IsSpace(char) {
				lastSpace = i
			}
			if i > 0 {
				advance += face.Kern(previous, char)
			}
			step, _ := face.GlyphAdvance(char)
			advance += step
			if advance > limit {
				end = i
				if len(lines) == 0 && lastSpace > 0 {
					// Starting a long filename on line two can unnecessarily
					// truncate it. Split it here if it needs both lines.
					word, _, _ := strings.Cut(message[lastSpace+1:], " ")
					if font.MeasureString(face, word) <= limit {
						end = lastSpace
					}
				}
				break
			}
			previous = char
		}
		if end == 0 {
			break
		}
		line := strings.TrimSpace(message[:end])
		message = strings.TrimSpace(message[end:])
		if len(lines) == 1 && message != "" {
			for line != "" && font.MeasureString(face, line+ellipsis) > limit {
				_, n := utf8.DecodeLastRuneInString(line)
				line = line[:len(line)-n]
			}
			if line != "" {
				line = strings.TrimSpace(line) + ellipsis
			}
		}
		lines = append(lines, line)
	}
	return lines
}
