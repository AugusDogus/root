#!/usr/bin/env python3
"""Play through private menus on an isolated display, with screenshots and hit tests."""
import argparse
import json
from contextlib import ExitStack
from itertools import combinations
import os
from pathlib import Path
import tempfile
import time

from native_launcher_test import PROJECT, fixture_save, online_session, open_fixture
from native_window import NativeWindow
from test_budget import require_test_budget
from test_diagnostics import Diagnostics, atomic_json


SIZES = [(1280, 800), (1280, 720), (1024, 768), (1920, 810), (1920, 1080)]


def setup_errors(setup, height):
    problems = []
    if setup.get('detailsOpen'):
        return problems
    if picker := setup.get('picker'):
        viewport = picker['scrolls'][0]['viewport']
        for option in picker['factions']:
            bounds = option['bounds']
            x, y = bounds['x'], height - bounds['y']
            dx, dy = bounds['width'] / 2, bounds['height'] / 2
            if (x - dx < viewport['left'] - 1 or x + dx > viewport['right'] + 1 or
                    y - dy < viewport['bottom'] - 1 or y + dy > viewport['top'] + 1):
                problems.append(f"{option['name']} extends beyond the visible faction list")
            if bounds['enabled'] and not bounds['reachable']:
                problems.append(f"{option['name']} cannot be selected")
        if picker['maxHumans'] != 6:
            problems.append('picker retained the four-player limit')
        return problems
    right = 0
    for number, seat in enumerate(setup['slots'], 1):
        for label in seat['labels']:
            if label['isTextOverflowing'] or label['isTextTruncated']:
                problems.append(f"seat {number} clips {label['name']}")
        for button in seat['buttons']:
            box = button['bounds']
            if button['name'] in ('Top', 'Bottom'):
                if box['x'] - box['width'] / 2 < right - 1:
                    problems.append(f'seat {number} overlaps its neighbor')
                right = box['x'] + box['width'] / 2
            if box['enabled'] and not (box['inside'] and box['reachable']):
                problems.append(f"seat {number} hides {button['name']}")
    return problems


def layout_errors(state):
    problems = []
    for index, label in enumerate(state.get('menuLabels') or []):
        if label['isTextOverflowing'] or label['isTextTruncated']:
            problems.append(f'label {index + 1} is clipped')
        bounds = label['bounds']
        if (bounds['left'] < -1 or bounds['right'] > state['width'] + 1 or
                bounds['bottom'] < -1 or bounds['top'] > state['height'] + 1):
            problems.append(f'label {index + 1} extends outside window')
    buttons = state.get('menuButtons') or []
    for index, button in enumerate(buttons):
        box = button['bounds']
        if not box['inside']:
            problems.append(f'button {index + 1} extends outside window')
        if box['enabled'] and not box['reachable']:
            problems.append(f'button {index + 1} is obstructed')
    for (i, first), (j, second) in combinations(enumerate(buttons), 2):
        a, b = first['bounds'], second['bounds']
        if all(2 * abs(a[axis] - b[axis]) < a[size] + b[size] - 1 for axis, size in [('x', 'width'), ('y', 'height')]):
            problems.append(f'buttons {i + 1} and {j + 1} overlap')
    return problems


class Playtest:
    def __init__(self, session):
        self.session = session
        self.log = Diagnostics.from_environment()
        self.directory = self.log.directory
        self.client = session.lab / 'client'
        self.records = []
        session.start()
        self.wait('home', 240)
        if session.steam_wrapper:
            assert session.launcher.poll() is None, 'Steam wrapper exited before reaching the menu'
        else:
            session.assert_launcher_exited()
        self.window = NativeWindow(session.lab)
        self.window.command('theme')

    def wait(self, screen, timeout=30):
        path = self.client / 'native-menu-interactive'

        def ready():
            if self.session.status()['error']:
                raise RuntimeError('Private session failed. Check the isolated client log.')
            return path.exists() and path.read_text() == screen

        self.log.wait(f'interactive {screen}', ready, timeout=timeout)

    def enter_board(self):
        screen = self.client / 'native-menu-screen'

        def ready():
            if self.session.status()['error']:
                raise RuntimeError('The board failed to load. Check the isolated client log.')
            return screen.exists() and screen.read_text() == 'playing'

        self.log.wait('load board', ready, timeout=240)
        self.window.complete_zoom_tutorial()

    def measure(self, name):
        state = self.window.command('capture')
        width, height = state['width'], state['height']
        self.window.pointer(width // 2, 8)
        start = time.monotonic()
        frame = state['frame']
        state = self.log.wait('settle ' + name, lambda: self.settled(frame, width, height), timeout=30)
        elapsed = time.monotonic() - start
        self.window.capture(self.directory / (name + '.png'))
        if state.get('setup') is not None:
            atomic_json(self.directory / (name + '-setup.json'), state['setup'])
        # Keep screenshots private. Reports contain no button titles, account IDs or chat.
        record = dict(name=name, width=width, height=height, frames=state['frame'] - frame,
                      elapsed=round(elapsed, 3), errors=layout_errors(state),
                      labels=state.get('menuLabels'),
                      controls=[{key: value for key, value in button['bounds'].items() if key != 'topHit'}
                                for button in state['menuButtons']])
        if state.get('setup') and (not state['matchControls'] or state['matchControls'] == ['Lineup']):
            record['errors'].extend(setup_errors(state['setup'], height))
        self.records.append(record)
        atomic_json(self.directory / 'layout.json', self.records)
        return record

    def settled(self, frame, width, height):
        state = self.window.state()
        if state['frame'] >= frame + 4 and state['width'] == width and state['height'] == height:
            return state
        return None

    def resize(self, width, height):
        if (self.window.state()['width'], self.window.state()['height']) == (width, height):
            return
        before = self.window.command('resize', width=width, height=height)
        self.log.wait(f'resize {width}x{height}', lambda: self.settled(before['frame'], width, height), timeout=45)

    def screenshots(self):
        # Keep candidates in the private run until each image has been reviewed.
        fixture = PROJECT / '.lab/ui-fixtures/paired-vagabonds.json'
        if not fixture.is_file() or fixture.resolve() != fixture or not self.window.state()['simulatedInvitations']:
            raise RuntimeError('Screenshots require the isolated client and the paired Vagabonds test fixture.')
        self.resize(1280, 720)
        self.window.click_menu('Host a game')
        self.wait('setup')
        self.window.click_button(lambda state: state['setup']['buttons'], 'P_ui_MenuButtonsReset')
        self.window.click_button(lambda state: state['setup']['buttons'], 'GameSettingsButton')
        self.log.wait('open settings', lambda: self.window.state()['setup']['detailsOpen'], timeout=30)
        self.measure('settings')
        self.window.click_button(lambda state: state['setup']['settings']['buttons'], 'Button_Back')
        self.window.click_menu('Lineup')
        self.wait('lineup')
        self.window.click_menu('Fill open seats with AI')
        self.window.click_menu('Keep 3')
        self.measure('lineup')
        self.window.click_menu('Use lineup')
        self.wait('setup')
        self.measure('setup')
        self.window.click_button(lambda state: state['setup']['buttons'], 'P_ui_MenuButtonsBack')
        self.wait('home')
        with fixture_save(self.session.lab, fixture, untimed=True) as target:
            self.window.click_menu('Resume a game')
            self.wait('saves')
            open_fixture(self.window, target)
            self.enter_board()
            self.resize(1920, 1080)
            self.window.wait_frame(self.window.frame() + 10, timeout=90)
            self.measure('board')

    def profile(self, checkpoint):
        samples = {}

        def record(screen):
            self.wait(screen, 240)
            self.window.pointer(640, 8)
            self.window.wait_frame(self.window.state()['frame'] + 5, timeout=90)
            before = self.window.command('profile-start')
            self.window.wait_frame(before['frame'] + 24, timeout=150)
            self.window.command('profile-stop')
            metrics = json.loads((self.window.output / 'frame-profile.json').read_text())
            sections = metrics['sections']
            assert sections['frame interval']['calls'] >= 24
            samples[screen] = metrics
            atomic_json(self.directory / 'profile.json', samples)
            print(f"{screen} median frame {sections['frame interval']['medianMs']:.2f} ms, "
                  f"mod {sections['session']['medianMs']:.2f} ms, lab {sections['lab']['medianMs']:.2f} ms", flush=True)

        self.resize(1280, 800)
        record('home')
        self.window.click_menu('Host a game')
        record('setup')
        self.window.click_button(lambda state: state['setup']['buttons'], 'P_ui_MenuButtonsBack')
        self.wait('home')
        with fixture_save(self.session.lab, checkpoint, untimed=True) as target:
            self.window.click_menu('Resume a game')
            self.wait('saves')
            open_fixture(self.window, target)
            self.enter_board()
            record('playing')
            self.window.click_menu('Match')
            record('match')

    def menus(self):
        for width, height in SIZES:
            self.resize(width, height)
            size = f'{width}x{height}'
            home = self.measure('home-' + size)
            assert len(home['controls']) >= 4, 'Home actions missing'
            if home['errors']:
                continue
            for button, screen in [('Join friends', 'join'), ('Resume a game', 'saves')]:
                self.window.click_menu(button)
                self.wait(screen)
                self.measure(screen + '-' + size)
                self.window.click_menu('Back')
                self.wait('home')

    def controller(self, checkpoint):
        def press(button, *, screen=None, focus=None):
            self.window.controller_button(button)
            if screen:
                self.wait(screen)
            if focus:
                actual = self.window.command('capture')['menuFocus']
                assert actual == focus, f'{button} expected focus on {focus}, found {actual}'

        self.resize(1024, 768)
        self.window.pointer(512, 8)
        press('DPadDown', focus='Host a game')
        press('LeftStickDown', focus='Join friends')
        self.measure('pad-home')
        press('Action1', screen='join', focus='Steam friends')
        self.measure('pad-join')
        press('Action1', screen='overlay-help', focus='Back')
        self.measure('pad-overlay-help')
        press('Action2', screen='join')
        press('Action2', screen='home', focus='Join friends')
        press('DPadUp', focus='Host a game')
        press('Action1', screen='setup')
        self.window.click_button(lambda state: state['setup']['buttons'], 'P_ui_MenuButtonsReset')
        self.window.pointer(512, 8)
        press('View', screen='lineup', focus='Cancel')
        press('DPadUp', focus='Fill open seats with AI')
        press('DPadUp', focus='Switch 6')
        press('Action1', focus='Switch 6')
        press('DPadRight', focus='Keep 6')
        press('Action1', focus='Unlock 6')
        self.measure('pad-lineup')
        press('Action2', screen='setup')
        assert all(slot['controller'] == 'Human' for slot in self.window.state()['setup']['slots'])
        self.window.click_button(lambda state: state['setup']['buttons'], 'P_ui_MenuButtonsBack')
        self.wait('home')
        self.resize(1280, 720)
        self.window.click_menu('Resume a game')
        self.wait('saves')
        open_fixture(self.window, checkpoint)
        self.enter_board()
        self.window.pointer(640, 8)
        press('View', screen='match', focus='Inspect 1')
        for seat in range(2, 7):
            press('DPadDown', focus=f'Inspect {seat}')
        self.measure('pad-sixth-seat')
        press('DPadDown', focus='Resign')
        press('Action1', screen='confirm', focus='Cancel')
        self.measure('pad-confirm')
        press('DPadRight', focus='Confirm')
        press('Action2', screen='match', focus='Resign')
        press('Action1', screen='confirm', focus='Cancel')
        press('Action2', screen='match', focus='Resign')
        press('Action2', screen='playing')
        self.window.click_menu('Match')
        self.wait('match')
        assert self.window.command('capture')['menuFocus'] is None, 'Mouse did not take over'
        self.window.click_menu('Back to game')
        self.keyboard()

    def keyboard(self):
        self.wait('playing')
        self.window.menu_key('F6')
        self.wait('match')
        self.window.menu_key('Down')
        assert self.window.command('capture')['menuFocus'] == 'Inspect 2', 'Keyboard skipped a seat'
        self.window.menu_key('Escape')
        state = self.window.command('capture')
        if state['settingsOpen'] or state['matchControls'] != ['Match']:
            self.window.capture(self.directory / 'keyboard-back.png')
            raise AssertionError(f"Back did not return to the board. Settings open: {state['settingsOpen']}, "
                                 f"private controls: {len(state['matchControls'])}")
        self.wait('playing')
        # The same key belongs to Root again after the private menu closes.
        self.window.menu_key('Escape')
        self.log.wait('Root settings shortcut', lambda: self.window.state()['settingsOpen'], timeout=20)
        self.window.menu_key('Escape')
        self.wait('playing')

    def setup(self):
        def setup_controls(state):
            return (state.get('setup') or {}).get('buttons', [])

        def check(title, predicate):
            def ready():
                state = self.window.state()
                setup = state.get('setup')
                return setup if setup and setup['sceneLoaded'] and predicate(setup) else None
            return self.log.wait(title, ready, timeout=30)

        self.window.click_menu('Host a game')
        check('six-seat scene', lambda setup: len(setup['slots']) == 6)
        self.window.click_button(setup_controls, 'P_ui_MenuButtonsReset')
        check('reset human seats', lambda setup: all(slot['controller'] == 'Human' for slot in setup['slots']))
        self.measure('setup-6-humans')
        self.window.command('setup-options')
        atomic_json(self.directory / 'setup-options.json', json.loads((self.window.output / 'setup-options.json').read_text()))
        for seat in range(6, 1, -1):
            self.window.click_button(lambda state: state['setup']['slots'][seat - 1]['buttons'], 'Type Forward')
            check(f'change seat {seat} to AI', lambda setup: [slot['controller'] for slot in setup['slots']] ==
                  ['Human'] * (seat - 1) + ['CPU'] * (7 - seat))
            self.measure(f'setup-{seat - 1}-humans')
        self.window.click_button(setup_controls, 'GameSettingsButton')
        check('game settings', lambda setup: setup['detailsOpen'])
        self.measure('setup-settings')
        self.window.click_button(lambda state: state['setup']['settings']['buttons'], 'Button_Back')
        check('dismiss settings', lambda setup: not setup['detailsOpen'])
        self.window.click_button(lambda state: state['setup']['slots'][5]['buttons'], 'EditButton')
        check('edit sixth player', lambda setup: setup['picker'])
        self.measure('setup-sixth-picker')
        for width, height in [(1280, 720), (1024, 768), (1920, 810), (1280, 800)]:
            self.resize(width, height)
            self.measure(f'picker-{width}x{height}')
        self.window.click_button(lambda state: state['setup']['picker']['factions'], 'WoodlandAlliance')
        self.window.click_button(lambda state: state['setup']['picker']['buttons'], 'P_ui_MenuButtonsConfirm')
        check('remember AI faction', lambda setup: not setup['picker'] and
              setup['slots'][5]['faction'] == 'FactionData: WoodlandAlliance')
        self.measure('setup-sixth-chosen')
        self.window.click_button(lambda state: state['setup']['slots'][0]['buttons'], 'EditButton')
        check('edit host', lambda setup: setup['picker'])
        self.measure('setup-host-picker')
        self.window.click_button(lambda state: state['setup']['picker']['factions'], 'EyrieDynasties')
        self.window.click_button(lambda state: state['setup']['picker']['buttons'], 'P_ui_MenuButtonsConfirm')
        check('remember host faction', lambda setup: not setup['picker'] and
              setup['slots'][0]['faction'] == 'FactionData: EyrieDynasties')
        self.measure('setup-host-chosen')
        for width, height in [(1280, 720), (1024, 768), (1920, 810), (1920, 1080), (1280, 800)]:
            self.resize(width, height)
            self.measure(f'seats-{width}x{height}')
        self.window.click_button(setup_controls, 'P_ui_MenuButtonsBack')
        self.wait('home')
        self.measure('home-after-setup')
        home = self.window.state()
        assert not home['setupScene'] and any(prompt['ready'] and prompt['visible'] for prompt in home['landingPrompts']), (
            'Returning to Home showed the old setup instead of the landing scene')

    def lineup(self):
        def preview():
            choices = [label['faction'] for label in self.window.state()['menuLabels'] if label.get('faction')]
            assert len(choices) == 6, choices
            return choices

        self.window.click_menu('Host a game')
        self.wait('setup')
        self.window.click_button(lambda state: state['setup']['buttons'], 'P_ui_MenuButtonsReset')
        self.measure('setup-before-lineup')
        initial = self.window.state()['setup']['slots']
        assert all(slot['controller'] == 'Human' for slot in initial)
        self.window.click_menu('Lineup')
        self.wait('lineup')
        self.measure('lineup-guest')
        assert preview()[1:] == ['Friend chooses'] * 5
        self.window.click_menu('Switch 5')
        self.measure('lineup-mixed')
        assert [i for i, faction in enumerate(preview()) if faction != 'Friend chooses'] == [0, 4]
        self.window.click_menu('Switch 5')
        self.window.click_menu('Fill open seats with AI')
        self.measure('lineup-full')
        chosen = preview()
        self.window.click_menu('Keep 3')
        self.measure('lineup-locked')
        assert 'Unlock 3' in self.window.state()['matchControls'] and preview() == chosen
        self.window.click_menu('Shuffle')
        self.measure('lineup-rerolled')
        rolled = preview()
        assert rolled[2] == chosen[2] and set(rolled) != set(chosen)
        self.window.click_menu('Unlock 3')
        self.measure('lineup-unlocked')
        assert 'Keep 3' in self.window.state()['matchControls'] and preview() == rolled
        self.window.click_menu('Cancel')
        self.wait('setup')
        self.measure('lineup-cancelled')
        assert all(slot['controller'] == 'Human' and slot['faction'] == 'FactionData: Invalid'
                   for slot in self.window.state()['setup']['slots']), 'Cancel applied a preview'
        self.window.click_menu('Lineup')
        self.wait('lineup')
        self.window.click_menu('Fill open seats with AI')
        self.window.click_menu('Use lineup')
        self.wait('setup')
        self.measure('lineup-applied')
        after = self.window.state()['setup']['slots']
        assert [slot['controller'] for slot in after] == ['Human'] + ['CPU'] * 5
        assert len({slot['faction'] for slot in after}) == 6 and not any(
            slot['faction'] == 'FactionData: Invalid' for slot in after)
        self.window.click_menu('Lineup')
        self.wait('lineup')
        self.measure('lineup-preserved')
        controls = self.window.state()['matchControls']
        assert 'Shuffle' not in controls and all(f'Unlock {index}' in controls for index in range(1, 7))
        self.window.click_menu('Cancel')
        self.wait('setup')
        self.window.click_button(lambda state: state['setup']['buttons'], 'P_ui_MenuButtons')
        self.log.wait('private lineup lobby', lambda: self.window.state().get('waitingRoom') and self.session.endpoint,
                      timeout=120)
        self.window.wait_frame(self.window.state()['frame'] + 12)
        self.measure('lineup-in-lobby')
        assert 'Invite friends' not in self.window.state()['matchControls']
        assert self.window.state()['lobbyFactions'] == [slot['factionId'] for slot in after], (
            'Private lobby changed the host or AI selections')

    def saves(self):
        # Force paging without touching existing matches or moving their directory.
        folder = self.session.lab / 'saves'
        folder.mkdir(exist_ok=True)
        with ExitStack() as fixtures:
            now = time.time()
            for index in range(6):
                file = fixtures.enter_context(tempfile.NamedTemporaryFile(dir=folder, suffix='.json'))
                file.write(b'{"Version":999}' if index < 5 else b'{"Version":')
                file.flush()
                os.utime(file.name, (now, now + index))
            self.window.click_menu('Resume a game')
            self.wait('saves')
            self.measure('damaged-saves')
            for button, screen, name in [
                    ('Save 1', 'unavailable', 'broken-checkpoint'),
                    ('Back', 'saves', 'back-to-picker'),
                    ('Next', 'saves', 'older-checkpoints'),
                    ('Save 1', 'unavailable', 'different-version'),
                    ('Back', 'saves', 'preserved-page'),
                    ('Previous', 'saves', 'latest-checkpoints')]:
                self.window.click_menu(button)
                self.wait(screen)
                self.measure(name)
                if screen == 'saves':
                    controls = self.window.state()['matchControls']
                    assert ('Previous' in controls) == (name in ('older-checkpoints', 'preserved-page')), name
            self.window.click_menu('Back')
            self.wait('home')
            assert self.session.endpoint is None, 'Unavailable save started the rules host'
            assert self.session.status()['phase'] == 'menu'

    def report(self):
        errors = [f"{item['name']}: {error}" for item in self.records for error in item['errors']]
        if errors:
            raise AssertionError('\n'.join(errors))
        print(f'{len(self.records)} menu layouts passed. Evidence in {self.directory}.', flush=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('journey', choices=['menus', 'saves', 'setup', 'lineup', 'talk', 'profile', 'controller', 'screenshots'])
    parser.add_argument('--fixture', type=Path, help='Resume a disposable copy for a board journey')
    args = parser.parse_args()
    if (args.journey in ('talk', 'profile', 'controller')) != (args.fixture is not None):
        parser.error('The talk, controller and profile journeys require --fixture. Other journeys start from home.')
    require_test_budget()
    os.umask(0o077)
    with online_session(PROJECT / '.lab/native-session-probe', communications=args.journey == 'talk',
                        steam_wrapper=args.journey == 'controller') as session:
        playtest = Playtest(session)
        if args.journey == 'menus':
            playtest.menus()
        elif args.journey == 'saves':
            playtest.saves()
        elif args.journey == 'setup':
            playtest.setup()
        elif args.journey == 'lineup':
            playtest.lineup()
        elif args.journey == 'screenshots':
            playtest.screenshots()
        elif args.journey == 'controller':
            with fixture_save(session.lab, args.fixture, untimed=True) as target:
                playtest.controller(target)
            assert session.launcher.poll() is None, 'Steam wrapper exited while the board was open'
        elif args.journey == 'talk':
            from board_playtest import talk
            with fixture_save(session.lab, args.fixture, untimed=True) as target:
                talk(playtest, target)
        elif args.journey == 'profile':
            playtest.profile(args.fixture)
            return
        playtest.report()


if __name__ == '__main__':
    main()
