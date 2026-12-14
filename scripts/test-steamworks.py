#!/usr/bin/env python3
"""Probe Root's Steam API in a copied game on its own muted Xvfb display."""
import argparse
import json
import os
from pathlib import Path
import shutil
import secrets
import socketserver
import sys
import threading
import time
from collections import Counter

PROJECT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(PROJECT / 'launcher'))
from main import lock_data
from runtime import GameProcess
from steam import discover


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--stress', action='store_true', help='Drop and truncate accepted replies across five recovering Steam seats')
    stress = parser.parse_args().stress
    os.umask(0o077)
    lab = PROJECT / '.lab/steam-probe'
    with lock_data(lab):
        if not (lab / 'game').exists():
            shutil.copytree(PROJECT / '.lab/friends-launcher-test/client/game', lab / 'game')
        shutil.copy2(PROJECT / 'engine-probe/bin/Debug/net6.0/EngineProbe.dll', lab / 'game/BepInEx/plugins/EngineProbe.dll')
        evidence = lab / 'results/steam-probe/test-results.json'
        evidence.unlink(missing_ok=True)
        pending = evidence.parent / 'move-pending'
        protected = evidence.parent / 'seat-protected'
        for marker in (pending, protected):
            marker.unlink(missing_ok=True)
        tokens = [secrets.token_hex(16) for _ in range(6)]
        blob_length = 4 * 1024 * 1024 - 100
        requests = []
        rounds = 10
        accepted = Counter()

        class Authority(socketserver.StreamRequestHandler):
            def handle(self):
                self.connection.settimeout(5)
                request = json.loads(self.rfile.readline(65537))
                seat = tokens.index(request['token'])
                requests.append((seat, request['op']))
                if stress:
                    join = request['op'] == 'join'
                    if not join:
                        accepted[seat] += 1
                        if request['counter'] != accepted[seat]:
                            raise AssertionError('Out-of-sequence private move')
                        fault = (request['counter'] + seat - 1) % 5
                        if seat == 1 and request['counter'] == 1:
                            pending.touch()
                            deadline = time.monotonic() + 4
                            while not protected.exists() and time.monotonic() < deadline:
                                time.sleep(.025)
                            assert protected.exists(), 'Seat protection check timed out'
                        if fault == 0:
                            return  # accepted, acknowledgement lost
                        if fault == 1:
                            self.wfile.write(b'{"ok":tr')  # no newline
                            return
                        if fault == 2:
                            time.sleep(0.7)
                    self.wfile.write(json.dumps({'ok': True, 'seat': seat, 'accepted': accepted[seat], 'reset': join}).encode() + b'\n')
                    return
                self.wfile.write(json.dumps({'ok': True, 'seat': seat, 'blob': 'x' * blob_length}).encode() + b'\n')

        authority = socketserver.ThreadingTCPServer(('127.0.0.1', 0), Authority)
        thread = threading.Thread(target=authority.serve_forever, daemon=True)
        thread.start()
        config = {'port': authority.server_address[1], 'tokens': tokens, 'blobLength': blob_length}
        if stress:
            config['recoveryRounds'] = rounds
        (lab / 'steam-config.json').write_text(json.dumps(config))
        game = None
        try:
            game = GameProcess(discover(), lab, 'steam-probe', headless=True)
            game.process.wait(timeout=300)
            if not evidence.is_file():
                raise RuntimeError(f'Steam probe did not report a result. Inspect {lab / "results/steam-probe"}.')
            result = json.loads(evidence.read_text())
            expected = [(seat, op) for seat in range(1, 6) for op in ('join', 'poll')] + [(1, 'join')]
            if stress and result['status'] == 'passed':
                assert result['recoveredSnapshots'] == 2 * rounds
                assert result['protectedPendingMove'] and protected.exists()
                assert accepted == Counter({seat: rounds for seat in range(1, 6)})
                expected = [(seat, op) for seat in range(1, 6)
                            for op in ['join'] * (1 + 2 * rounds // 5) + ['targets'] * rounds]
            if result['status'] == 'passed' and sorted(requests) != sorted(expected):
                raise AssertionError('Unexpected requests reached the authority.')
            evidence_copy = Path(os.environ['ROOT_TEST_RUN_DIR']) / 'steam-stress.json' if stress else PROJECT / 'results/steamworks-probe.json'
            evidence_copy.write_text(json.dumps(result, indent=2) + '\n')
            print(json.dumps(result))
            return 0 if result['status'] == 'passed' else 1
        finally:
            if game is not None:
                game.close()
            (lab / 'steam-config.json').unlink(missing_ok=True)
            authority.shutdown()
            authority.server_close()
            thread.join()
            for marker in (pending, protected):
                marker.unlink(missing_ok=True)


if __name__ == '__main__':
    raise SystemExit(main())
