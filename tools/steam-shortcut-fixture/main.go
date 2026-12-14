// A disposable Steam and game stand-in for the packaged launcher tests. It can only
// record a request or wait for a file in its own test directory.
package main

import (
	"os"
	"path/filepath"
	"strings"
	"time"
)

func main() {
	exe, err := os.Executable()
	if err != nil || len(os.Args) < 2 {
		os.Exit(1)
	}
	dir := filepath.Dir(exe)
	if _, err := os.Stat(filepath.Join(dir, "fixture")); err != nil {
		os.Exit(1)
	}
	write := func(file, value string) {
		if err := os.WriteFile(filepath.Join(dir, file), []byte(value), 0600); err != nil {
			panic(err)
		}
	}
	arg := os.Args[1]
	switch {
	case arg == "--wait" || os.Getenv("ROOT_LAB_MODE") == "steam-menu":
		write("ready", "ready")
		for deadline := time.Now().Add(45 * time.Second); time.Now().Before(deadline); {
			if _, err := os.Stat(filepath.Join(dir, "shutdown")); err == nil {
				return
			}
			time.Sleep(50 * time.Millisecond)
		}
		os.Exit(1)
	case arg == "-shutdown":
		write("shutdown", arg)
	case strings.HasPrefix(arg, "steam://rungameid/"):
		write("launch", arg)
	default:
		os.Exit(1)
	}
}
