package main

import (
	"bytes"
	"errors"
	"io"
	"os"
	"path/filepath"
	"regexp"
	"slices"
	"strconv"
	"strings"
)

var (
	loginHeader = regexp.MustCompile("^\"(?i:users)\"\\s*\\{")
	loginID     = regexp.MustCompile("^\"([0-9]{17})\"\\s*\\{")
	loginField  = regexp.MustCompile("^" + vdfPairPattern.String())
	errProfile  = errors.New("could not identify a single Steam profile. Sign into Steam and try again")
)

// loginusers.vdf is text. Read account headers and the MostRecent flag only.
// Some clients omit the flag when a single profile has signed in.
func shortcutAccount(raw []byte) (string, error) {
	text := strings.TrimSpace(strings.TrimPrefix(string(raw), "\ufeff"))
	header := loginHeader.FindString(text)
	if header == "" {
		return "", errProfile
	}
	text = strings.TrimSpace(text[len(header):])
	const userBase = 0x0110000100000000
	var single, recent string
	seen := make(map[uint64]bool)
	for text != "}" {
		match := loginID.FindStringSubmatch(text)
		if match == nil {
			return "", errProfile
		}
		id, err := strconv.ParseUint(match[1], 10, 64)
		if err != nil || id <= userBase || id-userBase > 0xffffffff || seen[id] {
			return "", errProfile
		}
		seen[id] = true
		single = strconv.FormatUint(id-userBase, 10)
		hasRecent := false
		text = strings.TrimSpace(text[len(match[0]):])
		for !strings.HasPrefix(text, "}") {
			field := loginField.FindStringSubmatch(text)
			if field == nil {
				return "", errProfile
			}
			if strings.EqualFold(field[1], "MostRecent") {
				if hasRecent {
					return "", errProfile
				}
				hasRecent = true
				switch field[2] {
				case "1":
					if recent != "" {
						return "", errProfile
					}
					recent = single
				case "0":
				default:
					return "", errProfile
				}
			}
			text = strings.TrimSpace(text[len(field[0]):])
		}
		text = strings.TrimSpace(text[1:])
	}
	if recent != "" {
		return recent, nil
	}
	if len(seen) == 1 {
		return single, nil
	}
	return "", errProfile
}

func readSteamFile(path string, limit int64) ([]byte, error) {
	info, err := os.Lstat(path)
	if errors.Is(err, os.ErrNotExist) {
		return nil, nil
	}
	if err != nil || !info.Mode().IsRegular() || info.Size() > limit {
		return nil, errShortcutFormat
	}
	f, err := os.Open(path)
	if err != nil {
		return nil, errors.New("Steam's settings could not be opened")
	}
	defer f.Close()
	if opened, err := f.Stat(); err != nil || !os.SameFile(info, opened) {
		return nil, errShortcutFormat
	}
	b, err := io.ReadAll(io.LimitReader(f, limit+1))
	if err != nil || int64(len(b)) != info.Size() {
		return nil, errShortcutFormat
	}
	return b, nil
}

type shortcutPlan struct {
	steam, account, path string
	before, after        []byte
	id                   uint32
	gridIcon             string
	artwork              []gridImage
}

func (p shortcutPlan) changed() bool { return len(p.artwork) > 0 || !bytes.Equal(p.before, p.after) }

func shortcutLocation(root string) (string, string, error) {
	if dir, err := os.Lstat(filepath.Join(root, "config")); err != nil || !dir.IsDir() {
		return "", "", errProfile
	}
	login, err := readSteamFile(filepath.Join(root, "config", "loginusers.vdf"), 4<<20)
	if err != nil {
		return "", "", errProfile
	}
	account, err := shortcutAccount(login)
	if err != nil {
		return "", "", err
	}
	dir := root
	for _, component := range []string{"userdata", account, "config"} {
		dir = filepath.Join(dir, component)
		if info, err := os.Lstat(dir); err != nil || !info.IsDir() || info.Mode()&os.ModeSymlink != 0 {
			return "", "", errProfile
		}
	}
	return account, filepath.Join(dir, "shortcuts.vdf"), nil
}

const shortcutSizeLimit = 16 << 20

func (s steamShortcut) plan(inst Installation) (shortcutPlan, error) {
	account, path, err := shortcutLocation(inst.Steam)
	if err != nil {
		return shortcutPlan{}, err
	}
	before, err := readSteamFile(path, shortcutSizeLimit)
	if err != nil {
		return shortcutPlan{}, err
	}
	grid, err := readSteamGrid(filepath.Dir(path))
	if err != nil {
		return shortcutPlan{}, err
	}
	after, id, err := s.merge(before, grid)
	if err != nil {
		return shortcutPlan{}, err
	}
	if len(after) > shortcutSizeLimit {
		return shortcutPlan{}, errShortcutFormat
	}
	return shortcutPlan{
		steam: inst.Steam, account: account, path: path, before: before, after: after,
		id: id, gridIcon: grid.icon(id), artwork: grid.missing(id),
	}, nil
}

func (p shortcutPlan) install(data string, running func() (bool, error)) error {
	if !p.changed() {
		return nil
	}
	check := func() error {
		if live, err := running(); err != nil || live {
			return errors.New("Steam may still be running. Exit Steam and try again")
		}
		account, path, err := shortcutLocation(p.steam)
		if err != nil || account != p.account || path != p.path {
			return errProfile
		}
		now, err := readSteamFile(path, shortcutSizeLimit)
		if err != nil || (now == nil) != (p.before == nil) || !bytes.Equal(now, p.before) {
			return errors.New("Steam shortcuts changed during setup. Reopen the launcher to retry")
		}
		grid, err := readSteamGrid(filepath.Dir(path))
		if err != nil {
			return err
		}
		if grid.icon(p.id) != p.gridIcon || !slices.Equal(grid.missing(p.id), p.artwork) {
			return errors.New("Steam Library artwork changed during setup. Reopen the launcher to retry")
		}
		return nil
	}
	if err := check(); err != nil {
		return err
	}
	if bytes.Equal(p.before, p.after) {
		return p.installArtwork()
	}
	if p.before != nil {
		if err := atomicWrite(filepath.Join(data, "steam-shortcuts-"+p.account+".bak"), p.before, 0600); err != nil {
			return errors.New("could not back up Steam shortcuts. Check free space and permissions")
		}
	}
	if err := checkedWrite(p.path, p.after, 0600, check); err != nil {
		var fileErr *os.PathError
		var renameErr *os.LinkError
		if errors.As(err, &fileErr) || errors.As(err, &renameErr) {
			return errors.New("Steam shortcuts could not be saved. Exit Steam and check permissions before retrying")
		}
		return err
	}
	// Only add artwork once Steam's entry is safely in place. A later run
	// can fill any missing images without touching the shortcut or backup.
	return p.installArtwork()
}
