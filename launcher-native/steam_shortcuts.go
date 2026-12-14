package main

import (
	"bytes"
	"encoding/binary"
	"errors"
	"hash/crc32"
	"path/filepath"
	"sort"
	"strconv"
	"strings"
)

const shortcutName = "Root Six Player"
const shortcutFlag = "--steam-shortcut"
const shortcutsHeader = "\x00shortcuts\x00"

var errShortcutFormat = errors.New("Steam's shortcuts file has an unsupported format")
var errShortcutConflict = errors.New("an existing Steam shortcut has the same name, launcher or ID. Check its properties in Steam")

type steamShortcut struct {
	exe, options string
}

func quotePath(path string) string { return "\"" + path + "\"" }

// A non-Steam game's Library ID is separate from Root's Steamworks AppID.
func (s steamShortcut) id() uint32 {
	return crc32.ChecksumIEEE([]byte(quotePath(s.exe)+shortcutName)) | 0x80000000
}

func (s steamShortcut) encode(index int, icon string) []byte {
	var b bytes.Buffer
	writeString := func(key, value string) {
		b.WriteString("\x01" + key + "\x00" + value + "\x00")
	}
	writeNumber := func(key string, value uint32) {
		b.WriteString("\x02" + key + "\x00")
		b.Write(binary.LittleEndian.AppendUint32(nil, value))
	}
	b.WriteString("\x00" + strconv.Itoa(index) + "\x00")
	writeNumber("appid", s.id())
	writeString("AppName", shortcutName)
	writeString("Exe", quotePath(s.exe))
	writeString("StartDir", quotePath(filepath.Dir(s.exe)))
	writeString("icon", icon)
	writeString("ShortcutPath", "")
	writeString("LaunchOptions", s.options)
	writeNumber("IsHidden", 0)
	writeNumber("AllowDesktopConfig", 1)
	writeNumber("AllowOverlay", 1)
	writeNumber("OpenVR", 0)
	writeNumber("Devkit", 0)
	writeString("DevkitGameID", "")
	writeNumber("DevkitOverrideAppID", 0)
	writeNumber("LastPlayTime", 0)
	writeString("FlatpakAppID", "")
	b.WriteString("\x00tags\x00\x08\x08")
	return b.Bytes()
}

// Keep the exact byte ranges of the fields we own. Steam can add fields,
// reorder them, and change their casing. Never reserialize a user's entries.
type shortcutField struct {
	start, end int
}

func (f shortcutField) text(data []byte) string { return string(data[f.start:f.end]) }

type shortcutReader struct {
	data []byte
	pos  int
}

func (r *shortcutReader) take(n int) bool {
	if n < 0 || len(r.data)-r.pos < n {
		return false
	}
	r.pos += n
	return true
}

func (r *shortcutReader) str() (string, error) {
	n := bytes.IndexByte(r.data[r.pos:], 0)
	if n < 0 {
		return "", errShortcutFormat
	}
	start := r.pos
	r.pos += n + 1
	return string(r.data[start : start+n]), nil
}

func (r *shortcutReader) object(fields map[string]shortcutField) error {
	for r.take(1) {
		kind := r.data[r.pos-1]
		if kind == 8 {
			return nil
		}
		key, err := r.str()
		if err != nil {
			return err
		}
		start := r.pos
		switch kind {
		case 0: // tags, with no nested objects
			if fields == nil || r.object(nil) != nil {
				return errShortcutFormat
			}
		case 1:
			if _, err := r.str(); err != nil {
				return err
			}
		case 2, 3, 4, 6:
			if !r.take(4) {
				return errShortcutFormat
			}
		case 7:
			if !r.take(8) {
				return errShortcutFormat
			}
		default:
			return errShortcutFormat
		}
		if fields == nil {
			continue
		}
		key = strings.ToLower(key)
		switch key {
		case "appid", "appname", "exe", "startdir", "launchoptions", "icon":
			if _, duplicate := fields[key]; duplicate || key == "appid" && kind != 2 || key != "appid" && kind != 1 {
				return errShortcutFormat
			}
			end := r.pos
			if kind == 1 {
				end--
			}
			fields[key] = shortcutField{start, end}
		}
	}
	return errShortcutFormat
}

// A nil file means the profile has never added a shortcut. An existing empty
// file might be in the middle of a Steam save and must not be replaced.
func (s steamShortcut) merge(data []byte, grid steamGrid) ([]byte, uint32, error) {
	if data == nil {
		data = []byte(shortcutsHeader + "\x08\x08")
	}
	if !bytes.HasPrefix(data, []byte(shortcutsHeader)) {
		return nil, 0, errShortcutFormat
	}
	r := shortcutReader{data, len(shortcutsHeader)}
	next := 0
	ids := make(map[uint32]bool)
	indices := make(map[int]bool)
	var owned map[string]shortcutField
	id := s.id()
	for r.pos < len(data) && data[r.pos] == 0 {
		r.pos++
		key, err := r.str()
		index, parseErr := strconv.Atoi(key)
		if err != nil || parseErr != nil || index < 0 || index > 1<<30 || key != strconv.Itoa(index) || indices[index] {
			return nil, 0, errShortcutFormat
		}
		indices[index] = true
		next = max(next, index+1)
		fields := make(map[string]shortcutField)
		if err := r.object(fields); err != nil {
			return nil, 0, err
		}
		var current uint32
		if field, ok := fields["appid"]; ok {
			current = binary.LittleEndian.Uint32(data[field.start:field.end])
			if ids[current] {
				return nil, 0, errShortcutConflict
			}
			ids[current] = true
		}
		sameName := strings.EqualFold(fields["appname"].text(data), shortcutName)
		sameTarget := strings.Trim(fields["exe"].text(data), "\"") == s.exe
		if !sameName && !sameTarget {
			continue
		}
		if owned != nil || current < 1<<31 || fields["launchoptions"].text(data) != s.options {
			return nil, 0, errShortcutConflict
		}
		owned, id = fields, current
	}
	if !bytes.Equal(data[r.pos:], []byte{8, 8}) {
		return nil, 0, errShortcutFormat
	}
	if owned == nil {
		if ids[id] {
			return nil, 0, errShortcutConflict
		}
		result := append(bytes.Clone(data[:r.pos]), s.encode(next, grid.icon(id))...)
		return append(result, 8, 8), id, nil
	}
	exe, dir := owned["exe"], owned["startdir"]
	old := strings.Trim(exe.text(data), "\"")
	type edit struct {
		shortcutField
		value string
	}
	var edits []edit
	if old != s.exe {
		if old == "" || strings.Trim(dir.text(data), "\"") != filepath.Dir(old) {
			return nil, 0, errShortcutConflict
		}
		edits = append(edits, edit{exe, quotePath(s.exe)}, edit{dir, quotePath(filepath.Dir(s.exe))})
	}
	if icon, present := owned["icon"]; !present {
		pos := exe.end + 1
		edits = append(edits, edit{shortcutField{pos, pos}, "\x01icon\x00" + grid.icon(id) + "\x00"})
	} else if icon.text(data) == "" {
		edits = append(edits, edit{icon, grid.icon(id)})
	}
	if len(edits) == 0 {
		return data, id, nil
	}
	// Steam can reorder fields. Preserve the original ID, tags and custom icon.
	sort.Slice(edits, func(i, j int) bool { return edits[i].start < edits[j].start })
	var result bytes.Buffer
	pos := 0
	for _, change := range edits {
		result.Write(data[pos:change.start])
		result.WriteString(change.value)
		pos = change.end
	}
	result.Write(data[pos:])
	return result.Bytes(), id, nil
}
