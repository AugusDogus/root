#!/usr/bin/env python3
"""Exercise DLC setup and turns in muted, isolated native six-seat matches."""
from collections import Counter, deque
from concurrent.futures import ThreadPoolExecutor
import argparse
import json
import os
from pathlib import Path
import random
import shutil
import sys
import subprocess
import tempfile
import traceback
import time

PROJECT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(PROJECT / 'launcher'))
from main import lock_data
from runtime import GameProcess
from steam import discover
from network import exchange
from selection_messages import latest_selection
from gameplay_driver import choose, disabled_buttons, prompt_id
from expansion_cases import expansion_setup
from gameplay_checks import check_private_snapshots, check_progress, check_victory
from recovery_checks import canonical
from test_budget import require_test_budget
from test_client_support import prepared_lab
from test_diagnostics import atomic_json

BASE = [0, 1, 2, 3, 6, 7]
MARAUDER = [14, 15, 8, 9, 6, 7]
CASES = [
    ('ai-base', {'Factions': [14, 15, 0, 1, 2, 3], 'AI': [None, None, 0, 1, 2, 1]}),
    ('ai-expansions', {'Factions': [0, 1, 6, 7, 8, 9], 'AI': [None, None, 1, 2, 0, 1], 'Map': 2, 'Deck': 1}),
    ('ai-marauder', {'Factions': [2, 3, 14, 15, 0, 1], 'AI': [None, None, 2, 1, 1, 0], 'Map': 3}),
    ('ai-mixed', {'Factions': [14, 15, 10, 11, 2, 3], 'AI': [None, None, None, None, 0, 2]}),
    ('ai-vagabonds', {'Factions': [0, 1, 2, 3, 5, 8], 'AI': [None, 0, 1, None, 2, 1],
        'Characters': [0, 0, 0, 7, 8, 0], 'AdvancedSetup': True}),
    ('ai-solo', {'Factions': BASE, 'AI': [None, 0, 1, 2, 1, 0]}),
    ('ai-vagabond-host', {'Factions': [5, 0, 1, 2, 3, 8], 'AI': [None, 0, 1, 2, 2, 1],
        'Characters': [8, 0, 0, 0, 7, 0]}),
    ('marauder', {'Factions': MARAUDER, 'Map': 2, 'Deck': 1}),
    ('clockwork', {'Factions': [14, 15, 10, 11, 12, 13], 'Map': 3}),
    *[(f'clockwork-traits-{character}', {'Factions': [14, 15, 10, 11, 12, 13], 'Map': 3,
        'BotTraits': [[], [], [0, 1, 2, 3], [0, 1, 2, 3], [0, 1, 2, 3], [0, 1, 2, 3]],
        'VagabotCharacter': character}) for character in (1, 2, 3)],
    ('vagabonds', {'Factions': [0, 1, 2, 3, 5, 8], 'Characters': [0, 0, 0, 7, 8, 0], 'Map': 1, 'Deck': 1, 'Landmarks': [2, 3], 'Hirelings': [20, 21, 22]}),
    ('hirelings-a', {'Factions': BASE, 'Hirelings': [23, 26, 27], 'Landmarks': [0, 1]}),
    ('hirelings-b', {'Factions': BASE, 'Hirelings': [28, 20, 23], 'Landmarks': [4, 5]}),
    ('hirelings-c', {'Factions': MARAUDER, 'Hirelings': [16, 17, 18], 'AdvancedSetup': True}),
    ('hirelings-d', {'Factions': MARAUDER, 'Hirelings': [19, 20, 26], 'Map': 3, 'Deck': 1}),
    ('hirelings-e', {'Factions': [0, 1, 2, 3, 8, 9], 'Characters': [0, 0, 0, 9, 0, 0], 'Hirelings': [24, 25, 23], 'Map': 2}),
    # Keep the original failing table replayable as the random generator evolves.
    ('protector', {'Factions': [14, 15, 9, 1, 7, 0], 'Map': 3, 'Deck': 1, 'AdvancedSetup': True,
                   'Hirelings': [20, 19, 26], 'Landmarks': [3, 4]}),
    *[(f'vagabond-pair-{first}', {'Factions': [0, 1, 2, 3, 5, 8], 'Characters': [0, 0, 0, first, first + 1, 0]}) for first in (1, 3, 5)],
]


def human_seats(setup):
    return [seat for seat, faction in enumerate(setup['Factions'])
            if not 10 <= faction <= 13 and setup.get('AI', [None] * 6)[seat] is None]


def read_seats(clients, request, cursors, selections):
    # Poll concurrently like real guests. Keep seat order stable when
    # choosing a move, regardless of the order the sockets finish in.
    def read(seat):
        cursor = cursors[seat]
        action = {'op': 'join'} if cursor is None else {'op': 'poll', 'after': cursor}
        reply = request(seat, action)
        assert reply['ok'], (seat + 1, action['op'], reply.get('error'))
        return seat, reply

    replies = {}
    for seat, reply in clients.map(read, cursors):
        cursors[seat] = reply['next']
        selections[seat] = latest_selection(reply, None if reply['reset'] else selections[seat])
        replies[seat] = reply
    return replies


def finish_match(report, replies, request, decisions_by_seat):
    assert all(not reply['reset'] for reply in replies.values()), 'Expected live results before rejoining'
    winner, standings, counts = check_victory([replies[seat] for seat in range(6)])
    assert all(decisions_by_seat[seat] > 0 for seat in range(6)), 'A seat never made a decision'
    rejoined = [request(seat, {'op': 'join'}) for seat in range(6)]
    assert all(reply['ok'] and reply['reset'] and len(reply['messages']) == 2 for reply in rejoined)
    restored_winner, restored, _ = check_victory(rejoined)
    assert restored == standings and restored_winner == winner, 'Rejoining changed the final results'
    report.update(winnerSeat=winner, liveAndRejoinedStandingsAgree=True, nativeLogCounts=dict(counts),
                  standings=[{key: row[key] for key in ('faction', 'score', 'didWin', 'wasDominanceWin')}
                             for row in standings])


def run_case(lab, name, setup, seed, resume_checkpoint=None, *, clients, to_victory=False, exercise_disabled=False, continuous=False):
    setup_file = lab / 'host/match-setup.json'
    scratch = tempfile.TemporaryDirectory(prefix='dlc-recovery-', dir=lab)
    recover = resume_checkpoint or name.startswith(('clockwork', 'ai-')) or name == 'vagabond-pair-1' or (
        name.startswith('seed-') and not continuous)
    checkpoint = Path(scratch.name) / 'checkpoint.json' if recover else None
    if resume_checkpoint:
        shutil.copy2(resume_checkpoint, checkpoint)
    with setup_file.open('x') as file:
        json.dump(setup, file)
    game = None
    endpoint = None
    report = {'name': name, 'status': 'failed', 'setup': setup, 'seed': seed, 'autosave': checkpoint is not None}
    prompts = Counter()
    decisions_by_seat = Counter()
    recent = deque(maxlen=60)
    disabled_checks = []
    latest = None
    try:
        (lab / 'host/results/server/pending.json').unlink(missing_ok=True)
        game = GameProcess(discover(), lab / 'host', 'server', headless=True, save=checkpoint,
                           resume=resume_checkpoint is not None, test_seed=seed)
        endpoint = game.endpoint()
        def request(seat, body):
            return json.loads(exchange(endpoint['port'], json.dumps({**body, 'token': endpoint['tokens'][seat]}).encode()))
        humans = human_seats(setup)
        for seat in set(range(6)) - set(humans):
            response = request(seat, {'op': 'join'})
            assert response == {'ok': False, 'error': 'BotSeat'}, f"AI seat {seat + 1}: ok={response.get('ok')}, error={response.get('error')}"
        rng = random.Random(seed)
        undo_ids = set()
        cursors = {seat: None for seat in humans}
        selections = {seat: None for seat in humans}
        # A six-seat Winter game can still be scoring after 3,000 moves.
        limit = 6000 if to_victory else 400
        for step in range(limit + 1):
            replies = read_seats(clients, request, cursors, selections)
            latest = replies[humans[0]]
            deadline = time.monotonic() + 30
            while not any(selections.values()) and not latest['gameOver'] and time.monotonic() < deadline:
                # Some native AI decisions finish on subsequent Unity frames.
                time.sleep(.1)
                replies = read_seats(clients, request, cursors, selections)
                latest = replies[humans[0]]
            assert [item['faction'] for item in latest['roster']] == setup['Factions']
            scores = tuple(item['score'] for item in latest['roster'])
            if step and step % 40 == 0:
                print(f'{name}: {step} human decisions accepted, scores {scores}', flush=True)
            assert latest['setup']['Map'] == setup.get('Map', 0)
            assert latest['setup']['Deck'] == setup.get('Deck', 0)
            assert latest['setup']['AdvancedSetup'] == setup.get('AdvancedSetup', False)
            assert set(latest['setup']['Hirelings']) == set(setup.get('Hirelings', []))
            assert set(latest['setup']['Landmarks']) == set(setup.get('Landmarks', []))
            assert latest['setup']['Characters'] == setup.get('Characters', [0] * 6)
            assert latest['setup']['AI'] == setup.get('AI', [None] * 6)
            for seat, difficulty in enumerate(setup.get('AI', [None] * 6)):
                if difficulty is not None:
                    assert latest['lobby'][seat]['State'] == 'AI · ' + ['Easy', 'Medium', 'Hard'][difficulty]
            assert latest['setup']['BotTraits'] == setup.get('BotTraits', [[] for _ in range(6)])
            assert latest['setup']['VagabotCharacter'] == setup.get('VagabotCharacter', 1)
            if to_victory and latest['gameOver']:
                finish_match(report, replies, request, decisions_by_seat)
                if exercise_disabled:
                    assert disabled_checks, 'No disabled button was exercised during this match'
            covered = name != 'clockwork' and step >= 120 and all(decisions_by_seat[seat] >= 3 for seat in humans)
            if latest['gameOver'] or (covered and not to_victory):
                report.update(status='passed', gameOver=latest['gameOver'])
                break
            if step == limit:
                missing = 'a winner' if to_victory or name == 'clockwork' else 'the required seat coverage'
                raise RuntimeError(f'Reached {limit} decisions without {missing}')
            if to_victory and step % 100 == 0:
                check_private_snapshots(endpoint)
                report.setdefault('privateViewsCheckedAt', []).append(step)
            active = [(seat, selection) for seat, selection in selections.items() if selection is not None]
            if len(active) > 1:
                report['simultaneousDecisions'] = report.get('simultaneousDecisions', 0) + 1
            if not active:
                raise RuntimeError('No human selection or game end after waiting 30 seconds for native AI')
            if step >= (15 if name.startswith('ai-') else 60) and checkpoint is not None and 'recovery' not in report:
                assert json.loads(checkpoint.read_text())['Version'] == 4, 'New saves must reject older mods without AI seat ownership'
                snapshots = {seat: request(seat, {'op': 'join'}) for seat in humans}
                # Snapshot only at a pending human choice, after native AI has settled.
                old_endpoint = endpoint
                game.close()
                game = GameProcess(discover(), lab / 'host', 'server', headless=True, save=checkpoint, resume=True)
                endpoint = game.endpoint()
                for seat in humans:
                    restored = request(seat, {'op': 'join'})
                    assert restored['setup'] == replies[seat]['setup'], 'Saved DLC settings changed'
                    assert restored['roster'] == replies[seat]['roster'], 'Saved factions changed'
                    assert canonical(restored['messages']) == canonical(snapshots[seat]['messages']), f'Seat {seat + 1} changed after recovery'
                    cursors[seat] = restored['next']
                    selections[seat] = latest_selection(restored)
                    assert json.loads(exchange(endpoint['port'], json.dumps({'op': 'join', 'token': old_endpoint['tokens'][seat]}).encode())) == {'ok': False, 'error': 'Unauthorized'}
                for seat in set(range(6)) - set(humans):
                    assert request(seat, {'op': 'join'}) == {'ok': False, 'error': 'BotSeat'}
                if len(humans) == 6:
                    check_private_snapshots(endpoint)
                    report['recoveredPrivateViewsChecked'] = True
                report['recovery'] = 'Settings, bot seats, human snapshots and pending decisions preserved; old tokens rejected'
                active = [(seat, selection) for seat, selection in selections.items() if selection is not None]
            seat, selection = active[0]
            prompt = prompt_id(selection)
            if to_victory:
                check_progress(recent, seat, prompt, scores)
            action = choose(selection, rng, undo_ids)
            if (exercise_disabled and selection['name'] == 'ArchetypeCustomChoiceRequired'
                    and action['choice'] is not None and prompt not in disabled_checks):
                disabled = disabled_buttons(selection['value']['buttons'])
                if disabled:
                    # Immediately send the enabled choice with the same counter.
                    # Rejection must leave the original decision playable.
                    denied = request(seat, {**action, 'choice': min(disabled)})
                    assert denied == {'ok': False, 'error': 'InvalidTarget'}, f'Disabled button accepted for {prompt}'
                    disabled_checks.append(prompt)
            response = request(seat, action)
            if response != {'ok': True}:
                failure = Path(os.environ['ROOT_TEST_RUN_DIR']) / f'{name}-failed-action.json'
                failure.write_text(json.dumps({'selection': selection, 'action': action, 'response': response}, indent=2))
                raise RuntimeError(f'{prompt}: {response}')
            prompts[prompt] += 1
            decisions_by_seat[seat] += 1
        return report
    except Exception:
        failure_name = name + ('-replay' if resume_checkpoint else '')
        evidence = Path(os.environ['ROOT_TEST_RUN_DIR'])
        report['error'] = traceback.format_exc()
        if latest is not None:
            report['actualSetup'] = latest['setup']
            report['scores'] = [player['score'] for player in latest['roster']]
            (evidence / f'{failure_name}-failed-replies.json').write_text(json.dumps(replies))
        if checkpoint is not None and checkpoint.exists():
            shutil.copy2(checkpoint, evidence / f'{failure_name}-failed-checkpoint.json')
        for filename in ('player.log',):
            diagnostic = lab / 'host/results/server' / filename
            if diagnostic.exists():
                shutil.copy2(diagnostic, evidence / f'{failure_name}-{filename}')
        plugin_log = lab / 'host/game/BepInEx/LogOutput.log'
        if plugin_log.exists():
            shutil.copy2(plugin_log, Path(os.environ['ROOT_TEST_RUN_DIR']) / f'dlc-{failure_name}-error.log')
        return report
    finally:
        report.update(prompts=dict(prompts), decisions=sum(decisions_by_seat.values()), decisionsBySeat=dict(decisions_by_seat))
        if exercise_disabled:
            report['disabledChecks'] = disabled_checks
        if endpoint is not None and game.process.poll() is None:
            try:
                exchange(endpoint['port'], json.dumps({'op': 'shutdown', 'token': endpoint['controlToken']}).encode())
                game.process.wait(timeout=15)
            except (OSError, TimeoutError, subprocess.TimeoutExpired):
                pass
        try:
            if game is not None:
                game.close()
        finally:
            setup_file.unlink(missing_ok=True)
            scratch.cleanup()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('cases', nargs='*', help='Case names; omit to test all configurations')
    parser.add_argument('--seeds', type=int, nargs='+', help='Generate a six-seat table per seed with a host restart by default')
    parser.add_argument('--continuous', action='store_true', help='Play seeded games to victory without autosaving or restarting')
    parser.add_argument('--resume-checkpoint', type=Path, help='Replay one case from a disposable copy of a failed checkpoint')
    parser.add_argument('--prepared-run', help='Use a release-lab prepared in this private test run')
    parser.add_argument('--to-victory', action='store_true', help='Require six playable seats and matching final results through rejoin')
    parser.add_argument('--exercise-disabled', action='store_true', help='Verify a disabled button is rejected before a legal choice')
    args = parser.parse_args()
    if set(args.cases) - {name for name, _ in CASES}:
        parser.error('Unknown DLC case name')
    if args.seeds and (args.cases or len(set(args.seeds)) != len(args.seeds) or not all(0 <= seed < 2**31 for seed in args.seeds)):
        parser.error('Use distinct non-negative 32-bit signed seeds without named cases.')
    if args.resume_checkpoint and (len(args.seeds or args.cases) != 1 or not args.resume_checkpoint.is_file()):
        parser.error('--resume-checkpoint requires one case and an existing checkpoint')
    if args.continuous and (not args.seeds or not args.to_victory or args.resume_checkpoint):
        parser.error('--continuous requires --seeds and --to-victory with no existing checkpoint')
    if args.to_victory and not args.seeds and (not args.cases or any(len(human_seats(setup)) != 6 for name, setup in CASES if name in args.cases)):
        parser.error('Choose six-human cases for --to-victory, such as hirelings-d and vagabonds.')
    if args.exercise_disabled and not args.to_victory:
        parser.error('--exercise-disabled requires --to-victory.')
    require_test_budget()
    os.umask(0o077)
    lab = prepared_lab(args.prepared_run) if args.prepared_run else PROJECT / '.lab/steam-game-probe'
    reports = []
    directory = Path(os.environ['ROOT_TEST_RUN_DIR']) if args.to_victory or args.prepared_run or args.seeds else PROJECT / 'results'
    if args.seeds:
        cases = [(f'seed-{seed}', expansion_setup(seed), seed) for seed in args.seeds]
    else:
        seed = int(os.environ.get('ROOT_DLC_TEST_SEED', '12345'))
        cases = [(name, setup, seed) for name, setup in CASES]
    summary = directory / 'dlc-tests.json'
    previous = json.loads(summary.read_text()) if summary.exists() else []
    by_name = {report['name']: report for report in previous}
    with lock_data(lab), ThreadPoolExecutor(max_workers=6) as clients:
        if not args.prepared_run:
            shutil.copy2(PROJECT / 'engine-probe/bin/Debug/net6.0/EngineProbe.dll', lab / 'host/game/BepInEx/plugins/EngineProbe.dll')
        for name, setup, seed in cases:
            if args.cases and name not in args.cases:
                continue
            print(f'Testing {name}…', flush=True)
            report = run_case(lab, name, setup, seed, args.resume_checkpoint, clients=clients, to_victory=args.to_victory,
                              exercise_disabled=args.exercise_disabled, continuous=args.continuous)
            reports.append(report)
            by_name[name] = report
            atomic_json(directory / f'dlc-{name}-test.json', report)
            atomic_json(summary, [by_name[name] for name, _, _ in cases if name in by_name])
            print(json.dumps({key: report[key] for key in ('name', 'status', 'decisions', 'gameOver', 'winnerSeat')
                              if key in report}), flush=True)
    if any(report['status'] != 'passed' for report in reports):
        raise SystemExit(1)


if __name__ == '__main__':
    main()
