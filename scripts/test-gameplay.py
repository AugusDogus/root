#!/usr/bin/env python3
"""Play six authenticated seats against the native host, stopping on unsupported actions."""
import argparse
from collections import Counter
import json
import os
from pathlib import Path
import random
import shutil
import subprocess
import sys
import time
from recovery_checks import crash_and_resume
from test_client_support import exchange, stop
from gameplay_driver import choose, choose_undo, cancel_destination
from gameplay_checks import check_movement_retry, check_private_snapshots
from gameplay_seats import GameplaySeats
from alliance_actions import AllianceActions

PROJECT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(PROJECT / 'launcher'))
from test_budget import require_test_budget


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--seed', type=int, default=12345)
    parser.add_argument('--steps', type=int, default=1500, help='Maximum decisions before requiring victory')
    parser.add_argument('--restart-at', type=int, help='Autosave, crash the native host at this decision, and resume')
    parser.add_argument('--resume-checkpoint', type=Path, help='Play a private copy of an existing test checkpoint')
    parser.add_argument('--exercise-undo', action='store_true', help='Submit each offered Undo prompt once per seat, then continue to victory')
    parser.add_argument('--exercise-spectators', action='store_true', help='Hand two seats to AI and verify both viewers through victory')
    parser.add_argument('--cancel-movement', action='store_true', help='Cancel a real destination choice and retry the original move')
    parser.add_argument('--alliance-actions', action='store_true', help='Stop after recruiting, organizing, and undoing Organize through the authority')
    args = parser.parse_args()
    if args.steps < 1:
        parser.error('Run at least one decision.')
    if args.restart_at is not None and not 0 < args.restart_at < args.steps:
        parser.error('Restart after a decision and before the decision limit.')
    if args.cancel_movement and (args.exercise_undo or args.alliance_actions):
        parser.error('Run the focused movement check separately from Undo and Alliance tests.')
    if args.exercise_spectators and (args.restart_at or args.resume_checkpoint or args.cancel_movement or args.alliance_actions):
        parser.error('Run the two-spectator match from a new game through victory without restarting.')
    require_test_budget()
    os.umask(0o077)
    output = Path(os.environ['ROOT_TEST_RUN_DIR'])
    endpoint_file = PROJECT / '.lab/results/server/endpoint.json'
    endpoint = None
    decisions = Counter()
    prompts = Counter()
    privacy_checks = []
    undone_prompts = set()
    alliance = AllianceActions() if args.alliance_actions else None
    result = {'status': 'failed', 'seed': args.seed}
    (output / 'test-results.json').write_text(json.dumps({'status': 'running', 'seed': args.seed}) + '\n')
    started = time.time()
    checkpoint = None
    extra = {}
    if args.resume_checkpoint or args.restart_at is not None:
        # The host autosaves during play. Keep both its save and recovery
        # evidence in this run, away from the original reproduction.
        checkpoint = output / 'checkpoint.json'
        if args.resume_checkpoint:
            with args.resume_checkpoint.open('rb') as source, checkpoint.open('xb') as copy:
                shutil.copyfileobj(source, copy)
        extra = {'ROOT_LAB_SAVE_FILE': str(checkpoint), 'ROOT_LAB_RESUME': '1' if args.resume_checkpoint else '0'}
    with (output / 'launch.log').open('w') as log, (output / 'trace.jsonl').open('w') as trace:
        process = subprocess.Popen(['bash', 'scripts/run-lab.sh', 'server'], cwd=PROJECT,
                                   env={**os.environ, 'ROOT_LAB_TEST_SEED': str(args.seed), 'ROOT_LAB_LIFETIME_SECONDS': '1800', **extra},
                                   stdout=log, stderr=subprocess.STDOUT, start_new_session=True)
        try:
            deadline = time.monotonic() + 70
            while time.monotonic() < deadline:
                if process.poll() is not None:
                    raise RuntimeError('Host exited before readiness')
                try:
                    if endpoint_file.stat().st_mtime >= started:
                        endpoint = json.loads(endpoint_file.read_text())
                        break
                except (FileNotFoundError, json.JSONDecodeError):
                    pass
                time.sleep(0.2)
            if endpoint is None:
                raise TimeoutError('Host did not become ready')
            rng = random.Random(args.seed)
            undo_ids = set()
            seats = GameplaySeats(endpoint)
            previous_prompt = None
            previous_move = None
            repeated = 0
            # The host sends standings on the poll following the winning
            # move. Even the last permitted decision needs that poll.
            for step in range(args.steps + 1):
                if step == args.restart_at:
                    process, endpoint = crash_and_resume(PROJECT, process, endpoint, checkpoint, log)
                    seats = GameplaySeats(endpoint)
                    result['recovery'] = {'decision': step, 'sixSnapshotsAndPendingDecisionsMatch': True, 'oldInvitationsRejected': True}
                    print(f'Recovered after killing the native host at decision {step}; all six seat snapshots match', flush=True)
                replies, active = seats.poll()
                if args.exercise_spectators and step in (40, 100) and step < args.steps and active:
                    seats.resign(active[0][0])
                    replies, active = seats.poll()
                if any(reply['gameOver'] for reply in replies):
                    assert len(replies) == 6 and all(reply['gameOver'] for reply in replies)
                    winner = replies[0]['winner']
                    assert winner is not None and all(reply['winner'] == winner for reply in replies)
                    result['winnerSeat'] = next(i + 1 for i, p in enumerate(replies[0]['roster']) if p['account'] == winner)
                    final_results = []
                    for reply in replies:
                        game_results, = [message['value']['msg']['value'] for message in reply['messages']
                                         if message['name'] == 'SequenceMessage' and message['value']['msg']['name'] == 'GameResults']
                        final_results.append(game_results['results'])
                    assert all(players == final_results[0] for players in final_results), 'All six seats must receive the same final standings'
                    assert len(final_results[0]) == 6
                    assert any(player['didWin'] and (player['score'] >= 30 or player['wasDominanceWin']) for player in final_results[0]), 'Native winner must satisfy a victory condition'
                    log_counts = Counter(attribute['value']['id'] for entry in game_results['actionLog']
                                         for attribute in entry['attributes']
                                         if isinstance(attribute.get('value'), dict) and 'id' in attribute['value'])
                    for expected in ['Log.initiate.battle', 'Log.Roll', 'Log.Casualties']:
                        assert log_counts[expected] > 0, f'Native game log did not demonstrate {expected}'
                    if args.resume_checkpoint is None:
                        assert any(name.startswith('log.buy.service.') and count > 0 for name, count in log_counts.items()), \
                            'Native game log did not demonstrate a completed Riverfolk service purchase'
                    assert all(decisions[seat] > 0 for seat in range(1, 7))
                    if args.exercise_undo:
                        assert undone_prompts, 'Match completed without exercising an offered Undo action'
                    if args.exercise_spectators:
                        assert len(seats.spectators) == 2, 'Expected two different seats to resign'
                        assert all(view.movements > 0 for view in seats.spectators.values()), 'A spectator missed all piece moves'
                        result['spectators'] = {seat + 1: {'updates': view.updates, 'movements': view.movements}
                                                for seat, view in seats.spectators.items()}
                    result['nativeLogCounts'] = dict(log_counts)
                    result['standings'] = [{key: player[key] for key in ['faction', 'score', 'didWin', 'wasDominanceWin']} for player in final_results[0]]
                    for seat, token in enumerate(endpoint['tokens']):
                        joined = exchange(endpoint, {'op': 'join', 'token': token})
                        assert joined['gameOver'] and len(joined['messages']) == 2
                        if seat in seats.spectators:
                            seats.spectators[seat].observe(joined)
                        assert joined['messages'][1]['value']['msg']['name'] == 'GameResults'
                        assert joined['messages'][1]['value']['msg']['value']['results'] == final_results[0], 'A late join must receive the completed match standings'
                    if checkpoint is not None:
                        process, endpoint = crash_and_resume(PROJECT, process, endpoint, checkpoint, log)
                        assert all(exchange(endpoint, {'op': 'join', 'token': token})['gameOver'] for token in endpoint['tokens'])
                        result.setdefault('recovery', {})['finishedMatchRestored'] = True
                    result['status'] = 'passed'
                    break
                if not active:
                    (output / 'terminal-replies.json').write_text(json.dumps(replies, indent=2))
                assert active, 'No pending selection before game over'
                if step == args.steps:
                    result['atLimit'] = {
                        'scores': [player['score'] for player in replies[0]['roster']],
                        'pendingSeats': [seat + 1 for seat, _ in active],
                    }
                    break
                if step % 100 == 0:
                    privacy_checks.append({'step': step, **check_private_snapshots(endpoint)})
                seat, selection = active[0]
                prompt = (seat, selection['value']['prompt']['id'])
                repeated = repeated + 1 if prompt == previous_prompt else 1
                assert repeated < 20, f'Bot made no progress past {prompt} for 20 decisions'
                trace.write(json.dumps({'step': step, 'seat': seat + 1, 'selection': selection}) + '\n')
                trace.flush()
                request = alliance.request(selection, rng, undo_ids) if alliance else None
                undo = choose_undo(selection) if request is None and args.exercise_undo and prompt not in undone_prompts else None
                if undo is not None:
                    request = undo
                    undone_prompts.add(prompt)
                cancel = cancel_destination(selection) if args.cancel_movement else None
                if cancel:
                    assert previous_prompt and previous_prompt[0] == seat and previous_move
                    before = exchange(endpoint, {'op': 'join', 'token': endpoint['tokens'][seat]})
                    request = cancel
                if request is None:
                    request = choose(selection, rng, undo_ids)
                reply = exchange(endpoint, {**request, 'token': endpoint['tokens'][seat]})
                trace.write(json.dumps({'request': request, 'response': reply}) + '\n')
                trace.flush()
                assert reply == {'ok': True}, (seat + 1, selection['value']['prompt']['id'], request, reply)
                decisions[seat + 1] += 1
                prompts[selection['value']['prompt']['id']] += 1
                if cancel:
                    move, retry = check_movement_retry(endpoint, seat, before, cancel, previous_prompt[1], previous_move)
                    trace.write(json.dumps({'request': move, 'response': retry}) + '\n')
                    prompts[previous_prompt[1]] += 1
                    decisions[seat + 1] += 1
                    result.update(status='passed', movementCancel=dict(seat=seat + 1, source=previous_prompt[1],
                                  piecesUnchanged=True, scoreUnchanged=True, retryAccepted=True))
                    break
                previous_prompt, previous_move = prompt, request
                if alliance and alliance.done:
                    result.update(status='passed', allianceActions=alliance.completed)
                    break
            if alliance:
                assert alliance.done, f'Alliance sequence incomplete: {alliance.completed}'
            if args.cancel_movement:
                assert 'movementCancel' in result, 'No cancellable movement was exercised'
            assert result['status'] == 'passed', f'No victory after {args.steps} decisions'
        except Exception as error:
            result.update(status='failed', error=str(error))
            raise
        finally:
            result.update(decisions=dict(decisions), prompts=dict(prompts), privacyChecks=privacy_checks)
            result['undoChecks'] = [{'seat': seat + 1, 'prompt': prompt} for seat, prompt in sorted(undone_prompts)]
            (output / 'test-results.json').write_text(json.dumps(result, indent=2) + '\n')
            if endpoint is not None and process.poll() is None:
                try:
                    exchange(endpoint, {'op': 'shutdown', 'token': endpoint['controlToken']})
                except (OSError, ValueError):
                    pass
            stop(process)
    outcome = 'Alliance recruits, organizes, and undoes Organize' if alliance else 'six-player match reaches victory'
    if args.cancel_movement:
        outcome = 'movement cancellation preserves the board and permits retry'
    print(f'PASS: {outcome} after {sum(decisions.values())} decisions')


if __name__ == '__main__':
    main()
