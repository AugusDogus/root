#!/usr/bin/env python3
"""Native six-seat board and move over Steam P2P, isolated and muted."""
import argparse
from contextlib import closing, contextmanager
import json
import os
import random
from pathlib import Path
import shutil
import socketserver
import sys
import threading

PROJECT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(PROJECT / 'launcher'))
from main import lock_data
from runtime import GameProcess
from steam import discover
from gameplay_checks import board_positions, check_private_snapshots
from recovery_checks import canonical
from selection_messages import latest_selection
from gameplay_driver import choose
from test_budget import require_test_budget
from test_client_support import exchange, prepared_lab
from test_diagnostics import Diagnostics, atomic_json


def request(endpoint, seat, op, **fields):
    reply = exchange(endpoint, {'op': op, 'token': endpoint['tokens'][seat], **fields})
    assert reply['ok'], (seat + 1, op, reply.get('error'))
    return reply


def riverfolk_setup(endpoint):
    rng = random.Random(12345)
    undo_ids = set()
    for _ in range(80):
        replies = [request(endpoint, seat, 'join') for seat in range(6)]
        if replies[5]['offer'] and replies[5]['offer']['Targets']:
            return
        active = [(seat, choice) for seat, reply in enumerate(replies) if (choice := latest_selection(reply))]
        if len(active) != 1:
            raise AssertionError('Expected one setup decision before Riverfolk placement.')
        seat, selection = active[0]
        offer = replies[seat]['offer']
        if offer and offer['Targets']:
            choice = {'op': 'choose', 'counter': offer['Counter'], 'source': offer['Source'], 'target': offer['Targets'][0]}
        else:
            choice = choose(selection, rng, undo_ids)
        assert request(endpoint, seat, **choice) == {'ok': True}
    raise AssertionError('Riverfolk setup not reached.')


@contextmanager
def lost_reply(endpoint, *, snapshot_only=False):
    """Cut one committed move's loopback reply. Keep Steam and the native host real."""
    operations = []
    caught_up = []

    class Forward(socketserver.StreamRequestHandler):
        def handle(self):
            self.connection.settimeout(10)
            body = json.loads(self.rfile.readline(65537))
            if body.get('token') != endpoint['tokens'][5] or body.get('op') not in ('join', 'poll', 'targets'):
                raise AssertionError('Unexpected private test request')
            operations.append(body['op'])
            recovering = body['op'] == 'join' and 'targets' in operations
            if recovering and snapshot_only:
                # Simulate a host whose history has expired. Its ordinary
                # join always sends the current private snapshot.
                body.pop('resumeAfter', None)
            result = exchange(endpoint, body)
            if recovering:
                caught_up.append(result.get('reset'))
            if body['op'] == 'targets' and result == {'ok': True}:
                self.wfile.write(b'{"ok":tr')
                return
            self.wfile.write(json.dumps(result).encode() + b'\n')

    with socketserver.TCPServer(('127.0.0.1', 0), Forward) as proxy:
        thread = threading.Thread(target=proxy.serve_forever, daemon=True)
        thread.start()
        try:
            yield {**endpoint, 'port': proxy.server_address[1]}
        finally:
            proxy.shutdown()
            thread.join()
    assert operations.count('targets') == 1, 'A move was repeated after losing its reply'
    assert 'join' in operations[operations.index('targets') + 1:], 'Guest missed the post-move rejoin'
    assert caught_up == [snapshot_only], 'The host did not serve the expected private update or snapshot'


def play_guest(installation, lab, endpoint, capture, *, proxy=None):
    before = request(endpoint, 5, 'join')
    config = lab / 'client/steam-config.json'
    evidence = lab / 'client/results/client-probe/test-results.json'
    frame = evidence.parent / 'screen-9.png'
    last_frame = frame.stat().st_mtime_ns if frame.exists() else None
    evidence.unlink(missing_ok=True)
    with config.open('x') as file:
        json.dump({'port': (proxy or endpoint)['port'], 'tokens': endpoint['tokens'],
                   'loseAcknowledgement': proxy is not None}, file)
    try:
        with closing(GameProcess(installation, lab / 'client', 'steam-client-probe', headless=True)) as client:
            code = client.process.wait(timeout=420)
            result = json.loads(evidence.read_text())
            assert code == 0 and result['status'] == 'passed' and result['players'] == 6, 'Guest board did not complete'
            assert result['reconnected'] and result['submitted']
            assert result['accepted'] == (0 if proxy else 1), 'Unexpected number of acknowledged moves'
            assert result['recoveries'] >= (2 if proxy else 1)
            assert result['submittedCounter'] == before['offer']['Counter']
            assert result['submittedTarget'] in before['offer']['Targets']
            assert frame.stat().st_mtime_ns != last_frame, 'The guest did not capture a new board'
            shutil.copy2(frame, capture)
    finally:
        config.unlink(missing_ok=True)
    remote = request(endpoint, 5, 'join')
    assert result['localAccount'] == remote['roster'][5]['account']
    assert (remote['offer']['Counter'] if remote['offer'] else None) == result['counter']
    old, new = board_positions(before), board_positions(remote)
    target = result['submittedTarget']
    assert [key for key in old if old[key] != new[key]] == [target], 'Unexpected clearing changed'
    assert len(new[target]) == len(old[target]) + 1, 'Expected one Riverfolk warrior'
    state = next(message['value']['msg']['value'] for message in remote['messages']
                 if message['name'] == 'SequenceMessage' and message['value']['msg']['name'] == 'SerializedGameState')
    board = next(entity for entity in state['entities']['children'] if entity['entityName'] == 'Board')
    owner = remote['roster'][5]['account']
    stacks = [sum(piece['entityName'] == 'Warrior' and piece['owningPlayerID'] == owner
                  for piece in node.get('children', [])) for node in board['children']]
    expected = sorted(str(size) for size in stacks if size)
    assert expected and sorted(result['renderedRiverfolk']) == expected, (
        'Guest warrior counts disagree with the saved board', result['renderedRiverfolk'], expected)
    assert result['nextSelectionReady'], 'The guest cannot make the next placement'
    return result


def recover(installation, lab, endpoint, before, save, diagnostics, *, lose_ack, snapshot_only):
    with closing(GameProcess(installation, lab / 'host', 'server', headless=True, save=save, resume=True)) as host:
        with diagnostics.stage('restore six private snapshots and reject stale credentials'):
            restored = host.endpoint()
            for seat, token in enumerate(endpoint['tokens']):
                assert exchange(restored, {'op': 'join', 'token': token}) == {'ok': False, 'error': 'Unauthorized'}
                after = request(restored, seat, 'join')
                for field in ('gameId', 'setup', 'roster', 'chat', 'messages', 'offer'):
                    assert canonical(before[seat][field]) == canonical(after[field]), f'Seat {seat + 1} changed {field}'
            check_private_snapshots(restored)
        with diagnostics.stage('rejoin the saved game over Steam and place the second warrior'):
            previous = save.read_bytes()
            capture = save.parent / 'resumed-guest.png'
            if lose_ack:
                with lost_reply(restored, snapshot_only=snapshot_only) as proxy:
                    guest = play_guest(installation, lab, restored, capture, proxy=proxy)
            else:
                guest = play_guest(installation, lab, restored, capture)
            assert save.read_bytes() != previous, 'The next move did not update the save'
            check_private_snapshots(restored)
            board = board_positions(request(restored, 5, 'join'))
            for seat in range(5):
                assert board_positions(request(restored, seat, 'join')) == board, f'Seat {seat + 1} missed the new board'
            assert guest['boardReopens'] == int(snapshot_only), 'Unexpected board reloads'
            return guest


def stage_local_build(lab):
    for role in ('host', 'client'):
        game = lab / role / 'game'
        if not game.exists():
            shutil.copytree(PROJECT / '.lab/friends-launcher-test' / role / 'game', game)
        for name in ('EngineProbe.dll', 'EngineProbe.pdb'):
            shutil.copy2(PROJECT / 'engine-probe/bin/Debug/net6.0' / name, game / 'BepInEx/plugins' / name)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--resume', action='store_true', help='Restart the host, rejoin and submit another native move')
    parser.add_argument('--lose-ack', action='store_true', help='Truncate the reply after the last placement commits')
    parser.add_argument('--snapshot-only', action='store_true', help='Simulate expired history after losing the reply')
    parser.add_argument('--prepared-run', help='Use a release-lab prepared in this private test run')
    args = parser.parse_args()
    if args.snapshot_only and not args.lose_ack:
        parser.error('--snapshot-only requires --lose-ack')
    require_test_budget()
    os.umask(0o077)
    diagnostics = Diagnostics.from_environment()
    output = Path(os.environ['ROOT_TEST_RUN_DIR'])
    save = output / 'checkpoint.json' if args.resume else None
    lab = prepared_lab(args.prepared_run) if args.prepared_run else PROJECT / '.lab/steam-game-probe'
    with lock_data(lab):
        if not args.prepared_run:
            stage_local_build(lab)
        installation = discover()
        with closing(GameProcess(installation, lab / 'host', 'server', headless=True, save=save, test_seed=12345)) as host:
            with diagnostics.stage('reach Riverfolk setup'):
                endpoint = host.endpoint()
                riverfolk_setup(endpoint)
                if save:
                    request(endpoint, 5, 'chat', text='Ready to place')
            with diagnostics.stage('interrupt Steam, reconnect and place one warrior'):
                if args.lose_ack and not args.resume:
                    with lost_reply(endpoint, snapshot_only=args.snapshot_only) as proxy:
                        result = play_guest(installation, lab, endpoint, output / 'initial-guest.png', proxy=proxy)
                    assert result['boardReopens'] == int(args.snapshot_only), 'Unexpected board reloads'
                else:
                    result = play_guest(installation, lab, endpoint, output / 'initial-guest.png')
            if save:
                before = [request(endpoint, seat, 'join') for seat in range(6)]
                assert all(reply['chat']['Messages'][-1]['Text'] == 'Ready to place' for reply in before)
                check_private_snapshots(endpoint)
        if save:
            restored = recover(installation, lab, endpoint, before, save, diagnostics,
                               lose_ack=args.lose_ack, snapshot_only=args.snapshot_only)
            atomic_json(output / 'steam-recovery.json', dict(status='passed', reconnects=result['recoveries'] + restored['recoveries'],
                        renderedRiverfolk=restored['renderedRiverfolk'], boardReopens=restored['boardReopens'],
                        nextSelectionReady=restored['nextSelectionReady'],
                        acceptedMoves=2, lostAcknowledgements=int(args.lose_ack),
                        restoredSeats=6, staleCredentialsRejected=6, invitationsSent=0, remotePeerTested=False))
        result.update(transport='SteamNetworkingSockets P2P self-connection', remotePeerTested=False,
                      dedicatedProtonPrefixes=True, invitationsSent=0)
        directory = output if args.prepared_run else PROJECT / 'results'
        atomic_json(directory / 'native-steam-test.json', result)
        print('PASS: native six-seat board and Riverfolk setup move over Steam P2P.')


if __name__ == '__main__':
    main()
