#!/usr/bin/env python3
"""Exercise the isolated game input driver without a running display."""
import json
import os
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

from native_window import NativeWindow, display_environment, menu_target
from native_launcher_test import NativeLauncherSession, fixture_save, open_fixture
from playtest import layout_errors, setup_errors


class WindowTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.lab = Path(directory.name)
        self.proc = self.lab / 'proc'
        self.proc.mkdir()
        self.client = self.process(1, 'Root.exe')
        prefix = self.lab / 'client/compatdata/pfx'
        (self.client / 'environ').write_bytes(
            f'ROOT_LAB_MODE=steam-online-test\0WINEPREFIX={prefix}/\0DISPLAY=:104\0XAUTHORITY=/run/pressure-vessel/Xauthority\0'.encode())
        (self.client / 'root/run/pressure-vessel').mkdir(parents=True)
        (self.client / 'root/run/pressure-vessel/Xauthority').touch()
        self.display = self.process(2, 'Xvfb')
        (self.display / 'cmdline').write_bytes(b'Xvfb\0:104\0-screen\0')

    def process(self, pid, name):
        path = self.proc / str(pid)
        path.mkdir()
        (path / 'cgroup').write_text('0::/limited/root-private-test.service\n')
        (path / 'comm').write_text(name + '\n')
        return path

    def test_proton_prefix_and_mount_namespace(self):
        env = display_environment(self.lab, self.proc)
        self.assertEqual(env['DISPLAY'], ':104')
        self.assertEqual(Path(env['XAUTHORITY']), self.client / 'root/run/pressure-vessel/Xauthority')
        self.assertNotIn('WAYLAND_DISPLAY', env)

    def test_never_use_an_unrelated_display(self):
        for process in (self.display, self.client):
            with self.subTest(process=process):
                group = process / 'cgroup'
                original = group.read_text()
                group.write_text('0::/user.slice/other.service\n')
                with self.assertRaises(RuntimeError):
                    display_environment(self.lab, self.proc)
                group.write_text(original)
        (self.display / 'cmdline').write_bytes(b'Xvfb\0:103\0')
        with self.assertRaises(RuntimeError):
            display_environment(self.lab, self.proc)

    def test_never_use_a_player_session(self):
        path = self.client / 'environ'
        path.write_bytes(path.read_bytes().replace(b'steam-online-test', b'steam-menu'))
        with self.assertRaises(RuntimeError):
            display_environment(self.lab, self.proc)

    def test_default_resume_uses_a_disposable_copy(self):
        saves = self.lab / 'saves'
        saves.mkdir()
        original = saves / 'original.json'
        original.write_text('{"Timers":[12],"Initialization":{"options":{"Timers":"1"}}}')
        (saves / 'linked.json').symlink_to(original)
        with fixture_save(self.lab, None, untimed=True) as copy:
            self.assertNotEqual(copy, original)
            data = json.loads(copy.read_text())
            self.assertEqual(data['Timers'], [])
            self.assertEqual(data['Initialization']['options']['Timers'], '0')
            copy.write_text('changed by the authority')
        self.assertFalse(copy.exists())
        self.assertEqual(json.loads(original.read_text())['Timers'], [12])

    def test_refuse_to_click_a_different_save(self):
        original = self.lab / 'original.json'
        original.write_text('{}')
        with fixture_save(self.lab, original) as copy, patch.object(NativeWindow, 'click_menu') as click:
            open_fixture(NativeWindow, copy)
            click.assert_called_once_with('Save 1')
            another = copy.parent / 'newer.json'
            another.write_text('{}')
            later = copy.stat().st_mtime + 10
            os.utime(another, (later, later))
            with self.assertRaisesRegex(RuntimeError, 'disposable'):
                open_fixture(NativeWindow, copy)
            self.assertEqual(click.call_count, 1)
        self.assertTrue(another.exists())

    def test_click_uses_game_window_coordinates(self):
        with patch('native_window.require_test_budget'), patch('native_window.display_environment', return_value={}), \
                patch('subprocess.check_output', side_effect=['123\n', 'X=360\nY=240\nWIDTH=1280\nHEIGHT=800\n']), \
                patch('subprocess.run') as run:
            window = NativeWindow(self.lab)
            window.click(180, 520)
            arguments = run.call_args_list[0].args[0]
            self.assertEqual(arguments[:6], ['xdotool', 'mousemove', '--window', '123', '180', '520'])
            self.assertIn('mousedown', arguments)
            self.assertEqual(run.call_args.args[0], ['xdotool', 'mouseup', '1'])

    def test_menu_key_is_bounded_and_released_after_a_failed_frame(self):
        with patch('native_window.require_test_budget'), patch('native_window.display_environment', return_value={}), \
                patch.object(NativeWindow, 'window', return_value='42'), patch('subprocess.run') as run:
            window = NativeWindow(self.lab)
            with self.assertRaisesRegex(ValueError, 'Unsupported menu key'):
                window.menu_key('F4')
            run.assert_not_called()
            with patch.object(window, 'frame', side_effect=RuntimeError('render failed')):
                with self.assertRaisesRegex(RuntimeError, 'render failed'):
                    window.menu_key('Escape')
            self.assertEqual(run.call_args_list[0].args[0], ['xdotool', 'windowfocus', '--sync', '42', 'keydown', 'Escape'])
            self.assertEqual(run.call_args.args[0], ['xdotool', 'keyup', 'Escape'])

    def test_always_release_if_a_render_fails(self):
        with patch('native_window.require_test_budget'), patch('native_window.display_environment', return_value={}), \
                patch.object(NativeWindow, 'pointer'), patch('subprocess.run') as run:
            window = NativeWindow(self.lab)
            with patch.object(window, 'frame', side_effect=[12, RuntimeError('render failed')]):
                with self.assertRaisesRegex(RuntimeError, 'render failed'):
                    window.click(20, 30)
            self.assertEqual(run.call_args.args[0], ['xdotool', 'mouseup', '1'])

    def test_partial_image_does_not_replace_a_finished_capture(self):
        path = self.lab / 'capture.png'
        path.write_bytes(b'previous')

        def interrupted(arguments, **options):
            Path(arguments[-1]).write_bytes(b'partial')
            raise TimeoutError('capture interrupted')

        with patch('native_window.require_test_budget'), patch('native_window.display_environment', return_value={}), \
                patch.object(NativeWindow, 'window', return_value='123'), patch('subprocess.run', side_effect=interrupted):
            with self.assertRaises(TimeoutError):
                NativeWindow(self.lab).capture(path)
        self.assertEqual(path.read_bytes(), b'previous')
        self.assertEqual(list(self.lab.glob('*.png')), [path])

    def test_request_scene_only_when_a_new_frame_is_available(self):
        with patch('native_window.require_test_budget'), patch('native_window.display_environment', return_value={}):
            window = NativeWindow(self.lab)
            window.output.mkdir(parents=True)
            (window.output / 'ui-audit-state.json').write_text('{"frame":12,"sequence":2}')
            clock = window.output / 'communication-state.json'
            clock.write_text('{"renderedFrame":12}')
            with patch.object(window, 'command', return_value={'frame': 13}) as command:
                self.assertEqual(window.state()['frame'], 12)
                command.assert_not_called()
                clock.write_text('{"renderedFrame":13}')
                window.wait_frame(13)
                command.assert_not_called()
                self.assertEqual(window.state()['frame'], 13)
                command.assert_called_once_with('capture')

    def test_native_callback_errors_fail_even_if_the_menu_opens(self):
        session = NativeLauncherSession(self.lab)
        log = self.lab / 'client/game/BepInEx/LogOutput.log'
        log.parent.mkdir(parents=True)
        for error in ('Exception in IL2CPP-to-Managed trampoline', 'During invoking native->managed trampoline'):
            with self.subTest(error=error):
                log.write_text('[Error  :Il2CppInterop] ' + error)
                session.started = log.stat().st_mtime + 5
                session.check_callbacks()
                session.started = log.stat().st_mtime - 5
                with self.assertRaisesRegex(RuntimeError, 'native UI callback'):
                    session.check_callbacks()

    def test_stopped_client_explains_missing_steam_without_a_menu_timeout(self):
        session = NativeLauncherSession(self.lab)
        log = self.lab / 'client/results/steam-online-test/player.log'
        log.parent.mkdir(parents=True)
        log.write_text('SteamApi_Init failed with NoSteamClient\nException: Steam not found\n')
        (self.lab / 'client/session-status.json').write_text('{"phase":"stopped","error":""}')
        session.started = log.stat().st_mtime + 1
        with self.assertRaisesRegex(RuntimeError, 'client stopped'):
            session.status()
        session.started = log.stat().st_mtime - 1
        with self.assertRaisesRegex(RuntimeError, 'Open Steam'):
            session.status()
        (self.lab / 'client/session-status.json').write_text('{"phase":"menu","error":""}')
        self.assertEqual(session.status()['phase'], 'menu')
        (self.lab / 'client/session-status.json').write_text('{"phase":"stopped","error":""}')
        session.stop()
        self.assertEqual(session.status()['phase'], 'stopped')

    def test_a_crashed_lobby_cannot_configure_the_next_studio(self):
        probe = self.lab / 'client/results/online-setup-probe'
        session = NativeLauncherSession(self.lab)
        session.prepare_probe(probe, fixture_content=True)
        self.assertTrue((probe / 'owned-content.fixture').is_file())
        (probe / 'fixture-ownership-active').touch()
        (probe / 'command.txt').write_text('create')
        (probe / 'lobby-command.txt').write_text('start')
        session.prepare_probe(probe, fixture_content=False)
        self.assertEqual(list(probe.iterdir()), [])

    def test_reject_offscreen_and_occluded_buttons(self):
        bounds = dict(x=123, y=456, inside=True, enabled=True, reachable=True)
        button = dict(name='Match', bounds=bounds)
        self.assertEqual(menu_target([button], 'Match'), (123, 456))
        for field in ('inside', 'enabled', 'reachable'):
            with self.subTest(field=field):
                self.assertIsNone(menu_target([dict(button, bounds=dict(bounds, **{field: False}))], 'Match'))
        self.assertIsNone(menu_target([button], 'Back'))
        with self.assertRaises(ValueError):
            menu_target([button, button], 'Match')

    def test_touching_edges_are_not_overlaps(self):
        first = dict(x=40, y=60, width=80, height=40, inside=True, enabled=True, reachable=True)
        def problems(x):
            return layout_errors({'menuButtons': [dict(bounds=first), dict(bounds=dict(first, x=x))]})
        self.assertEqual(problems(120), [])
        self.assertEqual(problems(119), ['buttons 1 and 2 overlap'])

    def test_clipped_and_offscreen_text(self):
        bounds = dict(left=0, right=640, top=400, bottom=100)
        label = dict(bounds=bounds, isTextOverflowing=False, isTextTruncated=False)
        def problems(**changes):
            return layout_errors(dict(menuLabels=[dict(label, **changes)], width=640, height=400))
        self.assertEqual(problems(), [])
        self.assertEqual(problems(isTextTruncated=True), ['label 1 is clipped'])
        self.assertEqual(problems(isTextOverflowing=True), ['label 1 is clipped'])
        self.assertEqual(problems(bounds=dict(bounds, right=656)), ['label 1 extends outside window'])

    def test_visible_center_does_not_imply_visible_faction(self):
        viewport = dict(left=30, right=300, bottom=100, top=350)
        bounds = dict(x=58, y=190, width=80, height=65, enabled=True, reachable=True)
        setup = dict(picker=dict(maxHumans=6, scrolls=[dict(viewport=viewport)],
                                 factions=[dict(name='Test', bounds=bounds)]))
        self.assertEqual(setup_errors(setup, 400), ['Test extends beyond the visible faction list'])
        bounds['x'] = 80
        self.assertEqual(setup_errors(setup, 400), [])


if __name__ == '__main__':
    unittest.main()
