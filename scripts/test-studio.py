#!/usr/bin/env python3
"""Check the limits of the local agent tools without starting Root."""
import json
import socket
import tempfile
import threading
import unittest
from pathlib import Path
from unittest.mock import Mock, patch

from studio import check_request, controls, retain_board, serve, SIZES, InvalidAction, Studio


class StudioTests(unittest.TestCase):
    def test_only_the_new_board_moves_to_its_report(self):
        with tempfile.TemporaryDirectory() as root:
            saves = Path(root) / 'saves'
            saves.mkdir()
            report = Path(root) / 'report'
            report.mkdir()
            name = '2026-12-13_01-02-03_019efa31.json'
            save = saves / name
            save.write_text('board')
            retain_board(saves, {name}, name, report)
            retain_board(saves, set(), '../saves/' + name, report)
            retain_board(saves, set(), None, report)
            self.assertTrue(save.exists())
            retain_board(saves, set(), name, report)
            self.assertEqual((report / name).read_text(), 'board')
            self.assertFalse(save.exists())

    def test_requests_reject_paths_coordinates_and_unbounded_work(self):
        for command in [
            None, [], {}, {'op': 'shutdown'}, {'op': 'open', 'scene': 'setup', 'humans': True},
            {'op': 'open', 'scene': 'setup', 'humans': 0},
            {'op': 'open', 'scene': 'setup', 'humans': 7}, {'op': 'open', 'scene': '/tmp/table', 'humans': 3},
            {'op': 'open', 'scene': 'history', 'humans': 2}, {'op': 'open', 'scene': 'board', 'humans': 3},
            {'op': 'inspect', 'path': 'custom.png'}, {'op': 'profile', 'frames': 10**6},
            {'op': 'press', 'x': 5, 'y': 7}, {'op': 'press', 'name': 1}, {'op': 'press', 'name': ''},
            {'op': 'resize', 'width': 32768, 'height': 1}, {'op': 'resize', 'width': 1280.0, 'height': 800},
        ]:
            with self.subTest(command=command):
                self.assertFalse(check_request(command))
        for width, height in SIZES:
            self.assertTrue(check_request(dict(op='resize', width=width, height=height)))
        for count in range(1, 7):
            self.assertTrue(check_request(dict(op='open', scene='setup', humans=count)))
        self.assertTrue(check_request(dict(op='open', scene='board', humans=1)))

    def test_never_export_a_private_or_external_target(self):
        box = dict(inside=True, reachable=True, enabled=True, x=2, y=2)
        buttons = [dict(name=name, bounds=box) for name in [
            'Get updates', 'Quit game', 'Save 1', 'Invite friends', 'Invite 2', 'Confirm', 'Resign',
            'Send line 1', 'A private name', 'Copy diagnostics', 'Inspect 7', 'Lineup', 'Talk 5']]
        hud = {'controls': [dict(parent='other', name='ShowButton', bounds=box),
                            dict(parent='InGameChatPanel', name='ShowButton', bounds=box)]}
        for flag in ('inside', 'reachable', 'enabled'):
            buttons.append(dict(name='Shuffle', bounds={**box, flag: False}))
        exposed = controls(dict(menuButtons=buttons), hud)
        self.assertEqual([row['name'] for row in exposed], ['Lineup', 'Talk 5', 'Chat'])

    def test_invalid_or_out_of_order_calls_do_not_start_a_client(self):
        with patch('studio.Studio') as worker, self.connection() as client:
            client.settimeout(2)
            with client.makefile('rwb') as handle:
                for request in [{'op': 'inspect'}, {'op': 'press', 'name': 'Quit game'},
                                {'op': 'open', 'scene': '../', 'humans': 6}]:
                    handle.write(json.dumps(request).encode() + b'\n')
                    handle.flush()
                    self.assertFalse(json.loads(handle.readline())['ok'])
                worker.assert_not_called()

    def test_failed_open_releases_its_resources_before_retry(self):
        events = []

        def opening(stack, scene, humans):
            events.append('opened')
            stack.callback(events.append, 'closed')
            raise InvalidAction('Fixture unavailable')

        with patch('studio.Studio', side_effect=opening), self.connection() as client:
            client.settimeout(2)
            with client.makefile('rwb') as handle:
                for _ in range(2):
                    handle.write(b'{"op":"open","scene":"setup","humans":4}\n')
                    handle.flush()
                    self.assertFalse(json.loads(handle.readline())['ok'])
                    self.assertEqual(events[-1], 'closed')
        self.assertEqual(events, ['opened', 'closed', 'opened', 'closed'])

    def test_lost_connection_closes_an_open_client(self):
        stopped = threading.Event()

        def opened(stack, scene, humans):
            stack.callback(stopped.set)
            return Mock(run=Mock(return_value={'screen': scene}))

        with patch('studio.Studio', side_effect=opened), self.connection() as client:
            client.settimeout(2)
            with client.makefile('rwb') as handle:
                handle.write(b'{"op":"open","scene":"home","humans":6}\n')
                handle.flush()
                self.assertTrue(json.loads(handle.readline())['ok'])
                self.assertFalse(stopped.is_set())
        self.assertTrue(stopped.wait(2))

    def test_stale_missing_and_ambiguous_controls_never_get_input(self):
        item = dict(name='Lineup', bounds=dict(inside=True, reachable=True, enabled=True, x=10, y=40))
        for offered, now in [(set(), [item]), ({'Lineup'}, []), ({'Lineup'}, [item, item])]:
            worker = Studio.__new__(Studio)
            worker.window = Mock()
            worker.offered = offered
            worker.read = Mock(return_value=({}, None, now))
            with self.assertRaises(InvalidAction):
                worker.run({'op': 'press', 'name': 'Lineup'})
            worker.window.click.assert_not_called()

    def connection(self):
        client, server = socket.socketpair()

        def run():
            with server, server.makefile('rwb') as stream:
                serve(stream)

        thread = threading.Thread(target=run, daemon=True)
        thread.start()
        self.addCleanup(thread.join, 2)
        return client


if __name__ == '__main__':
    unittest.main()
