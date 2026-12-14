package main

import (
	"image"
	"image/color"
	"image/draw"
	"math"

	xdraw "golang.org/x/image/draw"
)

// A single native window owns the scene. Scale the cover and paper
// once per size. A pulse only restores and paints the narrow indicator.
type launcherScene struct {
	backdrop *image.RGBA
	canvas   *image.RGBA
	layout   launcherLayout
	status   string
}

var (
	parchment = color.RGBA{255, 250, 238, 255}
	brownInk  = color.RGBA{34, 24, 23, 255}
)

func fill(canvas *image.RGBA, area image.Rectangle, tint color.Color) {
	draw.Draw(canvas, area, image.NewUniform(tint), image.Point{}, draw.Src)
}

func (theme *launcherTheme) scenery(bounds image.Rectangle, l launcherLayout) *image.RGBA {
	canvas := image.NewRGBA(bounds)
	// Keep the logo and all six faces in frame. Only the surrounding
	// forest extends into any space left by a wide or tall window.
	if l.rect(0, 0, launcherWidth, launcherHeight) != bounds || theme.cover == nil {
		if theme.forest == nil {
			theme.forest = twilight()
		}
		w, h := bounds.Dx(), bounds.Dy()
		source := theme.forest.Bounds()
		ratio := max(float64(w)/float64(source.Dx()), float64(h)/float64(source.Dy()))
		dw, dh := int(math.Ceil(float64(source.Dx())*ratio)), int(math.Ceil(float64(source.Dy())*ratio))
		hero := image.Rect((w-dw)/2, (h-dh)/2, (w+dw)/2, (h+dh)/2)
		xdraw.ApproxBiLinear.Scale(canvas, hero, theme.forest, source, draw.Src, nil)
		draw.Draw(canvas, bounds, image.NewUniform(color.NRGBA{19, 26, 37, 184}), image.Point{}, draw.Over)
	}
	if theme.cover != nil {
		src := theme.cover.Bounds()
		height := launcherWidth * float64(src.Dy()) / float64(src.Dx())
		xdraw.CatmullRom.Scale(canvas, l.rect(0, 0, launcherWidth, height), theme.cover, src, draw.Src, nil)
	}
	if theme.logo != nil {
		src := theme.logo.Bounds()
		// Steam's logo includes transparent margins above and below the wordmark.
		if theme.ribbon != nil {
			ratio := min(322/float64(src.Dx()), 182/float64(src.Dy()))
			w, h := float64(src.Dx())*ratio, float64(src.Dy())*ratio
			xdraw.CatmullRom.Scale(canvas, l.rect(178-w/2, 144-h/2, w, h), theme.logo, src, draw.Over, nil)
			xdraw.CatmullRom.Scale(canvas, l.rect(10, 190, 336, 64), theme.ribbon, theme.ribbon.Bounds(), draw.Over, nil)
		} else {
			xdraw.CatmullRom.Scale(canvas, l.rect(10, 112, 336, 148), theme.logo, src, draw.Over, nil)
		}
	} else {
		face := theme.face(l, 36)
		centeredText(canvas, face, l.point(178, 180), shortcutName, parchment)
		face.Close()
	}
	if theme.paper != nil {
		xdraw.ApproxBiLinear.Scale(canvas, l.rect(0, panelTop, launcherWidth, 180), theme.paper, theme.paper.Bounds(), draw.Over, nil)
	} else {
		fill(canvas, l.rect(0, panelTop+16, launcherWidth, 164), parchment)
	}
	version := theme.face(l, 15)
	centeredText(canvas, version, l.point(400, panelTop+166), "v"+Version, brownInk)
	version.Close()
	return canvas
}

func (theme *launcherTheme) paint(canvas *image.RGBA, message string, pulse int) image.Rectangle {
	scene := &theme.scene
	bounds := canvas.Bounds()
	if scene.backdrop == nil || scene.backdrop.Bounds() != bounds {
		scene.layout = fitLauncher(bounds.Size())
		scene.backdrop = theme.scenery(bounds, scene.layout)
		caption := theme.face(scene.layout, 17)
		centeredText(scene.backdrop, caption, scene.layout.point(400, panelTop+128), "Root will open when ready.", brownInk)
		caption.Close()
		scene.canvas = nil
	}
	l := scene.layout
	start, end := l.point(147, panelTop+41), l.point(653, panelTop+41)
	radius := max(1, int(8*l.scale))
	dirty := image.Rect(start.X-radius, start.Y-radius, end.X+radius+1, end.Y+radius+1).Intersect(bounds)
	if scene.canvas != canvas || scene.status != message {
		dirty = bounds
		draw.Draw(canvas, bounds, scene.backdrop, bounds.Min, draw.Src)
		scene.canvas, scene.status = canvas, message
		width := l.rect(104, 0, 592, 1).Dx()
		// Short messages use the menu face. Keep the measured two-line
		// layout for long versions, paths and unsupported characters.
		if !theme.lettering.draw(canvas, l.point(400, panelTop+87), message, 24*l.scale, width, brownInk) {
			face := theme.face(l, 23)
			lines := statusLines(face, message, width)
			for i, line := range lines {
				y := panelTop + 87 + float64(2*i-len(lines)+1)*13
				centeredText(canvas, face, l.point(400, y), line, brownInk)
			}
			face.Close()
		}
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
