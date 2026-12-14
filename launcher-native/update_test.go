package main

import (
	"context"
	"encoding/binary"
	"encoding/json"
	"fmt"
	"io"
	"net/http"
	"os"
	"path/filepath"
	"slices"
	"strings"
	"testing"
)

type updateTransport func(*http.Request) (*http.Response, error)

func (transport updateTransport) RoundTrip(request *http.Request) (*http.Response, error) {
	return transport(request)
}

func updateFixture(t *testing.T, platform string) (*http.Client, map[string]string, string) {
	t.Helper()
	name := "RootSixPlayer-0.9.0-Setup.exe"
	payload := []byte("MZ new Windows launcher")
	if platform == "linux" {
		name = "RootSixPlayer-0.9.0-x86_64.AppImage"
		payload = appImageFixture("new Linux launcher")
	}
	base := "https://github.com/" + releaseRepository + "/releases/download/v0.9.0/"
	sums := prepareDigest(payload) + "  " + name + "\n"
	release := launcherRelease{Tag: "v0.9.0", Assets: []releaseAsset{
		{Name: name, URL: base + name, Size: int64(len(payload))},
		{Name: "SHA256SUMS", URL: base + "SHA256SUMS", Size: int64(len(sums))},
	}}
	metadata, err := json.Marshal(release)
	if err != nil {
		t.Fatal(err)
	}
	responses := map[string]string{releaseAPI: string(metadata), base + name: string(payload), base + "SHA256SUMS": sums}
	client := &http.Client{Transport: updateTransport(func(request *http.Request) (*http.Response, error) {
		body, ok := responses[request.URL.String()]
		if !ok {
			return nil, fmt.Errorf("unexpected update request: %s", request.URL)
		}
		return &http.Response{StatusCode: 200, Body: io.NopCloser(strings.NewReader(body)), ContentLength: int64(len(body)), Header: make(http.Header)}, nil
	})}
	return client, responses, base + name
}

func TestWindowsUpdateStagesInstallerWithoutExecutableCache(t *testing.T) {
	client, responses, url := updateFixture(t, "windows")
	data := t.TempDir()
	var messages []string
	path, err := fetchLauncherUpdate(context.Background(), client, data, "0.7.5", "windows", func(message string) { messages = append(messages, message) })
	if err != nil {
		t.Fatal(err)
	}
	if path != filepath.Join(data, "launcher-updates", "RootSixPlayerSetup.exe") || len(messages) != 2 {
		t.Fatalf("unexpected installer: %s, %v", path, messages)
	}
	contents, err := os.ReadFile(path)
	if err != nil || string(contents) != responses[url] {
		t.Fatal("verified installer was not staged")
	}
	entries, err := os.ReadDir(filepath.Dir(path))
	if err != nil || len(entries) != 1 {
		t.Fatalf("update created an executable cache or left partial files: %v, %v", entries, err)
	}
}

func TestFailedDownloadPreservesPreviousInstaller(t *testing.T) {
	client, responses, url := updateFixture(t, "windows")
	data := t.TempDir()
	previous := filepath.Join(data, "launcher-updates", "RootSixPlayerSetup.exe")
	prepareTestWrite(t, previous, []byte("previous installer"))
	responses[url] = "damaged"
	if _, err := fetchLauncherUpdate(context.Background(), client, data, "0.7.5", "windows", func(string) {}); err == nil {
		t.Fatal("damaged download was accepted")
	}
	contents, err := os.ReadFile(previous)
	if err != nil || string(contents) != "previous installer" {
		t.Fatal("previous installer was lost")
	}
	partial, err := filepath.Glob(filepath.Join(data, "launcher-updates", ".download-*"))
	if err != nil || len(partial) != 0 {
		t.Fatalf("partial download remained: %v, %v", partial, err)
	}
}

func TestUpdateReportsMeasuredProgressAndRejectsShortFiles(t *testing.T) {
	client, responses, url := updateFixture(t, "windows")
	var release launcherRelease
	if err := json.Unmarshal([]byte(responses[releaseAPI]), &release); err != nil {
		t.Fatal(err)
	}
	payload := strings.Repeat("game", 1<<18)
	responses[url] = payload
	sums := prepareDigest([]byte(payload)) + "  " + release.Assets[0].Name + "\n"
	responses[release.Assets[1].URL] = sums
	for _, extra := range []int64{0, 1} {
		release.Assets[0].Size = int64(len(payload)) + extra
		metadata, err := json.Marshal(release)
		if err != nil {
			t.Fatal(err)
		}
		responses[releaseAPI] = string(metadata)
		var messages []string
		path, err := fetchLauncherUpdate(context.Background(), client, t.TempDir(), "0.7.7", "windows",
			func(message string) { messages = append(messages, message) })
		if extra != 0 {
			if err == nil || path != "" || strings.HasPrefix(messages[len(messages)-1], "Installing") {
				t.Fatal("updater installed a shorter file than advertised")
			}
			continue
		}
		if err != nil || path == "" || len(messages) < 4 || len(messages) > 21 {
			t.Fatalf("expected a bounded set of download updates: %v, %v", messages, err)
		}
		last := 0
		for _, message := range messages[1 : len(messages)-1] {
			var percent int
			if _, err := fmt.Sscanf(message, "Downloading Root Six Player 0.9.0 (%d%%)", &percent); err != nil ||
				percent <= last || percent >= 100 {
				t.Fatalf("invalid download progress: %v", messages)
			}
			last = percent
		}
	}
}

func TestCurrentAndOlderReleasesAreNotDownloaded(t *testing.T) {
	for _, current := range []string{"0.9.0", "0.10.0", "1.0.0"} {
		client, responses, url := updateFixture(t, "windows")
		delete(responses, url)
		path, err := fetchLauncherUpdate(context.Background(), client, t.TempDir(), current, "windows", func(string) {})
		if err != nil || path != "" {
			t.Fatalf("version %s must not downgrade: %s, %v", current, path, err)
		}
	}
}

func TestUpdateRejectsUntrustedReleaseMetadata(t *testing.T) {
	for _, mutate := range []func(*launcherRelease){
		func(release *launcherRelease) { release.Tag = "v../../bad" },
		func(release *launcherRelease) { release.Draft = true },
		func(release *launcherRelease) { release.Prerelease = true },
		func(release *launcherRelease) { release.Assets[0].URL = "https://example.com/payload.exe" },
		func(release *launcherRelease) { release.Assets[0].Size = maxUpdateSize + 1 },
		func(release *launcherRelease) { release.Assets = append(release.Assets, release.Assets[0]) },
	} {
		client, responses, _ := updateFixture(t, "windows")
		var release launcherRelease
		if err := json.Unmarshal([]byte(responses[releaseAPI]), &release); err != nil {
			t.Fatal(err)
		}
		mutate(&release)
		encoded, err := json.Marshal(release)
		if err != nil {
			t.Fatal(err)
		}
		responses[releaseAPI] = string(encoded)
		if _, err := fetchLauncherUpdate(context.Background(), client, t.TempDir(), "0.7.3", "windows", func(string) {}); err == nil {
			t.Fatal("untrusted metadata was accepted")
		}
	}
}

func TestUpdateRedirectsStayOnGitHubHTTPS(t *testing.T) {
	client := updateHTTPClient()
	for _, url := range []string{"http://github.com/file", "https://example.com/file", "https://user@github.com/file"} {
		request, err := http.NewRequest(http.MethodGet, url, nil)
		if err != nil {
			t.Fatal(err)
		}
		if err := client.CheckRedirect(request, nil); err == nil {
			t.Fatalf("unsafe redirect was accepted: %s", url)
		}
	}
}

func TestUpdateChecksumRejectsAmbiguousRecords(t *testing.T) {
	sum := strings.Repeat("a", 64) + "  RootSixPlayer.exe\n"
	for _, content := range []string{"", "xyz  RootSixPlayer.exe", sum + sum} {
		if _, err := releaseChecksum(content, "RootSixPlayer.exe"); err == nil {
			t.Fatal("missing or ambiguous checksum was accepted")
		}
	}
}

func TestDiscoveryAllowsUpdateBeforeBuildCompatibilityCheck(t *testing.T) {
	inst := prepareTestGame(t)
	manifest := filepath.Join(filepath.Dir(filepath.Dir(inst.Game)), "appmanifest_"+AppID+".acf")
	prepareTestWrite(t, manifest, []byte(`"appid" "965580" "buildid" "future-build" "installdir" "Root"`))
	if err := validateInstalledGame(inst.Game, ""); err != nil {
		t.Fatal(err)
	}
	if err := validateGame(inst.Game); err == nil {
		t.Fatal("a future game build must still fail preparation validation")
	}
}

func TestUnavailableReleaseKeepsInstalledLauncherUsable(t *testing.T) {
	for _, status := range []int{404, 403, 500} {
		client := &http.Client{Transport: updateTransport(func(*http.Request) (*http.Response, error) {
			return &http.Response{StatusCode: status, Body: io.NopCloser(strings.NewReader("unavailable"))}, nil
		})}
		var messages []string
		path, err := launcherUpdateWithClient(context.Background(), client, t.TempDir(), func(message string) { messages = append(messages, message) })
		if err != nil || path != "" || messages[len(messages)-1] != "Update unavailable. Opening the installed version." {
			t.Fatalf("HTTP %d blocked startup: %s, %v, %v", status, path, err, messages)
		}
	}
}

func TestOldExecutableCacheIsIgnored(t *testing.T) {
	data := t.TempDir()
	prepareTestWrite(t, filepath.Join(data, "launcher-updates", "current.json"), []byte("obsolete cache"))
	checked := false
	client := &http.Client{Transport: updateTransport(func(*http.Request) (*http.Response, error) {
		checked = true
		return nil, fmt.Errorf("offline")
	})}
	got, err := launcherUpdateWithClient(context.Background(), client, data, func(string) {})
	if err != nil || got != "" || !checked {
		t.Fatalf("old cache intercepted startup: %s, %v", got, err)
	}
}

func TestInstallerHandoffWaitsForParent(t *testing.T) {
	command := launcherHandoff{executable: "setup.exe"}.command("windows", 123, []string{"--game", "Root"})
	expected := []string{"setup.exe", "/S", "/UPDATE", "/PARENT=123"}
	if strings.Join(command.Args, "|") != strings.Join(expected, "|") {
		t.Fatalf("installer must receive installer flags and parent PID: %v", command.Args)
	}
	command = launcherHandoff{executable: "Root.AppImage"}.command("linux", 123, []string{"--game", "Root"})
	if strings.Join(command.Args, "|") != "Root.AppImage|--game|Root" {
		t.Fatal(command.Args)
	}
}

func TestSteamUpdateKeepsOnlyVerifiedGame(t *testing.T) {
	handoff := launcherHandoff{executable: "update", steamGame: "/Steam Library/Root/Root.exe"}
	launcherFlags := []string{"--steam", "--"}
	linux := handoff.command("linux", 123, launcherFlags)
	if strings.Join(linux.Args, "|") != "update|--steam|--|"+handoff.steamGame {
		t.Fatal(linux.Args)
	}
	windows := handoff.command("windows", 123, launcherFlags)
	if strings.Join(windows.Args, "|") != "update|/S|/UPDATE|/PARENT=123" ||
		!slices.Contains(windows.Env, steamUpdateGame+"="+handoff.steamGame) {
		t.Fatal("Setup lost the Steam launch or received launcher arguments")
	}
}

func appImageFixture(extra string) []byte {
	header := make([]byte, 64)
	copy(header, "\x7fELF\x02\x01\x01")
	copy(header[8:], "AI\x02")
	binary.LittleEndian.PutUint16(header[18:], 62)
	return append(header, extra...)
}
