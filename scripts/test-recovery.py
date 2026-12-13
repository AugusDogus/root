#!/usr/bin/env python3
"""Replay a native pending action from a private copy and verify the result."""
import argparse
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys

from recovery_checks import canonical

PROJECT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(PROJECT / 'launcher'))
from test_budget import require_test_budget


def snapshots(path):
    seats = json.loads(path.read_text())
    assert len(seats) == 6 and all(seats), 'Expected six private snapshots'
    return [[canonical(json.loads(message)) for message in seat] for seat in seats]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    choice = parser.add_mutually_exclusive_group()
    choice.add_argument('--explore', type=Path, help='Checkpoint with two concealed items in a ruin')
    choice.add_argument('--discard-continue', type=Path, help='Checkpoint waiting for an optional discard')
    args = parser.parse_args()
    require_test_budget()
    os.umask(0o077)
    directory = Path(os.environ['ROOT_TEST_RUN_DIR']) / 'recovery'
    directory.mkdir(mode=0o700)
    env = os.environ.copy()
    for name in ('ROOT_LAB_RECOVERY_FIXTURE', 'ROOT_LAB_RECOVERY_ACTION'):
        env.pop(name, None)
    fixture = args.explore or args.discard_continue
    if fixture:
        copy = directory / 'fixture.json'
        with fixture.open('rb') as source, copy.open('xb') as destination:
            shutil.copyfileobj(source, destination)
        env['ROOT_LAB_RECOVERY_FIXTURE'] = str(copy)
        env['ROOT_LAB_RECOVERY_ACTION'] = 'explore' if args.explore else 'discard-continue'
    result = subprocess.run(['bash', 'scripts/run-lab.sh', 'recovery-tests', '6'], cwd=PROJECT, env=env)
    report = json.loads((directory / 'test-results.json').read_text())
    assert report['status'] == 'passed', report
    result.check_returncode()
    if args.explore:
        observations = json.loads((directory / 'explore-visibility.json').read_text())
        assert observations['obfuscated'] and report['explore']
        assert observations['visible'] == [2 if seat == observations['seat'] else 0 for seat in range(6)]
        print('PASS: two concealed items visible only to the explorer and a legal selection accepted')
    elif args.discard_continue:
        assert report['discardContinue']
        print('PASS: discard Continue advances the restored match')
    else:
        assert report['saveData']
        assert snapshots(directory / 'before.json') == snapshots(directory / 'after.json'), 'Restored board or pending response changed'
        print('PASS: six restored snapshots agree and the next placement succeeds')


if __name__ == '__main__':
    main()
