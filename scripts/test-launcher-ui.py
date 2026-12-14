#!/usr/bin/env python3
"""Build and capture the startup window on a private Xvfb display, without Root."""
import argparse
import os
from pathlib import Path
import subprocess
import sys
import time

PROJECT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(PROJECT / 'launcher'))
from native_window import require_virtual_display
from test_budget import require_test_budget


DEFAULT_SIZE = (800, 540)
# Leave room for the resampling filter below the moving diamond at 480 × 300.
STATUS_AREA = (120, 416, 680, 470)


def watch_window(window, file, size, previous=None):
    from PIL import Image, ImageChops, ImageStat
    deadline = time.monotonic() + 12
    candidate = None
    with Image.open(PROJECT / 'launcher-native/artwork/launcher/woodland.jpg') as cover:
        reference = cover.resize((800, round(800 * cover.height / cover.width)))
    while time.monotonic() < deadline:
        subprocess.run(['import', '-window', window, '-limit', 'thread', '1', str(file)], check=True, timeout=10)
        with Image.open(file) as image:
            if image.size == size:
                scale = min(image.width / DEFAULT_SIZE[0], image.height / DEFAULT_SIZE[1])
                x = (image.width - DEFAULT_SIZE[0] * scale) / 2
                y = (image.height - DEFAULT_SIZE[1] * scale) / 2
                frame = image.convert('RGB').crop((x, y, image.width - x, image.height - y)).resize(DEFAULT_SIZE)
                paper = frame.crop(STATUS_AREA)
                # X can report the new size while the old, clipped frame is
                # still visible. Check the Six Player logo, the six faces, both
                # paper margins and two successive, identical text regions.
                faces = (354, 20, 788, 362)
                diff = ImageChops.difference(frame.crop(faces), reference.crop(faces))
                logo = frame.crop((25, 104, 325, 175)).convert('L')
                ribbon = frame.crop((45, 204, 309, 228))

                def light(x):
                    return min(ImageStat.Stat(frame.crop((x, 423, x + 18, 459))).mean) > 160

                changed = previous is None or ImageChops.difference(paper, previous).getbbox()
                if (max(ImageStat.Stat(diff).mean) < 25 and sum(logo.histogram()[200:]) > 3500
                        and ImageStat.Stat(ribbon).mean[0] > 140 and light(95) and light(686)
                        and min(ImageStat.Stat(paper).stddev) > 12 and changed):
                    if candidate is not None and not ImageChops.difference(paper, candidate).getbbox():
                        return frame
                    candidate = paper
                else:
                    candidate = None
        time.sleep(0.12)
    raise TimeoutError(f'{file.name}: the launcher did not present the expected text and dimensions.')


def find_window(child, name):
    deadline = time.monotonic() + 10
    window = None
    while time.monotonic() < deadline:
        if child.poll() is not None:
            raise RuntimeError(f'{name}: startup window exited before becoming visible')
        # Shiny sets _NET_WM_NAME, while xdotool's search uses WM_NAME.
        # This display contains only our test; identify its client size.
        result = subprocess.run(['xdotool', 'search', '--onlyvisible', '--name', ''], capture_output=True, text=True)
        if result.returncode == 0:
            windows = []
            for candidate in result.stdout.split():
                geometry = subprocess.check_output(['xdotool', 'getwindowgeometry', '--shell', candidate], text=True)
                if f'WIDTH={DEFAULT_SIZE[0]}\n' in geometry and f'HEIGHT={DEFAULT_SIZE[1]}\n' in geometry:
                    windows.append(candidate)
            if not windows:
                time.sleep(0.1)
                continue
            if len(windows) != 1:
                raise RuntimeError('Expected one window on the isolated display')
            window = windows[0]
            break
        time.sleep(0.1)
    if window is None:
        raise RuntimeError('Startup window did not appear within ten seconds')
    return window


def check_steam_prompt(command, name, game, steam, output):
    # Invoke only the choice window. It has no access to the client's commands.
    for label, size, keys, expected in [
        ('default', DEFAULT_SIZE, ['Return'], 'direct'),
        ('keyboard', DEFAULT_SIZE, ['Return'], 'add'),
        ('cancel', DEFAULT_SIZE, ['Right', 'Escape'], 'cancel'),
        ('compact', (480, 300), [], 'direct'),
        ('wide', (1200, 650), [], 'add'),
    ]:
        child = subprocess.Popen([*command, '--launcher-steam-prompt', str(game), str(steam)],
                                 stdout=subprocess.PIPE, text=True)
        try:
            window = find_window(child, name)
            if size != DEFAULT_SIZE:
                subprocess.run(['xdotool', 'windowsize', window, *map(str, size)], check=True, timeout=5)
            if label == 'keyboard':
                subprocess.run(['xdotool', 'windowfocus', '--sync', window, 'key', 'Tab'], check=True, timeout=5)
            watch_window(window, output / f'{name}-steam-{label}.png', size)
            if keys:
                subprocess.run(['xdotool', 'windowfocus', '--sync', window, 'key', *keys], check=True, timeout=5)
            else:
                scale = min(size[0] / DEFAULT_SIZE[0], size[1] / DEFAULT_SIZE[1])
                x = round(size[0] / 2 + (-162 if expected == 'direct' else 128) * scale)
                y = round(size[1] / 2 + 204 * scale)
                subprocess.run(['xdotool', 'mousemove', '--window', window, str(x), str(y), 'click', '1'],
                               check=True, timeout=5)
            choice, _ = child.communicate(timeout=5)
            assert child.returncode == 0 and choice.strip() == expected, (name, label, choice)
        finally:
            if child.poll() is None:
                child.kill()
                child.wait()


def main():
    require_test_budget()
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--game', type=Path, required=True)
    parser.add_argument('--steam', type=Path, required=True)
    parser.add_argument('--isolated', action='store_true')
    parser.add_argument('--appimage', type=Path, help='Exercise this packaged launcher instead of building a raw executable')
    args = parser.parse_args()
    output = Path(os.environ['ROOT_TEST_RUN_DIR'])
    binary = output / 'launcher-preview'
    if not args.isolated:
        if args.appimage is None:
            subprocess.run(['go', 'build', '-p', '1', '-o', str(binary), '.'], cwd=PROJECT / 'launcher-native',
                           env=dict(os.environ, CGO_ENABLED='0', GOMAXPROCS='2'), check=True)
        extra = ['--appimage', str(args.appimage.resolve())] if args.appimage else []
        env = {key: value for key, value in os.environ.items() if key not in ('DISPLAY', 'WAYLAND_DISPLAY', 'WAYLAND_SOCKET')}
        subprocess.run(['xvfb-run', '--auto-servernum', '--server-args=-screen 0 1600x1000x24 -nolisten tcp',
                        sys.executable, __file__, '--isolated', '--game', str(args.game), '--steam', str(args.steam), *extra],
                       check=True, env=env)
        return

    require_virtual_display()
    from PIL import ImageChops
    for name, game, steam in [('root-art', args.game, args.steam), ('fallback', output / 'missing', output / 'missing')]:
        command = [str(args.appimage), '--appimage-extract-and-run'] if args.appimage else [str(binary)]
        check_steam_prompt(command, name, game, steam, output)
        child = subprocess.Popen([*command, '--launcher-progress', str(game), str(steam)], stdin=subprocess.PIPE, text=True)
        try:
            window = find_window(child, name)
            previous = None
            for label, message in [('preparing', 'Preparing your game (1 of 2)...'),
                                   ('setup', 'Finishing setup (1 of 2). This can take a few minutes.')]:
                child.stdin.write(message + '\n')
                child.stdin.flush()
                time.sleep(0.15)
                frame = watch_window(window, output / f'{name}-{label}.png', DEFAULT_SIZE, previous)
                previous = frame.crop(STATUS_AREA)
            time.sleep(0.45)
            later = watch_window(window, output / f'{name}-pulse.png', DEFAULT_SIZE)
            change = ImageChops.difference(frame, later).getbbox()
            assert change and change[1] >= 392 and change[3] <= 410, ('Unexpected redraw or stalled indicator', change)
            for label, size in [('original', (800, 500)), ('scaled', (1200, 750)), ('compact', (480, 300)),
                                ('tall', (600, 680)), ('wide', (1280, 640))]:
                subprocess.run(['xdotool', 'windowsize', window, *map(str, size)], check=True, timeout=5)
                frame = watch_window(window, output / f'{name}-{label}.png', size)
            for label, message in [('update', 'Downloading Root Six Player 0.9.0 (65%)'),
                                   ('long', 'Downloading Root Six Player 4294967295.4294967295.4294967295 (95%)'),
                                   ('offline', 'Update unavailable. Opening the installed version.')]:
                child.stdin.write(message + '\n')
                child.stdin.flush()
                frame = watch_window(window, output / f'{name}-{label}.png', size, frame.crop(STATUS_AREA))
            child.stdin.close()
            if child.wait(timeout=5) != 0:
                raise RuntimeError('Startup window exited with an error')
        finally:
            if child.poll() is None:
                child.kill()
                child.wait()
    print(f'Steam setup choices, window updates, scaling, cover art, fallback font and shutdown passed. Captures: {output}', flush=True)


if __name__ == '__main__':
    main()
