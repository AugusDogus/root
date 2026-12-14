package main

import (
	"context"
	"errors"
	"os"
	"path/filepath"
	"strings"
	"testing"
	"time"
)

func TestStartupReportsMissingSteamEvenOnCleanExit(t *testing.T) {
	game := &GameProcess{lab: t.TempDir(), done: make(chan struct{})}
	log := filepath.Join(game.lab, "results", "steam-menu", "player.log")
	discoveryWrite(t, log, "SteamClient.Init failed on try 1\nException: Steam not found\r\n")
	close(game.done)
	if err := game.waitForMenu(context.Background()); err == nil || !strings.Contains(err.Error(), "Open Steam") {
		t.Fatalf("silent Steam failure: %v", err)
	}
	game.started = time.Now().Add(time.Minute)
	if err := game.waitForMenu(context.Background()); err != nil {
		t.Fatalf("misreported the previous session's failure: %v", err)
	}
	game.started = time.Time{}
	discoveryWrite(t, log, "SteamClient.Init failed on try 1\n")
	if err := game.waitForMenu(context.Background()); err != nil {
		t.Fatalf("a retry or deliberate close was reported as a startup failure: %v", err)
	}
	game.err = errors.New("exit status 1")
	if err := game.waitForMenu(context.Background()); !errors.Is(err, game.err) {
		t.Fatalf("process error lost: %v", err)
	}
}

func TestStartupReturnsControlToTheGame(t *testing.T) {
	game := &GameProcess{lab: t.TempDir(), done: make(chan struct{})}
	discoveryWrite(t, filepath.Join(game.lab, "native-menu-ready"), "ready")
	ctx, cancel := context.WithTimeout(context.Background(), 2*time.Second)
	defer cancel()
	if err := game.waitForMenu(ctx); err != nil || ctx.Err() != nil {
		t.Fatalf("launcher did not release the running game: %v", err)
	}
	if err := os.Remove(filepath.Join(game.lab, "native-menu-ready")); err != nil {
		t.Fatal(err)
	}
	cancel()
	if err := game.waitForMenu(ctx); err != nil {
		t.Fatalf("ending observation must leave a still-loading game alone: %v", err)
	}
}

func TestGameEnvironmentStripsInheritedLabConfiguration(t *testing.T) {
	t.Setenv("ROOT_LAB_SAVE_FILE", "/unrelated-save")
	t.Setenv("ROOT_LAB_TEST_SEED", "unexpected")
	t.Setenv("ROOT_LAB_MODE", "server")
	t.Setenv("SteamAppId", "0")
	t.Setenv("SteamGameId", "9223372036888330240")
	t.Setenv("SteamOverlayGameId", "9223372036888330240")
	t.Setenv(steamUpdateGame, "Root.exe")
	values := make(map[string]string)
	for _, item := range gameEnvironment("steam-menu", GameOptions{}) {
		key, value, _ := strings.Cut(item, "=")
		values[key] = value
	}
	if values["ROOT_LAB_MODE"] != "steam-menu" || values["ROOT_LAB_SAVE_FILE"] != "" || values["ROOT_LAB_TEST_SEED"] != "" || values[steamUpdateGame] != "" {
		t.Fatal("unrelated lab configuration leaked into the launcher")
	}
	if values["SteamAppId"] != AppID || values["SteamGameId"] != AppID ||
		values["SteamOverlayGameId"] != "9223372036888330240" || values["ROOT_FRIENDS_LAUNCHER"] != "1" {
		t.Fatal("launcher identity not set")
	}
}

func TestSteamLaunchAcceptsOnlyInstalledRoot(t *testing.T) {
	installed := filepath.Join(t.TempDir(), "Steam Library", "Root")
	game := filepath.Join(installed, "Root.exe")
	other := filepath.Join(t.TempDir(), "Root.exe")
	discoveryWrite(t, game, "root")
	discoveryWrite(t, other, "other")
	for _, args := range [][]string{{game}, {"steam-runtime", "--", "proton", "waitforexitandrun", game, "-silent"}} {
		if err := validateSteamLaunch(installed, AppID, args); err != nil {
			t.Fatal(err)
		}
	}
	for _, args := range [][]string{nil, {other}, {"Root.exe"}, {game + ".bak"}} {
		if err := validateSteamLaunch(installed, AppID, args); err == nil {
			t.Fatal("accepted a Steam launch without the installed Root executable")
		}
	}
	if err := validateSteamLaunch(installed, "1", []string{game}); err == nil {
		t.Fatal("accepted a different Steam game")
	}
}

func TestStartRefusesSteamInstallationBeforeLaunch(t *testing.T) {
	root := t.TempDir()
	game := filepath.Join(root, "game")
	discoveryWrite(t, filepath.Join(game, "Root.exe"), "not executable")
	_, err := StartGame(Installation{Game: game}, root, "steam-menu", GameOptions{})
	if err == nil || !strings.Contains(err.Error(), "Steam installation") {
		t.Fatalf("normal Steam folder was not rejected: %v", err)
	}
	if _, err := os.Stat(filepath.Join(root, "results")); !os.IsNotExist(err) {
		t.Fatal("rejection touched the game folder")
	}
}

func TestProbeRequiresHeadlessModeBeforeLaunch(t *testing.T) {
	for _, mode := range []string{"steam-online-test", "steam-menu-test"} {
		_, err := StartGame(Installation{}, t.TempDir(), mode, GameOptions{})
		if err == nil || !strings.Contains(err.Error(), "headless") {
			t.Fatalf("visible UI probe %s was accepted: %v", mode, err)
		}
	}
}

func TestEveryGameModeDisablesBepInExConsole(t *testing.T) {
	for _, mode := range []string{"bootstrap", "server", "steam-menu", "steam-host", "steam-client", "steam-wait", "steam-online-test", "steam-menu-test"} {
		args := gameArguments(t.TempDir(), mode, false, false)
		found := false
		for index, value := range args {
			if value == "--enable-console" && index+1 < len(args) && args[index+1] == "false" {
				found = true
			}
		}
		if !found {
			t.Fatalf("mode %s can allocate a BepInEx console", mode)
		}
	}
}

func TestPlayerLaunchPreservesDisplayPreferences(t *testing.T) {
	for _, mode := range []string{"steam-menu", "steam-host", "steam-client", "steam-wait"} {
		for _, arg := range gameArguments(t.TempDir(), mode, false, false) {
			if strings.HasPrefix(arg, "-screen-") {
				t.Fatalf("%s overrides saved display preferences with %s", mode, arg)
			}
		}
	}
	args := strings.Join(gameArguments(t.TempDir(), "steam-menu-test", true, true), " ")
	if !strings.Contains(args, "-screen-fullscreen 0 -screen-width 1280 -screen-height 800") {
		t.Fatal("isolated UI tests lost their fixed display size")
	}
}
