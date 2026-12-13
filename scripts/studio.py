#!/usr/bin/env python3
"""Single-client native studio worker, started only inside the isolated test service."""
import ctypes
import json
import os
import re
import socket
import sys
import time
from contextlib import ExitStack
from pathlib import Path

from native_launcher_test import PROJECT, fixture_save, online_session, open_fixture
from native_window import menu_target
from playtest import Playtest, SIZES, layout_errors, setup_errors
from test_budget import require_test_budget
from test_diagnostics import atomic_json

LAB = PROJECT / '.lab/native-session-probe'
HISTORY = PROJECT / '.lab/ui-fixtures/paired-vagabonds.json'
MENU = {'Host a game', 'Join friends', 'Back', 'Lineup', 'Fill open seats with AI', 'Shuffle', 'Cancel',
        'Use lineup', 'Match', 'Back to game', 'Table talk', 'Back to table', 'Mute player', 'Unmute player'}
PANEL = {('ButtonClose', 'P_ui_Log'): 'History', ('ShowButton', 'InGameChatPanel'): 'Chat',
         ('HideButton', 'InGameChatPanel'): 'Close chat'}


class InvalidAction(ValueError):
    """Safe to display to the local controller."""


def retain_board(folder, existing, name, directory):
    """Keep only this session's new board in its private report, after the host exits."""
    if not name or name in existing or not re.fullmatch(r'\d{4}-\d\d-\d\d_\d\d-\d\d-\d\d_[0-9a-f]{8}\.json', name):
        return
    source = folder / name
    if folder.is_symlink() or source.is_symlink() or not source.is_file():
        return
    destination = directory / name
    if not destination.exists():
        source.rename(destination)


def controls(state, hud):
    """A closed list. Never expose links, arbitrary coordinates, saved games or invitation actions."""
    targets = []

    def include(name, button):
        if (box := button.get('bounds')) and box['inside'] and box['enabled'] and box['reachable']:
            targets.append({'name': name, 'bounds': box})

    for button in state['menuButtons']:
        name = button['name']
        if name in MENU or re.fullmatch(r'(Keep|Unlock|Switch|Inspect|Talk) [1-6]', name):
            include(name, button)
    if setup := state.get('setup'):
        for row in setup['buttons']:
            native = {'P_ui_MenuButtonsBack': 'Leave setup', 'P_ui_MenuButtonsReset': 'Reset seats',
                      'GameSettingsButton': 'Settings'}
            if label := native.get(row['name']):
                include(label, row)
        for number, slot in enumerate(setup['slots'], 1):
            for row in slot['buttons']:
                if row['name'] in ('Type Forward', 'Type Back', 'EditButton'):
                    include(f"Seat {number} {row['name']}", row)
        if picker := setup.get('picker'):
            for row in picker['factions'] + picker['controllers']:
                include('Choose ' + row['name'], row)
            for row in picker['buttons']:
                if row['name'] in ('P_ui_MenuButtonsConfirm', 'P_ui_MenuButtonsBack'):
                    include('Accept seat' if row['name'].endswith('Confirm') else 'Cancel seat', row)
        if settings := setup.get('settings'):
            for row in settings['buttons']:
                if row['name'] == 'Button_Back':
                    include('Close settings', row)
    if hud:
        for row in hud['controls']:
            if label := PANEL.get((row['name'], row['parent'])):
                include(label, row)
    return targets


def check_request(request):
    if not isinstance(request, dict) or not isinstance(request.get('op'), str):
        return False
    op = request['op']
    if op == 'open':
        if set(request) != {'op', 'scene', 'humans'} or type(request['humans']) is not int:
            return False
        humans = request['humans']
        return ((request['scene'] in ('setup', 'lineup') and 1 <= humans <= 6) or
                (request['scene'] in ('home', 'history') and humans == 6) or
                (request['scene'] == 'board' and humans == 1))
    if op == 'press':
        return set(request) == {'op', 'name'} and isinstance(request['name'], str) and 1 <= len(request['name']) <= 64
    if op == 'resize':
        return (set(request) == {'op', 'width', 'height'} and type(request['width']) is int and
                type(request['height']) is int and (request['width'], request['height']) in SIZES)
    return op in ('inspect', 'close', 'profile') and set(request) == {'op'}


class Studio:
    def __init__(self, stack, scene, humans):
        if scene == 'board':
            existing = {file.name for file in (LAB / 'saves').glob('*.json')}
            self.created = None
            stack.callback(lambda: retain_board(LAB / 'saves', existing, self.created, Path(os.environ['ROOT_TEST_RUN_DIR'])))
        if scene == 'history':
            if not HISTORY.is_file() or HISTORY.resolve() != HISTORY:
                raise InvalidAction('Missing isolated history fixture. Prepare paired-vagabonds.json under .lab/ui-fixtures first.')
            target = stack.enter_context(fixture_save(LAB, HISTORY, untimed=True))
        self.test = Playtest(stack.enter_context(online_session(LAB)))
        self.window = self.test.window
        self.count = 0
        self.board = scene in ('history', 'board')
        self.offered = set()
        if not self.window.state()['simulatedInvitations']:
            raise RuntimeError('A dedicated test client is required. No input was sent.')
        if scene == 'history':
            self.window.click_menu('Resume a game')
            self.test.wait('saves')
            open_fixture(self.window, target)
            self.test.enter_board()
        elif scene != 'home':
            self.window.click_menu('Host a game')
            self.test.wait('setup')
            self.window.click_button(lambda state: state['setup']['buttons'], 'P_ui_MenuButtonsReset')
            self.test.log.wait('reset studio', lambda: all(slot['controller'] == 'Human'
                               for slot in self.window.state()['setup']['slots']), timeout=30)
            if scene == 'board':
                self.start_table()
                return
            for index in reversed(range(humans, 6)):
                self.window.click_button(lambda state: state['setup']['slots'][index]['buttons'], 'Type Forward')
            if scene == 'lineup':
                self.window.click_menu('Lineup')
                self.test.wait('lineup')

    def start_table(self):
        command = self.window.output / 'command.txt'
        atomic_json(command, dict(factions=[0, 1, 2, 3, 6, 7], controllers=[0, 1, 1, 1, 1, 1],
                                  options=dict(AdvancedSetup=0, AILevel=1, ChosenMap=0, DeckChoice=0)))
        self.test.log.wait('configure private board', lambda: not command.exists(), timeout=30)
        self.window.click_button(lambda state: state['setup']['buttons'], 'P_ui_MenuButtons')
        self.test.log.wait('private table ready', lambda: self.test.session.endpoint and
                           self.window.state().get('startTable'), timeout=180)
        self.created = self.test.session.status().get('save')
        state = self.window.state()
        if (not state.get('simulatedInvitations') or 'Invite friends' in state['matchControls'] or
                state.get('lobbyFactions') != [0, 1, 2, 3, 6, 7]):
            raise InvalidAction('The isolated AI table failed verification. No match was started.')
        self.window.click_button(lambda snapshot: [dict(name='Start', bounds=snapshot.get('startTable'))]
                                 if snapshot.get('startTable') else [], 'Start', timeout=45)
        self.test.enter_board()

    def ready_board(self):
        snapshot = self.read()
        names = {row['name'] for row in snapshot[2]}
        return snapshot if {'History', 'Chat', 'Match'} <= names else None

    def read(self):
        if self.test.session.status()['error']:
            raise RuntimeError('The isolated session failed. Inspect the current test run log.')
        state = self.window.command('hud' if self.board else 'capture')
        if not state['simulatedInvitations']:
            raise RuntimeError('The private test directory is unavailable. No input was sent.')
        hud = json.loads((self.window.output / 'hud.json').read_text()) if self.board else None
        return state, hud, controls(state, hud)

    def run(self, request):
        profile = None
        if request['op'] == 'resize':
            self.read()
            self.test.resize(request['width'], request['height'])
        elif request['op'] == 'press':
            state, hud, buttons = self.read()
            name = request['name']
            if name not in self.offered:
                raise InvalidAction('This action was not offered. Inspect the current screen first.')
            if name == 'Close sheet' and state.get('info'):
                self.window.command('info-close')
            else:
                try:
                    point = menu_target(buttons, name)
                except ValueError as error:
                    raise InvalidAction('Several controls match. No input was sent.') from error
                if point is None:
                    raise InvalidAction('This control is unavailable. Inspect the current screen before trying again.')
                self.window.click(*point)
        elif request['op'] == 'profile':
            start = self.window.command('profile-start')['frame']
            self.window.wait_frame(start + 24, timeout=150)
            self.window.command('profile-stop')
            profile = json.loads((self.window.output / 'frame-profile.json').read_text())
        self.window.pointer(self.window.state()['width'] // 2, 8)
        self.window.wait_frame(self.window.frame() + (8 if self.board else 4), timeout=60)
        if self.board and request['op'] == 'open':
            # The loading curtain can still intercept native controls after Match appears.
            state, hud, buttons = self.test.log.wait('interactive board toolbar', self.ready_board, timeout=60)
        else:
            state, hud, buttons = self.read()
        self.count += 1
        screenshot = self.test.directory / f'studio-{self.count:03}.png'
        self.window.capture(screenshot)
        findings = layout_errors(state)
        if state.get('setup') and (not state['matchControls'] or state['matchControls'] == ['Lineup']):
            findings.extend(setup_errors(state['setup'], state['height']))
        actions = [{'name': item['name'], **{key: round(item['bounds'][key], 2)
                    for key in ('x', 'y', 'width', 'height')}} for item in buttons]
        if state.get('info'):
            actions.append({'name': 'Close sheet'})
        self.offered = {action['name'] for action in actions}
        result = dict(screen=(self.test.client / 'native-menu-screen').read_text(), screenshot=str(screenshot),
                      width=state['width'], height=state['height'], frame=state['frame'], actions=actions,
                      findings=findings, profile=profile, lineup=[label['faction']
                      for label in state.get('menuLabels') or [] if label.get('faction')],
                      seats=[dict(controller=slot['controller'], faction=slot['factionId'])
                             for slot in (state.get('setup') or {}).get('slots', [])])
        if hud:
            result['board'] = dict(players=len(hud['players']), sheet=(state.get('info') or {}).get('index'),
                                   history=[dict(expanded=row['expanded'], events=row['total'],
                                                 rows=row['entries']) for row in hud['logs']],
                                   chat=any(not row['panelCollapsed'] for row in hud['chats']))
        atomic_json(screenshot.with_suffix('.json'), result)
        return result


def serve(stream):
    with ExitStack() as stack:
        studio = None
        deadline = time.monotonic() + 30 * 60
        while time.monotonic() < deadline:
            try:
                line = stream.readline(4097)
            except (TimeoutError, ConnectionResetError):
                return
            if not line or len(line) > 4096 or not line.endswith(b'\n'):
                return
            try:
                try:
                    request = json.loads(line)
                except (json.JSONDecodeError, UnicodeError, RecursionError) as error:
                    raise InvalidAction('Invalid studio JSON.') from error
                if not check_request(request):
                    raise InvalidAction('Unknown studio command or invalid fields. No game input was sent.')
                if request['op'] == 'close':
                    return
                if request['op'] == 'open':
                    if studio is not None:
                        raise InvalidAction('Close the current lab first.')
                    with ExitStack() as opening:
                        studio = Studio(opening, request['scene'], request['humans'])
                        stack.enter_context(opening.pop_all())
                if studio is None:
                    raise InvalidAction('Open a lab first.')
                response = {'ok': True, 'state': studio.run(request)}
            except InvalidAction as error:
                response = {'ok': False, 'message': str(error)}
            try:
                stream.write(json.dumps(response).encode() + b'\n')
                stream.flush()
            except (BrokenPipeError, ConnectionResetError):
                return


def wait_for_descendants():
    deadline = time.monotonic() + 45
    while True:
        try:
            pid, _ = os.waitpid(-1, os.WNOHANG)
        except ChildProcessError:
            return
        if time.monotonic() > deadline:
            raise TimeoutError('The isolated renderer did not finish shutting down. The service will clean it up.')
        if pid == 0:
            time.sleep(.1)


def main():
    require_test_budget()
    if os.environ.get('ROOT_TEST_BENCH_CPU') == 'single':
        # Keep the measured process tree below the shared 150% service quota.
        os.sched_setaffinity(0, {min(os.sched_getaffinity(0))})
        os.environ['LP_NUM_THREADS'] = '1'
    os.umask(0o077)
    if len(sys.argv) != 2 or not re.fullmatch('studio-[0-9a-f]{32}', sys.argv[1]):
        raise InvalidAction('Use the studio MCP launcher.')
    directory = PROJECT / '.lab' / sys.argv[1]
    if not directory.is_dir() or directory.resolve() != directory or directory.stat().st_mode & 0o077:
        raise InvalidAction('A private studio directory under .lab is required.')
    # The launcher exits after starting Proton. Adopt its descendants inside
    # this worker so close_lab and measurements include their actual shutdown.
    pr_set_child_subreaper = 36
    if ctypes.CDLL(None, use_errno=True).prctl(pr_set_child_subreaper, 1, 0, 0, 0) != 0:
        raise OSError(ctypes.get_errno(), 'Could not supervise isolated launcher processes.')
    os.environ['ROOT_TEST_LAB_CLIENT'] = '1'
    with socket.socket(socket.AF_UNIX) as server:
        server.bind(str(directory / 'control.sock'))
        server.listen(1)
        server.settimeout(20)
        conn, _ = server.accept()
    with conn:
        (directory / 'control.sock').unlink()
        directory.rmdir()
        conn.settimeout(240)
        try:
            with conn.makefile('rwb') as stream:
                serve(stream)
        finally:
            wait_for_descendants()


if __name__ == '__main__':
    main()
