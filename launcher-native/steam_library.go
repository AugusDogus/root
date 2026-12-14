package main

import (
	"context"
	"errors"
	"fmt"
	"os"
	"os/exec"
	"path/filepath"
	"runtime"
	"strings"
	"time"
)

// Only the ordinary player entry point offers Library setup. A Steam shortcut
// launches the same installer-managed EXE or outer AppImage with an explicit
// flag, so it never edits Steam or asks Steam to start itself again.
func desktopLaunch(args []string, appID, gameID string) bool {
	return len(args) == 0 && appID == "" && gameID == ""
}

func libraryTarget() (steamShortcut, error) {
	exe, err := os.Executable()
	options := shortcutFlag
	if runtime.GOOS == "linux" {
		exe, err = runningAppImage()
		options = "--appimage-extract-and-run " + options
	}
	if err != nil {
		return steamShortcut{}, err
	}
	if exe != "" && (!filepath.IsAbs(exe) || strings.ContainsAny(exe, "\"\r\n") ||
		runtime.GOOS == "linux" && strings.ContainsAny(exe, "$`\\")) {
		return steamShortcut{}, errors.New("move the launcher to a path without shell metacharacters to add it to Steam")
	}
	return steamShortcut{exe, options}, nil
}

type libraryAction string

const (
	playDirect  libraryAction = "direct"
	addToSteam  libraryAction = "add"
	cancelSetup libraryAction = "cancel"
)

type steamClient struct {
	running  func() (bool, error)
	start    func(string) error
	confirm  func(Installation) (libraryAction, error)
	progress func(Installation) (func(string), func())
}

func steamGameURL(id uint32) string {
	return fmt.Sprintf("steam://rungameid/%d", uint64(id)<<32|0x02000000)
}

func (c steamClient) shutdown(ctx context.Context) error {
	// Ask Steam itself to exit. Never terminate a process if a game,
	// download or cloud sync is preventing Steam from closing.
	if err := ctx.Err(); err != nil {
		return err
	}
	if open, err := c.running(); err != nil || !open {
		return err
	}
	if err := c.start("-shutdown"); err != nil {
		return fmt.Errorf("could not request a Steam restart: %w", err)
	}
	tick := time.NewTicker(500 * time.Millisecond)
	defer tick.Stop()
	for {
		select {
		case <-ctx.Done():
			return errors.New("Steam did not finish closing. Finish any games or downloads, exit Steam and reopen this launcher")
		case <-tick.C:
			open, err := c.running()
			if err != nil {
				return err
			}
			if !open {
				return nil
			}
		}
	}
}

// Return true when run should stop (cancel, failure or handoff). Failures
// before a restart are nonfatal for players already signed into Steam.
func (c steamClient) setup(ctx context.Context, inst Installation, data string, target steamShortcut) (bool, error) {
	open, err := c.running()
	if err != nil {
		return false, err
	}
	plan, err := target.plan(inst)
	if err != nil {
		return !open, err
	}
	if open && plan.changed() {
		action, err := c.confirm(inst)
		if err != nil {
			return true, fmt.Errorf("Steam setup could not confirm your choice. Steam was left alone. Relaunch with --direct to play: %w", err)
		}
		if action != addToSteam {
			return action != playDirect, nil
		}
		update, closeWindow := c.progress(inst)
		defer closeWindow()
		update("Waiting for Steam to finish closing...")
		timeout, cancel := context.WithTimeout(ctx, time.Minute)
		defer cancel()
		if err := c.shutdown(timeout); err != nil {
			return true, err
		}
		// Steam saves its own version on exit. Merge into that version,
		// never the preview from before the restart.
		fresh, err := target.plan(inst)
		if err != nil || fresh.account != plan.account {
			if err == nil {
				err = errProfile
			}
			return true, c.restore(err)
		}
		plan = fresh
		update("Adding Root Six Player to your Steam Library...")
	}
	if err := plan.install(data, c.running); err != nil {
		if open {
			err = c.restore(err)
		}
		return true, err
	}
	return true, &libraryLaunch{c.start, steamGameURL(plan.id)}
}

func (c steamClient) restore(cause error) error {
	if err := c.start("-silent"); err != nil {
		return fmt.Errorf("%w. Steam could not reopen. Start it manually", cause)
	}
	return cause
}

// Like an update handoff, start Steam only after run releases launcher.lock.
type libraryLaunch struct {
	start func(string) error
	url   string
}

func (l *libraryLaunch) Error() string { return "opening Root Six Player from the Steam Library" }

func setupLibrary(ctx context.Context, inst Installation, data string) (bool, error) {
	target, err := libraryTarget()
	if err != nil {
		return false, err
	}
	if target.exe == "" {
		return false, nil
	}
	exe, err := steamExecutable(inst)
	if err != nil {
		return false, err
	}
	client := steamClient{
		running: func() (bool, error) { return steamRunning(inst) },
		start: func(arg string) error {
			cmd := exec.Command(exe, arg)
			cmd.Dir = inst.Steam
			if runtime.GOOS == "linux" {
				// A newly started Steam client outlives this AppImage mount.
				for _, entry := range cmd.Environ() {
					key, _, _ := strings.Cut(entry, "=")
					switch key {
					case "APPIMAGE", "APPDIR", "ARGV0", "OWD", "APPIMAGE_EXTRACT_AND_RUN":
						continue
					}
					cmd.Env = append(cmd.Env, entry)
				}
			}
			if err := cmd.Start(); err != nil {
				return err
			}
			go func() { _ = cmd.Wait() }()
			return nil
		},
		confirm:  confirmSteamRestart,
		progress: OpenProgress,
	}
	return client.setup(ctx, inst, data, target)
}
