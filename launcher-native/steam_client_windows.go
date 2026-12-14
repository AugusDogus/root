package main

import (
	"errors"
	"path/filepath"
	"strings"
	"unsafe"

	"golang.org/x/sys/windows"
)

func steamExecutable(inst Installation) (string, error) {
	exe := filepath.Join(inst.Steam, "steam.exe")
	if !regularFile(exe) {
		return "", errors.New("steam.exe was not found in the Steam installation")
	}
	return exe, nil
}

func steamRunning(inst Installation) (bool, error) {
	snapshot, err := windows.CreateToolhelp32Snapshot(windows.TH32CS_SNAPPROCESS, 0)
	if err != nil {
		return false, err
	}
	defer windows.CloseHandle(snapshot)
	var entry windows.ProcessEntry32
	entry.Size = uint32(unsafe.Sizeof(entry))
	for err = windows.Process32First(snapshot, &entry); err == nil; err = windows.Process32Next(snapshot, &entry) {
		if !strings.EqualFold(windows.UTF16ToString(entry.ExeFile[:]), "steam.exe") {
			continue
		}
		process, openErr := windows.OpenProcess(windows.PROCESS_QUERY_LIMITED_INFORMATION, false, entry.ProcessID)
		if errors.Is(openErr, windows.ERROR_INVALID_PARAMETER) { // Exited since the snapshot.
			continue
		}
		if openErr != nil {
			return false, openErr
		}
		defer windows.CloseHandle(process)
		var buf [32768]uint16
		size := uint32(len(buf))
		if err := windows.QueryFullProcessImageName(process, 0, &buf[0], &size); err != nil {
			return false, err
		}
		if !strings.EqualFold(windows.UTF16ToString(buf[:size]), filepath.Join(inst.Steam, "steam.exe")) {
			return false, errors.New("a different Steam client may be running. Exit Steam before adding the shortcut")
		}
		return true, nil
	}
	if errors.Is(err, windows.ERROR_NO_MORE_FILES) {
		return false, nil
	}
	return false, err
}
