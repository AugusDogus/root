package main

import (
	"image"
	"image/color"
	"image/draw"
	"math"

	xdraw "golang.org/x/image/draw"
)

// A single native window owns the scene. Scale the installed artwork and the
// model once per size. A pulse only restores and paints the narrow indicator.
type launcherScene struct {
	backdrop *image.RGBA
	canvas   *image.RGBA
	layout   launcherLayout
	status   string
}

var (
	parchment = color.RGBA{255, 235, 185, 255}
	brownInk  = color.RGBA{48, 30, 19, 255}
	umbral    = color.RGBA{33, 18, 14, 255}
)

func fill(canvas *image.RGBA, area image.Rectangle, tint color.Color) {
	draw.Draw(canvas, area, image.NewUniform(tint), image.Point{}, draw.Src)
}

func (theme *launcherTheme) scenery(bounds image.Rectangle, l launcherLayout) *image.RGBA {
	canvas := image.NewRGBA(bounds)
	w, h := bounds.Dx(), bounds.Dy()
	fill(canvas, bounds, umbral)
	if theme.forest == nil {
		theme.forest = twilight()
	}
	source := theme.forest.Bounds()
	ratio := max(float64(w)/float64(source.Dx()), float64(h)/float64(source.Dy()))
	dw, dh := int(math.Ceil(float64(source.Dx())*ratio)), int(math.Ceil(float64(source.Dy())*ratio))
	hero := image.Rect((w-dw)/2, (h-dh)/2, (w+dw)/2, (h+dh)/2)
	xdraw.ApproxBiLinear.Scale(canvas, hero, theme.forest, source, draw.Over, nil)
	// Shade the forest floor for a readable version and an anchor for the box.
	for y := h / 2; y < h; y++ {
		depth := float64(2*y-h) / float64(h)
		ink := image.NewUniform(color.NRGBA{23, 14, 16, uint8(204 * depth * depth)})
		draw.Draw(canvas, image.Rect(0, y, w, y+1), ink, image.Point{}, draw.Over)
	}
	write := func(value string, size, baseline float64) {
		face := theme.face(l, size)
		defer face.Close()
		centeredText(canvas, face, l.point(400, baseline+2), value, umbral)
		centeredText(canvas, face, l.point(400, baseline), value, parchment)
	}
	if theme.logo != nil {
		source := theme.logo.Bounds()
		ratio := min(425/float64(source.Dx()), 240/float64(source.Dy()))
		lw, lh := float64(source.Dx())*ratio, float64(source.Dy())*ratio
		xdraw.CatmullRom.Scale(canvas, l.rect(400-lw/2, 93-lh/2, lw, lh), theme.logo, source, draw.Over, nil)
	} else {
		write("Root", 86, 126)
	}
	if theme.shelf != nil {
		xdraw.ApproxBiLinear.Scale(canvas, l.rect(0, 155, 800, 320), theme.shelf, theme.shelf.Bounds(), draw.Over, nil)
	} else {
		fill(canvas, l.rect(60, 319, 680, 131), parchment)
	}
	write("Six Player", 47, 256)
	write("v"+Version, 15, 490)
	return canvas
}

func (theme *launcherTheme) paint(canvas *image.RGBA, message string, pulse int) image.Rectangle {
	scene := &theme.scene
	bounds := canvas.Bounds()
	if scene.backdrop == nil || scene.backdrop.Bounds() != bounds {
		scene.layout = fitLauncher(bounds.Size())
		scene.backdrop = theme.scenery(bounds, scene.layout)
		caption := theme.face(scene.layout, 17)
		centeredText(scene.backdrop, caption, scene.layout.point(400, 425), "Root will open when ready.", brownInk)
		caption.Close()
		scene.canvas = nil
	}
	l := scene.layout
	start, end := l.point(147, 343), l.point(653, 343)
	radius := max(1, int(8*l.scale))
	dirty := image.Rect(start.X-radius, start.Y-radius, end.X+radius+1, end.Y+radius+1).Intersect(bounds)
	if scene.canvas != canvas || scene.status != message {
		dirty = bounds
		draw.Draw(canvas, bounds, scene.backdrop, bounds.Min, draw.Src)
		scene.canvas, scene.status = canvas, message
		face := theme.face(l, 23)
		lines := statusLines(face, message, l.rect(104, 0, 592, 1).Dx())
		for i, line := range lines {
			y := 386 + float64(2*i-len(lines)+1)*13
			centeredText(canvas, face, l.point(400, y), line, brownInk)
		}
		face.Close()
	} else {
		draw.Draw(canvas, dirty, scene.backdrop, dirty.Min, draw.Src)
	}
	paintIndicator(canvas, l.scale, start, end, radius, pulse)
	return dirty
}

const pulsePeriod = 120

func paintIndicator(canvas *image.RGBA, scale float64, start, end image.Point, radius, pulse int) {
	progress := 0.5 - 0.5*math.Cos(2*math.Pi*float64(pulse%pulsePeriod)/pulsePeriod)
	thickness := max(1, int(math.Round(scale*1.65)))
	ink := color.RGBA{131, 75, 37, 255}
	for x := start.X; x <= end.X; x++ {
		for dy := 0; dy < thickness; dy++ {
			canvas.SetRGBA(x, start.Y+dy-thickness/2, ink)
		}
	}
	for i := 0; i < 6; i++ {
		x := start.X + (end.X-start.X)*i/5
		diamond(canvas, x, start.Y, max(1, int(4*scale)), ink)
	}
	x := start.X + int(math.Round(float64(end.X-start.X)*progress))
	diamond(canvas, x, start.Y, radius, brownInk)
	diamond(canvas, x, start.Y, int(6*scale), color.RGBA{223, 89, 28, 255})
	diamond(canvas, x, start.Y, int(3*scale), parchment)
}

func diamond(canvas *image.RGBA, x, y, r int, c color.RGBA) {
	for dy := -r; dy <= r; dy++ {
		span := r - max(dy, -dy)
		for dx := -span; dx <= span; dx++ {
			canvas.SetRGBA(x+dx, y+dy, c)
		}
	}
}
