package main

import (
	"errors"
	"fmt"
	"image"
	"image/color"
	"image/draw"
	"os"
	"os/exec"
	"strings"

	"golang.org/x/exp/shiny/driver"
	"golang.org/x/exp/shiny/screen"
	"golang.org/x/mobile/event/key"
	"golang.org/x/mobile/event/lifecycle"
	"golang.org/x/mobile/event/mouse"
	"golang.org/x/mobile/event/paint"
	"golang.org/x/mobile/event/size"
)

// The child only draws and returns a choice. Closing it or an invalid
// response can never request a Steam restart.
func confirmSteamRestart(inst Installation) (libraryAction, error) {
	exe, err := os.Executable()
	if err != nil {
		return cancelSetup, err
	}
	cmd := exec.Command(exe, "--launcher-steam-prompt", inst.Game, inst.Steam)
	cmd.Stderr = os.Stderr
	result, err := cmd.Output()
	if err != nil {
		return cancelSetup, err
	}
	action := libraryAction(strings.TrimSpace(string(result)))
	switch action {
	case playDirect, addToSteam, cancelSetup:
		return action, nil
	default:
		return cancelSetup, errors.New("the Steam setup window could not return a choice")
	}
}

type steamPrompt struct {
	focus, hover, pressed libraryAction
}

func (l launcherLayout) button(action libraryAction) image.Rectangle {
	if action == playDirect {
		return l.rect(146, 391, 201, 41)
	}
	return l.rect(363, 391, 291, 41)
}

func (p *steamPrompt) pointer(l launcherLayout, e mouse.Event) libraryAction {
	at := image.Pt(int(e.X), int(e.Y))
	p.hover = ""
	for _, action := range []libraryAction{playDirect, addToSteam} {
		if at.In(l.button(action)) {
			p.hover = action
		}
	}
	if e.Button == mouse.ButtonLeft {
		switch e.Direction {
		case mouse.DirPress:
			p.pressed = p.hover
		case mouse.DirRelease:
			pressed := p.pressed
			p.pressed = ""
			if pressed == p.hover {
				return pressed
			}
		}
	}
	return ""
}

func (p *steamPrompt) keyboard(e key.Event) libraryAction {
	if e.Direction != key.DirPress {
		return ""
	}
	p.hover, p.pressed = "", ""
	switch e.Code {
	case key.CodeEscape:
		return cancelSetup
	case key.CodeLeftArrow:
		p.focus = playDirect
	case key.CodeRightArrow:
		p.focus = addToSteam
	case key.CodeTab:
		if p.focus == playDirect {
			p.focus = addToSteam
		} else {
			p.focus = playDirect
		}
	case key.CodeReturnEnter, key.CodeKeypadEnter, key.CodeSpacebar:
		return p.focus
	}
	return ""
}

func (p steamPrompt) draw(theme *launcherTheme, canvas *image.RGBA) {
	bounds := canvas.Bounds()
	l := fitLauncher(bounds.Size())
	if theme.scene.backdrop == nil || theme.scene.backdrop.Bounds() != bounds {
		backdrop := theme.scenery(bounds, l)
		title, body := theme.face(l, 24), theme.face(l, 18)
		centeredText(backdrop, title, l.point(400, 356), "Add Root Six Player and its Library artwork?", brownInk)
		centeredText(backdrop, body, l.point(400, 379), "Steam will restart. Save any open games first.", brownInk)
		title.Close()
		body.Close()
		theme.scene.backdrop = backdrop
	}
	draw.Draw(canvas, bounds, theme.scene.backdrop, bounds.Min, draw.Src)
	face := theme.face(l, 20)
	defer face.Close()
	stroke := max(1, int(l.scale*2))
	for _, action := range []libraryAction{playDirect, addToSteam} {
		label, tint := "Play directly", color.RGBA{105, 57, 31, 255}
		if action == addToSteam {
			label, tint = "Restart Steam and add", color.RGBA{38, 91, 67, 255}
		}
		if action == p.hover {
			tint.R += 18
			tint.G += 16
			tint.B += 10
		}
		box := l.button(action)
		if action == p.pressed && action == p.hover {
			box = box.Add(image.Pt(0, stroke))
		}
		fill(canvas, box.Add(image.Pt(0, stroke)), umbral)
		fill(canvas, box, brownInk)
		fill(canvas, box.Inset(stroke), tint)
		if action == p.focus {
			fill(canvas, box.Inset(stroke), color.RGBA{251, 193, 94, 255})
			fill(canvas, box.Inset(2*stroke), tint)
		}
		centeredText(canvas, face, image.Pt(box.Min.X+box.Dx()/2, box.Min.Y+int(27*l.scale)), label, parchment)
	}
}

func steamPromptChild(game, steam string) libraryAction {
	theme := loadLauncherTheme(game, steam)
	result := cancelSetup
	driver.Main(func(display screen.Screen) {
		window, err := display.NewWindow(&screen.NewWindowOptions{Width: 800, Height: 500, Title: "Root Six Player"})
		if err != nil {
			fmt.Fprintln(os.Stderr, "Steam setup window:", err)
			result = ""
			return
		}
		defer window.Release()
		var buffer screen.Buffer
		defer func() {
			if buffer != nil {
				buffer.Release()
			}
		}()
		dimensions := image.Pt(800, 500)
		prompt := steamPrompt{focus: playDirect}
		for {
			previous := prompt
			var action libraryAction
			switch event := window.NextEvent().(type) {
			case lifecycle.Event:
				if event.To == lifecycle.StageDead {
					return
				}
				prompt.pressed = ""
			case size.Event:
				dimensions = event.Size()
				prompt.pressed = ""
			case paint.Event:
			case key.Event:
				action = prompt.keyboard(event)
			case mouse.Event:
				action = prompt.pointer(fitLauncher(dimensions), event)
				if action == "" && previous == prompt {
					continue
				}
			default:
				continue
			}
			if action != "" {
				result = action
				return
			}
			if dimensions.X < 1 || dimensions.Y < 1 || dimensions.X > 4096 || dimensions.Y > 4096 {
				continue
			}
			if buffer == nil || buffer.Size() != dimensions {
				if buffer != nil {
					buffer.Release()
				}
				buffer, err = display.NewBuffer(dimensions)
				if err != nil {
					fmt.Fprintln(os.Stderr, "Steam setup window:", err)
					result = ""
					return
				}
			}
			prompt.draw(&theme, buffer.RGBA())
			window.Upload(image.Point{}, buffer, buffer.Bounds())
			window.Publish()
		}
	})
	return result
}
