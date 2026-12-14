"""Read Unity geometry and deliver real pointer input only to the test's Xvfb."""
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import time

from test_diagnostics import atomic_json

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'launcher'))
from test_budget import UNIT, require_test_budget


def require_virtual_display():
    group = Path('/proc/self/cgroup').read_text()
    display, key = os.environ.get('DISPLAY', ''), os.environ.get('XAUTHORITY', '')
    if group.strip().endswith('/' + UNIT) and display.startswith(':') and Path(key).is_absolute() and Path(key).is_file():
        for process in Path('/proc').glob('[0-9]*'):
            try:
                if (process / 'comm').read_text().strip() != 'Xvfb' or (process / 'cgroup').read_text() != group:
                    continue
                arguments = (process / 'cmdline').read_text().split('\0')
                # xvfb-run sets the server's XAUTHORITY on Arch and passes
                # an explicit -auth path on Debian.
                if '-auth' in arguments:
                    matches = arguments[arguments.index('-auth') + 1] == key
                else:
                    matches = f'XAUTHORITY={key}' in (process / 'environ').read_text().split('\0')
                if arguments[1] == display and matches:
                    return
            except (OSError, UnicodeError, ValueError, IndexError):
                continue
    raise RuntimeError('The launcher test needs its own Xvfb display. No input was sent.')


def display_environment(lab, proc=Path('/proc')):
    displays = set()
    clients = []
    for process in proc.iterdir():
        if not process.name.isdigit():
            continue
        try:
            name = (process / 'comm').read_text().strip()
            if name not in ('Root.exe', 'Xvfb'):
                continue
            group = (process / 'cgroup').read_text().strip()
            if not group.endswith('/' + UNIT):
                continue
            if name == 'Xvfb':
                arguments = (process / 'cmdline').read_text().split('\0')
                if len(arguments) > 1 and arguments[1].startswith(':'):
                    displays.add((group, arguments[1]))
                continue
            env = dict(field.split('=', 1) for field in (process / 'environ').read_text().split('\0') if '=' in field)
            if env.get('ROOT_LAB_MODE') != 'steam-online-test' or Path(env.get('WINEPREFIX', '')) != lab / 'client/compatdata/pfx':
                continue
            authority = Path(env.get('XAUTHORITY', ''))
            if authority.is_absolute():
                # Proton can mount its own Xauthority inside pressure-vessel.
                clients.append((group, env.get('DISPLAY'), process / 'root' / authority.relative_to('/')))
        except (OSError, UnicodeError):
            continue  # A process can exit while its files are being inspected.
    for group, display, authority in clients:
        if (group, display) in displays and authority.is_file():
            return {'DISPLAY': display, 'XAUTHORITY': str(authority)}
    raise RuntimeError('No dedicated Xvfb was found for this test client. No desktop input was sent.')


def menu_target(buttons, name):
    matches = [button['bounds'] for button in buttons if button['name'] == name]
    if len(matches) > 1:
        raise ValueError('The requested menu action is ambiguous. No input was sent.')
    if matches and all(matches[0][key] for key in ('inside', 'enabled', 'reachable')):
        return matches[0]['x'], matches[0]['y']
    return None


class NativeWindow:
    def __init__(self, lab):
        require_test_budget()
        self.env = display_environment(lab)
        self.output = lab / 'client/results/online-setup-probe'

    def window(self):
        windows = subprocess.check_output(['xdotool', 'search', '--onlyvisible', '--name', '^Root$'],
                                          env=self.env, text=True, timeout=5).split()
        if len(windows) != 1:
            raise RuntimeError('Expected one visible Root window on this test display. No input was sent.')
        return windows[0]

    def pointer(self, x, y, *actions):
        window = self.window()
        geometry = subprocess.check_output(['xdotool', 'getwindowgeometry', '--shell', window],
                                           env=self.env, text=True, timeout=5)
        fields = dict(line.split('=', 1) for line in geometry.splitlines() if '=' in line)
        if not (0 <= round(x) < int(fields['WIDTH']) and 0 <= round(y) < int(fields['HEIGHT'])):
            raise ValueError('Pointer target is outside the game window. No input was sent.')
        subprocess.run(['xdotool', 'mousemove', '--window', window, str(round(x)), str(round(y)), *actions],
                       env=self.env, check=True, timeout=10)

    def click(self, x, y):
        # The isolated renderer can take longer than a normal click to draw
        # a single frame. Give Unity time to observe the down and up separately.
        self.pointer(x, y, 'sleep', '.25', 'mousedown', '1')
        try:
            frame = self.frame()
            if frame is None:
                time.sleep(.55)  # The opening cinematic predates the audit probe.
                return
            self.wait_frame(frame + 2, timeout=12)
        finally:
            subprocess.run(['xdotool', 'mouseup', '1'], env=self.env, check=True, timeout=5)
        # Moving the pointer before Unity receives the release cancels the click.
        self.wait_frame(self.frame() + 2)

    def controller_button(self, button):
        sent = self.command('controller', button=button)
        self.wait_frame(sent['frame'] + 2)

    def menu_key(self, key):
        if key not in ('F6', 'Up', 'Down', 'Left', 'Right', 'Return', 'Escape'):
            raise ValueError('Unsupported menu key. No input was sent.')
        window = self.window()
        subprocess.run(['xdotool', 'windowfocus', '--sync', window, 'keydown', key],
                       env=self.env, check=True, timeout=5)
        try:
            self.wait_frame(self.frame() + 2)
        finally:
            subprocess.run(['xdotool', 'keyup', key], env=self.env, check=True, timeout=5)
        self.wait_frame(self.frame() + 2)

    def frame(self):
        try:
            return json.loads((self.output / 'communication-state.json').read_text())['renderedFrame']
        except FileNotFoundError:
            return None

    def wait_frame(self, frame, timeout=25):
        deadline = time.monotonic() + timeout
        while (self.frame() or 0) < frame:
            if time.monotonic() >= deadline:
                raise TimeoutError('No new frames from the isolated Root window. Inspect the client log.')
            time.sleep(.08)

    def complete_zoom_tutorial(self):
        # Root can show the first-run prompt after the loading curtain closes.
        # Wait for an actual interactive board before testing match actions.
        self.command('capture')
        deadline = time.monotonic() + 150
        while time.monotonic() < deadline:
            state = self.state()
            if state.get('zoomTutorial'):
                self.pointer(state['width'] // 2, state['height'] // 2,
                             'sleep', '.4', 'click', '--repeat', '8', '--delay', '300', '5')
            elif menu_target(state.get('menuButtons') or [], 'Match'):
                return
            time.sleep(.35)
        raise TimeoutError('Match controls did not become interactive after the board opened.')

    def capture(self, path):
        # Encode quickly on a busy software renderer, and never publish a
        # partial PNG if the display or the capture process goes away.
        path = Path(path)
        with tempfile.NamedTemporaryFile(dir=path.parent, suffix='.png', delete=False) as output:
            temporary = Path(output.name)
        try:
            subprocess.run(['import', '-window', self.window(), '-limit', 'thread', '1',
                            '-define', 'png:compression-level=1', '-define', 'png:compression-filter=0',
                            str(temporary)], env=self.env, check=True, timeout=45)
            temporary.replace(path)
        finally:
            temporary.unlink(missing_ok=True)

    def state(self):
        snapshot = self.latest()
        if snapshot.get('frame', -1) < (self.frame() or 0):
            return self.command('capture')
        return snapshot

    def latest(self):
        try:
            snapshot = json.loads((self.output / 'ui-audit-state.json').read_text())
        except FileNotFoundError:
            return {}
        if snapshot.get('error'):
            raise RuntimeError(snapshot['error'])
        return snapshot

    def command(self, op, **fields):
        sequence = self.latest().get('sequence', 0)
        atomic_json(self.output / 'ui-audit-command.json', {'op': op, **fields})
        deadline = time.monotonic() + 30
        while time.monotonic() < deadline:
            snapshot = self.latest()
            if snapshot.get('sequence', 0) > sequence:
                return snapshot
            time.sleep(.1)
        raise TimeoutError(f'Unity did not acknowledge {op}. Check the isolated client log.')

    def click_button(self, buttons, name, *, timeout=15):
        snapshot = self.command('capture')
        deadline = time.monotonic() + timeout
        while True:
            target = menu_target(buttons(snapshot), name)
            if target:
                self.click(*target)
                return
            if time.monotonic() >= deadline:
                raise TimeoutError(f'No visible, unobstructed button for {name}. No input was sent.')
            time.sleep(.15)
            snapshot = self.state()

    def click_menu(self, name, *, timeout=15):
        self.click_button(lambda state: state.get('menuButtons') or [], name, timeout=timeout)
