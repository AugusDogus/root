package main

import (
	"image"
	"image/color"
	"image/draw"
	"math"
	"math/rand/v2"

	"golang.org/x/image/vector"
)

// The launcher also opens before Steam has cached any artwork. This small
// landscape is generated once from a fixed seed, including on offline launches.
func twilight() *image.RGBA {
	const w, h = 1600, 1000
	dst := image.NewRGBA(image.Rect(0, 0, w, h))
	rng := rand.New(rand.NewPCG(71, 29))
	for y := 0; y < h; y++ {
		dawn := math.Exp(-math.Pow((float64(y)-387)/260, 2))
		for x := 0; x < w; x++ {
			p := dst.PixOffset(x, y)
			glow := math.Max(0, 1-math.Hypot(float64(x-1150), float64(y-310))/780)
			light := glow*glow*0.44 + rng.Float64()*0.025
			dst.Pix[p] = uint8(24 + 115*dawn + 150*light)
			dst.Pix[p+1] = uint8(39 + 67*dawn + 128*light)
			dst.Pix[p+2] = uint8(55 + 47*dawn + 86*light)
			dst.Pix[p+3] = 255
		}
	}
	moon := image.Pt(1185, 278)
	for y := -100; y <= 100; y++ {
		half := int(math.Sqrt(float64(100*100 - y*y)))
		for x := -half; x <= half; x++ {
			dst.SetRGBA(moon.X+x, moon.Y+y, color.RGBA{253, 222, 158, 255})
		}
	}
	trees := vector.NewRasterizer(w, h)
	for depth, ink := range []color.RGBA{{115, 79, 77, 255}, {68, 59, 68, 255}, {34, 46, 54, 255}, {18, 33, 40, 255}} {
		trees.Reset(w, h)
		spacing := 38 + 18*depth
		for x := -90; x < w+90; x += spacing {
			fx := float32(x)
			hill := 48*math.Sin(float64(x)/198+float64(depth)*2) + 32*math.Sin(float64(x)/95)
			height := float32(163+depth*82) + rng.Float32()*float32(84+depth*29)
			bottom := float32(546+depth*150) + float32(hill)
			tip := fx + (rng.Float32()-0.5)*height*0.19
			top := bottom - height
			trees.MoveTo(tip, top)
			for level := 1; level <= 5; level++ {
				fraction := float32(level) * 0.2
				radius := fraction * height * (0.32 + rng.Float32()*0.08)
				mid := tip + (fx-tip)*fraction
				trees.LineTo(mid+radius, top+height*fraction)
				trees.LineTo(mid+radius*0.55, top+height*(fraction-0.043))
			}
			trees.LineTo(fx+height*0.25, h)
			trees.LineTo(fx-height*0.25, h)
			for level := 5; level >= 1; level-- {
				fraction := float32(level) * 0.2
				radius := fraction * height * (0.32 + rng.Float32()*0.08)
				mid := tip + (fx-tip)*fraction
				trees.LineTo(mid-radius*0.55, top+height*(fraction-0.043))
				trees.LineTo(mid-radius, top+height*fraction)
			}
			trees.ClosePath()
		}
		trees.Draw(dst, dst.Bounds(), image.NewUniform(ink), image.Point{})
	}
	for i := 0; i < 175; i++ {
		x, y := rng.IntN(w), rng.IntN(515)
		radius := 1 + rng.IntN(3)
		area := image.Rect(x-radius, y-radius, x+radius, y+radius)
		draw.Draw(dst, area, image.NewUniform(color.NRGBA{255, 235, 174, uint8(72 + rng.IntN(137))}), image.Point{}, draw.Over)
	}
	return dst
}
