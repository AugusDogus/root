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
	xdraw "golang.org/x/image/draw"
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
		return l.rect(120, panelTop+86, 236, 56)
	}
	return l.rect(376, panelTop+86, 304, 56)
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
		theme.heading(backdrop, l, l.point(400, panelTop+48), "Add Root Six Player to your Steam Library?", 26, brownInk)
		body := theme.face(l, 18)
		centeredText(backdrop, body, l.point(400, panelTop+75), "Adding the shortcut restarts Steam. Save open games first.", brownInk)
		body.Close()
		theme.scene.backdrop = backdrop
	}
	draw.Draw(canvas, bounds, theme.scene.backdrop, bounds.Min, draw.Src)
	for _, action := range []libraryAction{playDirect, addToSteam} {
		label, art := "Play directly", theme.direct
		if action == addToSteam {
			label, art = "Restart Steam and add", theme.add
		}
		box := l.button(action)
		if action == p.hover {
			shift := max(1, int(l.scale*2))
			if action == p.pressed {
				shift = -shift
			}
			box = box.Sub(image.Pt(0, shift))
		}
		if art != nil {
			xdraw.ApproxBiLinear.Scale(canvas, box, art, art.Bounds(), draw.Over, nil)
		} else {
			fill(canvas, box, brownInk)
		}
		center := box.Min.Add(box.Size().Div(2))
		// Hover lifts a button. The diamonds always show what Enter will do.
		if action == p.focus {
			inset := int(23 * l.scale)
			for _, x := range []int{box.Min.X + inset, box.Max.X - inset} {
				diamond(canvas, x, center.Y, max(1, int(5*l.scale)), color.RGBA{255, 207, 100, 255})
			}
		}
		theme.heading(canvas, l, center.Add(image.Pt(0, int(6*l.scale))), label, 22, parchment)
	}
}

func steamPromptChild(game, steam string) libraryAction {
	theme := loadLauncherTheme(game, steam)
	result := cancelSetup
	driver.Main(func(display screen.Screen) {
		window, err := display.NewWindow(&screen.NewWindowOptions{Width: launcherWidth, Height: launcherHeight, Title: shortcutName})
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
		dimensions := image.Pt(launcherWidth, launcherHeight)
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
