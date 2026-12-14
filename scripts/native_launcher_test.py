"""Drive the native launcher from existing isolated UI regressions."""
from contextlib import contextmanager
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import time

from appimage_package import appimage_name
from launcher_release import VERSION
from native_window import NativeWindow
from steam import APP_ID, discover
from test_budget import require_test_budget

PROJECT = Path(__file__).resolve().parents[1]


class NativeLauncherSession:
    worker = None
    host = None
    client = None

    def __init__(self, lab, communications=False, steam_wrapper=False):
        self.lab = lab
        self.communications = communications
        self.steam_wrapper = steam_wrapper
        self.started = None
        self.shutdown_requested = False
        self.launcher = None
        self.log = None
        self.command = ([str(PROJECT / '.lab/native-launcher-build/lab-client')]
                        if os.environ.get('ROOT_TEST_LAB_CLIENT') == '1' else
                        [str(PROJECT / 'dist' / appimage_name(VERSION)), '--appimage-extract-and-run'])

    def start(self, *, fixture_content=False):
        require_test_budget()
        self.shutdown_requested = False
        if not self.lab.resolve().is_relative_to(PROJECT / '.lab'):
            raise ValueError('Choose a dedicated test directory under .lab. No game was started.')
        for name in ('native-menu-ready', 'native-menu-screen', 'native-menu-interactive', 'native-board-settings.json',
                     'session-status.json', 'session-command.txt'):
            (self.lab / 'client' / name).unlink(missing_ok=True)
        output = self.lab / 'client/results/online-setup-probe'
        self.prepare_probe(output, fixture_content)
        self.started = time.time()
        self.log = (self.lab / 'native-launcher-test.log').open('w')
        args = [*self.command, '--headless', '--data', str(self.lab), '--test-menu', 'steam-online-test']
        env = os.environ.copy()
        if self.steam_wrapper:
            # Simulate Steam expanding %command%. The launcher must validate
            # this path and run only its own isolated copy under Xvfb.
            args.extend(['--steam', '--', 'proton', 'waitforexitandrun', str(discover().game / 'Root.exe')])
            env['SteamAppId'] = APP_ID
        self.launcher = subprocess.Popen(args, env=env, stdout=self.log, stderr=subprocess.STDOUT)

        deadline = time.monotonic() + 240
        probe = self.lab / 'client/results/online-setup-probe/communication-state.json'
        screen = self.lab / 'client/native-menu-screen'
        while time.monotonic() < deadline:
            state = self.status()
            if state['error']:
                raise RuntimeError(state['error'])
            if screen.exists():
                return
            if state['phase'] == 'menu' and probe.exists() and json.loads(probe.read_text())['renderedFrame'] >= 100:
                # The corner is outside the landing controls even if the cinematic
                # ends while we identify the dedicated test window.
                NativeWindow(self.lab).click(20, 20)
                return
            time.sleep(.25)
        raise TimeoutError('Root did not reach the intro. Check native-launcher-test.log.')

    def prepare_probe(self, output, fixture_content):
        # A previous run can be interrupted after it writes a command or
        # declares test ownership but before the client consumes it.
        output.mkdir(parents=True, exist_ok=True)
        for name in ('ui-audit-command.json', 'ui-audit-state.json', 'communication-state.json',
                     'communication-command.json', 'observe-communications', 'error.txt',
                     'command.txt', 'lobby-command.txt', 'owned-content.fixture', 'fixture-ownership-active',
                     'blocked-lobby-write.txt', 'blocked-online-flow.txt'):
            (output / name).unlink(missing_ok=True)
        if fixture_content:
            (output / 'owned-content.fixture').write_text('Base, Clockwork, Riverfolk, Underworld, Exiles & Partisans')
        if self.communications:
            (output / 'observe-communications').touch()

    @property
    def invitations(self):
        try:
            return json.loads((self.lab / 'client/steam-status.json').read_text()).get('invitations', [])
        except (FileNotFoundError, json.JSONDecodeError):
            return []

    @property
    def endpoint(self):
        try:
            return json.loads((self.lab / 'host/results/server/endpoint.json').read_text())
        except (FileNotFoundError, json.JSONDecodeError):
            return None

    def status(self):
        if self.launcher and self.launcher.poll() not in (None, 0):
            raise RuntimeError('Native launcher failed. Inspect native-launcher-test.log.')
        self.check_callbacks()
        state = {'error': '', 'phase': 'starting'}
        path = self.lab / 'client/session-status.json'
        if path.exists():
            state = json.loads(path.read_text())
            if state['phase'] == 'stopped' and not self.shutdown_requested:
                log = self.lab / 'client/results/steam-online-test/player.log'
                if self.started is not None and log.exists() and log.stat().st_mtime >= self.started:
                    with log.open('rb') as stream:
                        if b'Exception: Steam not found' in stream.read(1 << 20):
                            raise RuntimeError('Root could not reach Steam. Open Steam, sign in, then retry the isolated test.')
                raise RuntimeError(f'The isolated client stopped before the test finished. Check {log}.')
        state['saves'] = sorted(file.name for file in (self.lab / 'saves').glob('*.json'))
        return state

    def check_callbacks(self):
        output = self.lab / 'client/results/online-setup-probe'
        for name in ('error.txt', 'blocked-lobby-write.txt', 'blocked-online-flow.txt'):
            path = output / name
            if self.started is not None and path.exists():
                raise RuntimeError(path.read_text())
        log = self.lab / 'client/game/BepInEx/LogOutput.log'
        if self.started is not None and log.exists() and log.stat().st_mtime >= self.started:
            if any('[Error  :Il2CppInterop]' in line and 'trampoline' in line
                   for line in log.read_text(errors='replace').splitlines()):
                raise RuntimeError('A native UI callback failed. Inspect the isolated client BepInEx log.')

    def assert_launcher_exited(self):
        assert self.launcher is not None and self.launcher.wait(timeout=10) == 0
        assert not (self.lab / 'client/launcher-control.json').exists(), 'Control API credentials remain'

    def assert_running_game_is_protected(self):
        retry = subprocess.run([*self.command, '--headless', '--prepare-only', '--data', str(self.lab)],
                               capture_output=True, text=True, timeout=15)
        assert retry.returncode != 0 and 'already running' in retry.stderr, 'Launcher allowed setup while Root was running'

    def stop(self):
        self.shutdown_requested = True
        try:
            if self.launcher is None:
                return
            if not self.steam_wrapper and self.launcher.poll() is None:
                self.launcher.terminate()
                self.launcher.wait(timeout=30)
            status = self.lab / 'client/session-status.json'
            if not status.exists():
                return
            if json.loads(status.read_text())['phase'] != 'stopped':
                (self.lab / 'client/session-command.txt').write_text('quit')
            deadline = time.monotonic() + 30
            while time.monotonic() < deadline:
                if json.loads(status.read_text())['phase'] == 'stopped':
                    assert not (self.lab / 'host/results/server/endpoint.json').exists(), 'Mod did not clean up its host'
                    if self.steam_wrapper:
                        assert self.launcher.wait(timeout=30) == 0, 'Steam wrapper failed to close with Root'
                    return
                time.sleep(.25)
            raise RuntimeError('The mod did not stop its owned host on quit. The constrained test service will clean up remaining processes.')
        finally:
            if self.log is not None:
                self.log.close()


def latest_save(folder):
    # Match SavedMatch.List ordering, including the 100 ns timestamp resolution.
    saves = (file for file in folder.glob('*.json') if not file.is_symlink() and file.is_file())
    return max(saves, key=lambda file: (file.stat().st_mtime_ns // 100, file.name), default=None)


def open_fixture(window, target):
    if not target.name.startswith('ui_audit_') or latest_save(target.parent) != target:
        raise RuntimeError('The disposable checkpoint is no longer first. No saved match was opened.')
    window.click_menu('Save 1')


@contextmanager
def fixture_save(lab, source, untimed=False):
    """Give the native host a private copy even when using the latest lab save."""
    folder = lab / 'saves'
    if folder.is_symlink():
        raise RuntimeError('The lab saves directory must not be a link.')
    folder.mkdir(exist_ok=True)
    if source is None:
        source = latest_save(folder)
        if source is None:
            raise FileNotFoundError('Run the isolated online lobby journey first to create a saved match.')
    target = None
    try:
        with source.open('rb') as checkpoint, tempfile.NamedTemporaryFile(
                prefix='ui_audit_', suffix='.json', dir=folder, delete=False) as output:
            target = Path(output.name)
            shutil.copyfileobj(checkpoint, output)
        if untimed:
            # A historical reproduction must not time out while its board loads.
            document = json.loads(target.read_text())
            document['Timers'] = []
            document['Initialization']['options']['Timers'] = '0'
            target.write_text(json.dumps(document))
        yield target
    finally:
        if target is not None:
            target.unlink(missing_ok=True)


@contextmanager
def online_session(lab, *, communications=False, steam_wrapper=False):
    session = NativeLauncherSession(lab, communications, steam_wrapper)
    try:
        yield session
        session.check_callbacks()
    finally:
        session.stop()
