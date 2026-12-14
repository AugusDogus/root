package main

import (
	"embed"
	"errors"
	"fmt"
	"os"
	"path/filepath"
	"strconv"
	"strings"
)

//go:embed artwork/steam
var steamArtwork embed.FS

// Steam names grid files with the unsigned 32-bit shortcut ID, not the
// 64-bit launch URL. The sidebar also needs an absolute path in shortcuts.vdf.
type steamGrid struct {
	dir      string
	existing map[string]string
}

func readSteamGrid(config string) (steamGrid, error) {
	grid := steamGrid{dir: filepath.Join(config, "grid"), existing: make(map[string]string)}
	info, err := os.Lstat(grid.dir)
	if errors.Is(err, os.ErrNotExist) {
		return grid, nil
	}
	if err != nil || !info.IsDir() || info.Mode()&os.ModeSymlink != 0 {
		return steamGrid{}, errors.New("Steam's grid folder is unavailable or linked elsewhere. Check the folder before adding Library artwork")
	}
	files, err := os.ReadDir(grid.dir)
	if err != nil {
		return steamGrid{}, err
	}
	for _, file := range files {
		name := file.Name()
		ext := filepath.Ext(name)
		switch strings.ToLower(ext) {
		case ".png", ".jpg", ".jpeg", ".webp", ".gif", ".ico", ".tga":
			// A different extension may be a player's own replacement.
			grid.existing[strings.ToLower(strings.TrimSuffix(name, ext))] = name
		}
	}
	return grid, nil
}

func (g steamGrid) icon(id uint32) string {
	stem := strconv.FormatUint(uint64(id), 10) + "_icon"
	name := g.existing[stem]
	if name == "" {
		name = stem + ".png"
	}
	return filepath.Join(g.dir, name)
}

type gridImage struct {
	source, path string
}

func (g steamGrid) missing(id uint32) []gridImage {
	var files []gridImage
	for _, asset := range [...]struct{ suffix, source string }{
		{"p", "portrait.jpg"}, {"", "landscape.jpg"}, {"_hero", "hero.jpg"},
		{"_logo", "logo.png"}, {"_icon", "icon.png"},
	} {
		stem := strconv.FormatUint(uint64(id), 10) + asset.suffix
		if g.existing[stem] == "" {
			files = append(files, gridImage{asset.source, filepath.Join(g.dir, stem+filepath.Ext(asset.source))})
		}
	}
	return files
}

func (f gridImage) install() error {
	content, err := steamArtwork.ReadFile("artwork/steam/" + f.source)
	if err != nil {
		return err
	}
	dir := filepath.Dir(f.path)
	if err := os.Mkdir(dir, 0700); err != nil && !errors.Is(err, os.ErrExist) {
		return err
	}
	if info, err := os.Lstat(dir); err != nil || !info.IsDir() || info.Mode()&os.ModeSymlink != 0 {
		return errors.New("Steam's artwork folder changed during setup")
	}
	// Even if a player adds a file after the preview, never replace it.
	out, err := os.OpenFile(f.path, os.O_WRONLY|os.O_CREATE|os.O_EXCL, 0600)
	if err != nil {
		return err
	}
	_, writeErr := out.Write(content)
	if err := errors.Join(writeErr, out.Close()); err != nil {
		return errors.Join(err, os.Remove(f.path))
	}
	return nil
}

func (p shortcutPlan) installArtwork() error {
	for _, file := range p.artwork {
		if err := file.install(); err != nil {
			return fmt.Errorf("could not add %s to the Steam Library. Check the grid folder and reopen the launcher: %w", file.source, err)
		}
	}
	return nil
}
