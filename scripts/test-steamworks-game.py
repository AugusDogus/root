#!/usr/bin/env python3
"""Native six-seat board and move over Steam P2P, isolated and muted."""
import argparse
from contextlib import closing
import json
import os
import random
from pathlib import Path
import shutil
import sys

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


def play_guest(installation, lab, endpoint, capture):
    before = request(endpoint, 5, 'join')
    config = lab / 'client/steam-config.json'
    evidence = lab / 'client/results/client-probe/test-results.json'
    frame = evidence.parent / 'screen-9.png'
    last_frame = frame.stat().st_mtime_ns if frame.exists() else None
    evidence.unlink(missing_ok=True)
    with config.open('x') as file:
        json.dump({'port': endpoint['port'], 'tokens': endpoint['tokens']}, file)
    try:
        with closing(GameProcess(installation, lab / 'client', 'steam-client-probe', headless=True)) as client:
            code = client.process.wait(timeout=420)
            result = json.loads(evidence.read_text())
            assert code == 0 and result['status'] == 'passed' and result['players'] == 6, 'Guest board did not complete'
            assert result['reconnected'] and result['submitted'] and result['accepted'] == 1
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
    return result


def recover(installation, lab, endpoint, before, save, diagnostics):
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
            play_guest(installation, lab, restored, save.parent / 'resumed-guest.png')
            assert save.read_bytes() != previous, 'The next move did not update the save'
            check_private_snapshots(restored)
            board = board_positions(request(restored, 5, 'join'))
            for seat in range(5):
                assert board_positions(request(restored, seat, 'join')) == board, f'Seat {seat + 1} missed the new board'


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
    parser.add_argument('--prepared-run', help='Use a release-lab prepared in this private test run')
    args = parser.parse_args()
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
                result = play_guest(installation, lab, endpoint, output / 'initial-guest.png')
            if save:
                before = [request(endpoint, seat, 'join') for seat in range(6)]
                assert all(reply['chat']['Messages'][-1]['Text'] == 'Ready to place' for reply in before)
                check_private_snapshots(endpoint)
        if save:
            recover(installation, lab, endpoint, before, save, diagnostics)
            atomic_json(output / 'steam-recovery.json', dict(status='passed', reconnects=2, acceptedMoves=2,
                        restoredSeats=6, staleCredentialsRejected=6, invitationsSent=0, remotePeerTested=False))
        result.update(transport='SteamNetworkingSockets P2P self-connection', remotePeerTested=False,
                      dedicatedProtonPrefixes=True, invitationsSent=0)
        directory = output if args.prepared_run else PROJECT / 'results'
        atomic_json(directory / 'native-steam-test.json', result)
        print('PASS: native six-seat board and Riverfolk setup move over Steam P2P.')


if __name__ == '__main__':
    main()
