package main

import (
	"errors"
	"os"
	"os/exec"
	"path/filepath"
	"strconv"
	"strings"
)

func steamExecutable(inst Installation) (string, error) {
	// A sandboxed client cannot necessarily execute the host's AppImage.
	// In particular, never send its shutdown request to a second, native client.
	if strings.Contains(inst.Steam, "/.var/app/com.valvesoftware.Steam/") ||
		strings.Contains(inst.Steam, "/snap/steam/") {
		return "", errors.New("automatic Library setup requires native Steam on Linux")
	}
	return exec.LookPath("steam")
}

func steamRunning(inst Installation) (bool, error) {
	processes, err := os.ReadDir("/proc")
	if err != nil {
		return false, err
	}
	for _, process := range processes {
		if _, err := strconv.Atoi(process.Name()); err != nil {
			continue
		}
		dir := filepath.Join("/proc", process.Name())
		name, err := os.ReadFile(filepath.Join(dir, "comm"))
		if errors.Is(err, os.ErrNotExist) {
			continue
		}
		if err != nil {
			return false, err
		}
		if strings.TrimSpace(string(name)) != "steam" {
			continue
		}
		exe, err := os.Readlink(filepath.Join(dir, "exe"))
		if errors.Is(err, os.ErrNotExist) {
			continue
		}
		if err != nil || !strings.HasPrefix(exe, inst.Steam+string(filepath.Separator)) {
			return false, errors.New("a different Steam client may be running. Exit Steam before adding the shortcut")
		}
		return true, nil
	}
	return false, nil
}
