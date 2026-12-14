package main

import (
	"os"
	"os/exec"
	"strconv"
)

const steamUpdateGame = "ROOT_SIX_PLAYER_STEAM_GAME"

// Retain only the verified Root path or the shortcut marker. On Windows, Setup
// inherits the environment and restarts the launcher with --no-update.
func (handoff launcherHandoff) command(platform string, parent int, arguments []string) *exec.Cmd {
	if platform == "windows" {
		command := exec.Command(handoff.executable, "/S", "/UPDATE", "/PARENT="+strconv.Itoa(parent))
		command.Env = replaceEnvironment(os.Environ(), map[string]string{steamUpdateGame: handoff.steamGame})
		return command
	}
	if handoff.steamGame != "" && handoff.steamGame != shortcutFlag {
		arguments = append(arguments, handoff.steamGame)
	}
	if len(arguments) == 0 {
		// A desktop launch has already handled Library setup. In particular,
		// don't ask to restart Steam again after the player chose direct play.
		arguments = []string{"--no-update"}
	}
	command := exec.Command(handoff.executable, arguments...)
	command.Env = replaceEnvironment(os.Environ(), map[string]string{"APPIMAGE_EXTRACT_AND_RUN": "1"})
	return command
}
