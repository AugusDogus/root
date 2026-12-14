#!/usr/bin/env python3
"""Drive both packaged launchers against disposable Steam clients on a private display."""
from contextlib import contextmanager
import hashlib
import json
import os
from pathlib import Path
import shutil
import struct
import subprocess
import sys
import tempfile
import time
import zlib

from appimage_package import appimage_name
from native_window import require_virtual_display
from windows_installer import installer_name
from windows_launcher import PROJECT, windows_path
from steam import BUILD, VERSION, discover, proton_paths
from test_budget import require_test_budget


def wait_file(path):
    deadline = time.monotonic() + 12
    while time.monotonic() < deadline:
        if path.is_file() and path.stat().st_size:
            return path.read_bytes()
        time.sleep(.1)
    raise TimeoutError(f'The Steam fixture did not write {path.name}')


@contextmanager
def test_process(command, env, **kwargs):
    process = subprocess.Popen(command, env=env, **kwargs)
    try:
        yield process
    finally:
        if process.poll() is None:
            process.kill()
            process.wait(timeout=5)


def launcher_window(platform):
    result = subprocess.run(['xdotool', 'search', '--onlyvisible', '--name',
                             '^Root Six Player$' if platform == 'windows' else ''],
                            text=True, capture_output=True, timeout=5)
    for window in result.stdout.split():
        geometry = subprocess.check_output(['xdotool', 'getwindowgeometry', '--shell', window], text=True)
        fields = dict(line.split('=', 1) for line in geometry.splitlines() if '=' in line)
        if 800 <= int(fields['WIDTH']) <= 860 and 540 <= int(fields['HEIGHT']) <= 615:
            return window
    return None


def wait_for_focus(window, capture, diamonds):
    from PIL import Image

    # Wine can accept X focus before the prompt receives keyboard events.
    # Verify both gold markers on the 800 x 540 client before pressing Enter.
    deadline = time.monotonic() + 5
    while time.monotonic() < deadline:
        subprocess.run(['import', '-window', window, '-limit', 'thread', '1', str(capture)],
                       check=True, timeout=8)
        with Image.open(capture) as frame:
            pixels = frame.convert('RGB')
            if all(pixels.getpixel((x, 474)) == (255, 207, 100) for x in diamonds):
                return
        time.sleep(.1)
    raise TimeoutError(f'{capture.name}: expected keyboard focus markers at {diamonds}')


def prompt(process, platform, output):
    deadline = time.monotonic() + 15
    while time.monotonic() < deadline and process.poll() is None:
        if window := launcher_window(platform):
            subprocess.run(['xdotool', 'windowfocus', '--sync', window], check=True, timeout=5)
            wait_for_focus(window, output / f'{platform}-restart.png', (143, 333))
            subprocess.run(['xdotool', 'key', 'Tab'], check=True, timeout=5)
            wait_for_focus(window, output / f'{platform}-selected.png', (399, 657))
            subprocess.run(['xdotool', 'key', 'Return'], check=True, timeout=5)
            return
        time.sleep(.1)
    raise RuntimeError(f'{platform}: no Steam restart prompt appeared')


def check_shortcut_launch(command, env, output, platform):
    # Launch exactly the generated options, adding only the offline flag.
    # The fake game must reach build validation without reentering setup.
    log = output / f'{platform}-build-check.log'
    with log.open('wb') as stream, test_process([*command, '--no-update'], env, stderr=stream) as child:
        if platform == 'windows':
            deadline = time.monotonic() + 12
            while child.poll() is None and time.monotonic() < deadline:
                if b'this mod needs Root Steam build' in log.read_bytes():
                    found = subprocess.run(['xdotool', 'search', '--onlyvisible', '--name', '^Root Six Player$'],
                                           text=True, capture_output=True, timeout=5)
                    windows = found.stdout.split()
                    if len(windows) == 1:
                        subprocess.run(['xdotool', 'windowfocus', '--sync', windows[0], 'key', 'Return'],
                                       check=True, timeout=5)
                        break
                time.sleep(.1)
        assert child.wait(timeout=10) != 0 and b'this mod needs Root Steam build' in log.read_bytes()


def check_game_handoff(command, env, output, platform, steam, data):
    # A prepared installation with inert bindings. The stand-in blocks until
    # we release it, so launching a process cannot be mistaken for a ready menu.
    manifest = steam / 'steamapps/appmanifest_965580.acf'
    manifest.write_text(f'"appid" "965580" "buildid" "{BUILD}" "installdir" "Root"')
    stub = steam / ('steam.exe' if platform == 'windows' else 'steam')
    for role in ('host', 'client'):
        game = data / role / 'game'
        for relative in ('plugins/EngineProbe.dll', 'interop/tuber-canis.dll'):
            path = game / 'BepInEx' / relative
            path.parent.mkdir(parents=True)
            path.write_bytes(b'fixture')
        (game.parent / 'bindings-ready').touch()
        shutil.copy2(stub, game / 'Root.exe')
    (data / 'prepared.json').write_text(json.dumps({
        'build': BUILD, 'version': VERSION, 'plugin_sha256': hashlib.sha256(b'fixture').hexdigest()
    }))
    client = data / 'client'
    stand_in = client / 'game'
    if platform == 'linux':
        common = steam / 'steamapps/common'
        (common / 'Proton - Experimental').mkdir()
        (common / 'Proton - Experimental/proton').touch()
        stand_in = common / 'SteamLinuxRuntime_4'
        stand_in.mkdir()
        shutil.copy2(stub, stand_in / '_v2-entry-point')
    (stand_in / 'fixture').touch()
    marker = client / 'native-menu-ready'
    marker.write_text('stale')
    with test_process([*command, '--no-update'], env) as launcher:
        try:
            wait_file(stand_in / 'ready')
            assert not marker.exists(), 'previous menu marker was reused'
            time.sleep(1)
            window = launcher_window(platform)
            assert window, f'{platform}: progress window vanished while the game was still loading'
            subprocess.run(['import', '-window', window, '-limit', 'thread', '1',
                            str(output / f'{platform}-opening.png')], check=True, timeout=8)
            marker.write_text('ready')
            deadline = time.monotonic() + 5
            while launcher_window(platform) and time.monotonic() < deadline:
                time.sleep(.1)
            assert not launcher_window(platform), f'{platform}: progress covered the ready menu'
            assert launcher.poll() is None, 'Steam session ended before the game closed'
        finally:
            (stand_in / 'shutdown').touch()
        assert launcher.wait(timeout=10) == 0
    print(f'{platform}: progress stayed visible until the menu, then the Steam session outlived it', flush=True)


def check(platform, home, output):
    steam = home / '.local/share/Steam'
    game = steam / 'steamapps/common/Root'
    profile = steam / 'userdata/42/config'
    for folder in (profile, steam / 'config', game / 'Root_Data/il2cpp_data/Metadata'):
        folder.mkdir(parents=True)
    (steam / 'config/loginusers.vdf').write_text('"users" { "76561197960265770" { "MostRecent" "1" } }')
    shortcuts = profile / 'shortcuts.vdf'
    before = b'\x00shortcuts\x00\x000\x00\x01appname\x00Other game\x00\x01exe\x00demo\x00\x08\x08\x08'
    shortcuts.write_bytes(before)
    (profile / 'localconfig.vdf').write_bytes(b'unchanged')
    # Deliberately unsupported build and inert files. Never start a game.
    (steam / 'steamapps/appmanifest_965580.acf').write_text('"appid" "965580" "buildid" "1" "installdir" "Root"')
    for file in ('Root.exe', 'GameAssembly.dll', 'Root_Data/il2cpp_data/Metadata/global-metadata.dat'):
        (game / file).write_bytes(b'fixture')
    (steam / 'fixture').touch()
    windows = platform == 'windows'
    stub = steam / ('steam.exe' if windows else 'steam')
    flags = ['-ldflags', '-H=windowsgui'] if windows else []
    subprocess.run(['go', 'build', '-p', '1', *flags, '-o', stub, './tools/steam-shortcut-fixture/main.go'],
                   check=True, cwd=PROJECT, env=dict(os.environ, GOOS=platform, GOARCH='amd64', CGO_ENABLED='0'))
    env = dict(HOME=str(home), XDG_DATA_HOME=str(home / '.local/share'), XDG_CONFIG_HOME=str(home / '.config'),
               DISPLAY=os.environ['DISPLAY'], XAUTHORITY=os.environ['XAUTHORITY'], HTTPS_PROXY='http://127.0.0.1:1',
               PATH='/usr/bin:/bin', LANG='C.UTF-8')
    if windows:
        # Use Proton's Wine directly. Its normal game runner would inject a
        # built-in steam.exe in place of our fixture. This prefix is new.
        proton, _ = proton_paths(discover())
        wine = proton / 'files/bin/wine'
        prefix = home / 'prefix'
        env.update(WINEPREFIX=str(prefix), WINEDLLOVERRIDES='winemenubuilder.exe=d;steam.exe=n;winealsa.drv=d;winepulse.drv=d',
                   WINEDEBUG='-all', PULSE_SERVER='unix:' + str(home / 'no-audio'))
        installer = PROJECT / 'dist' / installer_name(VERSION)
        subprocess.run([wine, windows_path(installer), '/S'], env=env, check=True, timeout=120)
        steam = steam.rename(prefix / 'drive_c/Test Steam')
        profile = steam / 'userdata/42/config'
        shortcuts = profile / 'shortcuts.vdf'
        subprocess.run([wine, 'reg.exe', 'add', r'HKCU\Software\Valve\Steam', '/v', 'SteamPath', '/d',
                        r'C:\Test Steam', '/f'], env=env, check=True, timeout=30)
        installed, = (prefix / 'drive_c/users').glob('*/AppData/Local/Programs/Root Six Player/RootSixPlayer.exe')
        target = 'C:\\' + str(installed.relative_to(prefix / 'drive_c')).replace('/', '\\')
        data = installed.parents[2] / 'RootSixPlayer'
        launch = [wine, target]
        client = [wine, r'C:\Test Steam\steam.exe', '--wait']
        options = '--steam-shortcut'
    else:
        # The only Steam on this PATH is the test double. AppRun uses dirname.
        (steam / 'dirname').symlink_to(shutil.which('dirname'))
        env['PATH'] = str(steam)
        image = home / 'Root Six Player.AppImage'
        shutil.copy2(PROJECT / 'dist' / appimage_name(VERSION), image)
        target = str(image)
        data = home / '.local/share/root-six-player'
        launch = [image, '--appimage-extract-and-run']
        client = [stub, '--wait']
        options = '--appimage-extract-and-run --steam-shortcut'

    print(f'{platform}: starting fixture', flush=True)
    with test_process(client, env) as fixture:
        wait_file(steam / 'ready')
        with test_process(launch, env) as launcher:
            prompt(launcher, platform, output)
            assert launcher.wait(timeout=15) == 0
        assert fixture.wait(timeout=5) == 0 and (steam / 'shutdown').read_bytes() == b'-shutdown'
    quoted = f'"{target}"'.encode()
    app_id = zlib.crc32(quoted + b'Root Six Player') | 0x80000000
    url = f'steam://rungameid/{(app_id << 32) | 0x02000000}'.encode()
    assert wait_file(steam / 'launch') == url
    result = shortcuts.read_bytes()
    assert result.startswith(before[:-2]) and result.count(b'Root Six Player\x00') == 1
    assert b'\x02appid\x00' + struct.pack('<I', app_id) in result
    assert b'\x01Exe\x00' + quoted + b'\x00' in result
    directory = target.rsplit('\\' if windows else '/', 1)[0]
    assert b'\x01StartDir\x00"' + directory.encode() + b'"\x00' in result
    assert b'\x01LaunchOptions\x00' + options.encode() + b'\x00' in result
    assert b'\x02AllowOverlay\x00\x01\x00\x00\x00' in result
    grid = profile / 'grid'
    artwork = PROJECT / 'launcher-native/artwork/steam'
    for suffix, source in [('p.jpg', 'portrait.jpg'), ('.jpg', 'landscape.jpg'),
                           ('_hero.jpg', 'hero.jpg'), ('_logo.png', 'logo.png'), ('_icon.png', 'icon.png')]:
        assert (grid / f'{app_id}{suffix}').read_bytes() == (artwork / source).read_bytes()
    icon = grid / f'{app_id}_icon.png'
    icon_path = str(icon)
    if windows:
        icon_path = 'C:\\' + str(icon.relative_to(prefix / 'drive_c')).replace('/', '\\')
    assert b'\x01icon\x00' + icon_path.encode() + b'\x00' in result
    assert (profile / 'localconfig.vdf').read_bytes() == b'unchanged'
    assert (data / 'steam-shortcuts-42.bak').read_bytes() == before

    def repeat():
        (steam / 'launch').unlink()
        subprocess.run(launch, env=env, check=True, timeout=25)
        assert wait_file(steam / 'launch') == url and shortcuts.read_bytes() == result

    repeat()
    (steam / 'ready').unlink()
    (steam / 'shutdown').unlink()
    with test_process(client, env) as fixture:
        wait_file(steam / 'ready')
        repeat()
        assert fixture.poll() is None and not (steam / 'shutdown').exists()
        (steam / 'shutdown').touch()
        assert fixture.wait(timeout=5) == 0

    (steam / 'launch').unlink()
    shortcut = [*launch, '--steam-shortcut']
    check_shortcut_launch(shortcut, env, output, platform)
    check_game_handoff(shortcut, env, output, platform, steam, data)
    assert not (steam / 'launch').exists() and shortcuts.read_bytes() == result
    if windows:
        subprocess.run([proton / 'files/bin/wineserver', '-w'], env=env, timeout=30, check=True)
    print(f'{platform}: prompt, shutdown, backup, artwork, repeat launches and shortcut mode passed', flush=True)


def main():
    require_test_budget()
    output = Path(os.environ['ROOT_TEST_RUN_DIR'])
    if sys.argv[1:] != ['--isolated']:
        # The Linux launcher refuses to restart a different Steam client.
        # Keep desktop processes out of the fixture's /proc and allow writes
        # only in the disposable run directory and private temporary storage.
        env = {k: v for k, v in os.environ.items() if k not in ('DISPLAY', 'WAYLAND_DISPLAY', 'WAYLAND_SOCKET')}
        env.update(GOCACHE='/tmp/go-cache', TMPDIR='/tmp')
        subprocess.run(['bwrap', '--ro-bind', '/', '/', '--bind', output, output, '--tmpfs', '/tmp',
                        '--dir', '/tmp/.X11-unix', '--dev', '/dev', '--unshare-pid', '--proc', '/proc',
                        '--unshare-net', '--die-with-parent', 'xvfb-run', '--auto-servernum',
                        '--server-args=-screen 0 1280x800x24 -nolisten tcp -extension GLX',
                        sys.executable, __file__, '--isolated'], check=True, env=env, timeout=300)
        return
    require_virtual_display()
    for platform in ('linux', 'windows'):
        with tempfile.TemporaryDirectory(dir=output, prefix=platform + '-') as home:
            check(platform, Path(home), output)


if __name__ == '__main__':
    main()
