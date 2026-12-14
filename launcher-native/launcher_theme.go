package main

import (
	"bytes"
	"crypto/sha256"
	"embed"
	"fmt"
	"image"
	_ "image/jpeg"
	_ "image/png"
	"io"
	"log"
	"os"
	"path/filepath"

	"golang.org/x/image/font/gofont/goregular"
	"golang.org/x/image/font/opentype"
)

//go:embed artwork/steam artwork/launcher
var launcherArtwork embed.FS

type launcherTheme struct {
	scene     launcherScene
	forest    image.Image
	cover     image.Image
	logo      image.Image
	ribbon    image.Image
	paper     image.Image
	direct    image.Image
	add       image.Image
	font      *opentype.Font
	lettering *menuLettering
}

// Root build 22238765 stores its original Baskerville font directly in this
// serialized file. Verify the exact font bytes before parsing; unsupported
// builds use the bundled Go font. No game artwork or fonts enter our packages.
func rootMenuFont(game string) (*opentype.Font, error) {
	file, err := os.Open(filepath.Join(game, "Root_Data", "resources.assets"))
	if err != nil {
		return nil, err
	}
	defer file.Close()
	data := make([]byte, 118812)
	if _, err := file.ReadAt(data, 29078616); err != nil {
		return nil, err
	}
	if fmt.Sprintf("%x", sha256.Sum256(data)) != "e3d88f10fbc3fd8e80b3c27fcb6465a267c4e5cb297b83ee7656b8a7a68513b1" {
		return nil, fmt.Errorf("installed Root menu font does not match supported build %s", GameBuild)
	}
	return opentype.Parse(data)
}

func loadLauncherTheme(game, steam string) launcherTheme {
	face, err := rootMenuFont(game)
	if err != nil {
		log.Print("Using fallback launcher font: ", err)
		// This constant font is shipped by x/image and covered by its license.
		face, err = opentype.Parse(goregular.TTF)
		if err != nil {
			panic("invalid bundled Go font")
		}
	}
	cache := filepath.Join(steam, "appcache", "librarycache")
	lettering, err := rootLettering(game)
	if err != nil {
		log.Print("Using body font for launcher headings: ", err)
	}
	logo := cachedRootArt(cache, "logo.png")
	var ribbon image.Image
	if logo != nil {
		ribbon = bundledImage("launcher/ribbon.png")
	} else {
		// The shortcut logo already includes the Six Player ribbon.
		logo = bundledImage("steam/logo.png")
	}
	return launcherTheme{
		font:      face,
		lettering: lettering,
		forest:    cachedRootArt(cache, "library_hero.jpg"),
		cover:     bundledImage("launcher/woodland.jpg"),
		logo:      logo,
		ribbon:    ribbon,
		paper:     bundledImage("launcher/paper.png"),
		direct:    bundledImage("launcher/direct.png"),
		add:       bundledImage("launcher/add.png"),
	}
}

func bundledImage(name string) image.Image {
	data, err := launcherArtwork.ReadFile("artwork/" + name)
	if err == nil {
		var pic image.Image
		pic, _, err = image.Decode(bytes.NewReader(data))
		if err == nil {
			return pic
		}
	}
	log.Printf("Could not load bundled artwork %s. Using plain launcher controls: %v", name, err)
	return nil
}

func cachedRootArt(cache, name string) image.Image {
	paths := []string{filepath.Join(cache, AppID, name), filepath.Join(cache, AppID+"_"+name)}
	// Current Steam versions put artwork under a content-hash directory.
	matches, _ := filepath.Glob(filepath.Join(cache, AppID, "*", name))
	paths = append(paths, matches...)
	for _, path := range paths {
		art, err := readLauncherImage(path)
		if err == nil {
			return art
		}
	}
	return nil
}

func readLauncherImage(path string) (image.Image, error) {
	file, err := os.Open(path)
	if err != nil {
		return nil, err
	}
	defer file.Close()
	config, _, err := image.DecodeConfig(io.LimitReader(file, 16<<20))
	if err != nil {
		return nil, err
	}
	if config.Width < 1 || config.Height < 1 || config.Width > 4096 || config.Height > 4096 {
		return nil, fmt.Errorf("launcher artwork exceeds 4096 pixels")
	}
	if _, err = file.Seek(0, io.SeekStart); err != nil {
		return nil, err
	}
	art, _, err := image.Decode(io.LimitReader(file, 16<<20))
	return art, err
}
