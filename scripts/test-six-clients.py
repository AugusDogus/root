#!/usr/bin/env python3
"""Render all six native seats on one host, optionally in smaller groups."""
import argparse
from contextlib import ExitStack
import fcntl
import json
import os
from pathlib import Path
import random
import shutil
import subprocess
import sys
import tempfile
import time

from gameplay_checks import check_private_snapshots
from gameplay_driver import choose
from selection_messages import latest_selection
from test_client_support import exchange, stop
from test_diagnostics import atomic_json

PROJECT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(PROJECT / 'launcher'))
from test_budget import available_memory, require_test_budget, RESERVE

PNG_END = bytes.fromhex('49454e44ae426082')


def read_json(path):
    try:
        return json.loads(path.read_text())
    except (FileNotFoundError, json.JSONDecodeError):
        return None


def await_condition(processes, predicate, description, seconds=180):
    deadline = time.monotonic() + seconds
    while time.monotonic() < deadline:
        assert all(process.poll() is None for process in processes), f'{description}: a lab process exited'
        value = predicate()
        if value:
            return value
        time.sleep(0.5)
    raise TimeoutError(description)


def launch(stack, lab, mode, **extra):
    log = stack.enter_context((lab / 'fleet-launch.log').open('w'))
    process = subprocess.Popen(['bash', 'scripts/run-lab.sh', mode], cwd=PROJECT,
        env={**os.environ, 'ROOT_LAB_DIR': str(lab), 'ROOT_LAB_LIFETIME_SECONDS': '1800', **extra},
        stdout=log, stderr=subprocess.STDOUT, start_new_session=True)
    stack.callback(stop, process)
    return process


def start_client(stack, lab, token, port):
    output = lab / 'results/client-probe'
    output.mkdir(parents=True, exist_ok=True)
    with (lab / 'run.lock').open('w') as lock:
        fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
        for name in ['finish', 'submit', 'capture', 'fleet-state.json', 'fleet.png']:
            (output / name).unlink(missing_ok=True)
    with tempfile.NamedTemporaryFile(mode='w', prefix='fleet-invite-', dir=lab, delete=False) as file:
        stack.callback(Path(file.name).unlink, missing_ok=True)
        json.dump({'port': port, 'token': token}, file)
    process = launch(stack, lab, 'client-probe', ROOT_LAB_FLEET_TEST='1', ROOT_CLIENT_CONNECTION=file.name)
    stack.callback((output / 'finish').touch)
    return process


def board(lab, account):
    state = read_json(lab / 'results/client-probe/fleet-state.json')
    if state:
        assert state['error'] is None, 'The private board failed. Check its fleet-launch.log.'
        if state['players'] == 6 and state['scene'] == 'Playmat' and state['account'] == account and state['queued'] == 0:
            return state
    return None


def snapshots(endpoint):
    return [exchange(endpoint, {'op': 'join', 'token': token}) for token in endpoint['tokens']]


def advance(endpoint, seats, states):
    # Later groups join the same game. Drive real setup choices until
    # every seat in this group has a new private event to consume.
    rng = random.Random(12345)
    undo = set()
    for _ in range(20):
        replies = snapshots(endpoint)
        if all(replies[seat]['next'] > states[seat]['cursor'] for seat in seats):
            return replies
        active = [(seat, selection) for seat, reply in enumerate(replies) if (selection := latest_selection(reply))]
        assert len(active) == 1, 'Expected one pending native setup choice'
        seat, selection = active[0]
        action = choose(selection, rng, undo)
        assert exchange(endpoint, {'token': endpoint['tokens'][seat], **action}) == {'ok': True}
    raise AssertionError('The next twenty choices did not reach every active client')


def run_group(host, endpoint, labs, accounts, group, result, output):
    processes = [host]
    states = {}
    with ExitStack() as stack:
        for seat, lab in labs.items():
            prior = int((group / 'memory.current').read_text())
            if prior + result['largestIncrease'] + 512 * 1024**2 > result['memoryLimitBytes']:
                raise MemoryError(f'Stopped before seat {seat + 1} to preserve the test memory limit. '
                                  'Use a smaller --batch-size to check the seats in groups.')
            client = start_client(stack, lab, endpoint['tokens'][seat], endpoint['port'])
            processes.append(client)
            states[seat] = await_condition(processes, lambda: board(lab, accounts[seat]), f'Seat {seat + 1} readiness')
            current = int((group / 'memory.current').read_text())
            result['largestIncrease'] = max(result['largestIncrease'], current - prior)
            result['clientMemoryBytes'].append(current)
            atomic_json(output / 'test-results.json', result)
            print(f'Seat {seat + 1} ready, {len(states)} graphical clients running', flush=True)

        displays = [read_json(PROJECT / '.lab/results/server/display.json')]
        displays += [read_json(lab / 'results/client-probe/display.json') for lab in labs.values()]
        assert len({display['display'] for display in displays}) == len(labs) + 1
        assert all(display['display'] != os.environ.get('DISPLAY') for display in displays)
        if 0 in labs:
            (labs[0] / 'results/client-probe/submit').touch()
            def moved():
                state = board(labs[0], accounts[0])
                return state and state['accepted'] == 1
            await_condition(processes, moved, 'Seat 1 native placement')
            updated = snapshots(endpoint)
        else:
            updated = advance(endpoint, labs, states)

        for seat, lab in labs.items():
            def caught_up():
                state = board(lab, accounts[seat])
                if state and state['cursor'] == updated[seat]['next'] and state['received'] > states[seat]['received']:
                    return state
                return None
            state = await_condition(processes, caught_up, f'Seat {seat + 1} receives placement')
            result['clients'].append(dict(seat=seat + 1, received=state['received'], cursor=state['cursor']))
            (lab / 'results/client-probe/capture').touch()
        check_private_snapshots(endpoint)
        for seat, lab in labs.items():
            image = lab / 'results/client-probe/fleet.png'
            # Require the PNG end marker before copying a live capture.
            await_condition(processes, lambda: image.exists() and image.read_bytes().endswith(PNG_END),
                            f'Seat {seat + 1} screenshot')
            shutil.copyfile(image, output / f'seat-{seat + 1}.png')
        result['groupsChecked'] += 1
        atomic_json(output / 'test-results.json', result)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--batch-size', type=int, choices=(1, 2, 3, 6), default=6,
                        help='Number of graphical clients to keep open together, subject to the same memory cap')
    args = parser.parse_args()
    require_test_budget()
    os.umask(0o077)
    group = Path('/sys/fs/cgroup') / Path('/proc/self/cgroup').read_text().strip().split('::', 1)[1].lstrip('/')
    limit = (group / 'memory.max').read_text().strip()
    if available_memory() < int(limit) + RESERVE:
        raise MemoryError('The six-seat lab needs its test budget and an 8 GiB desktop reserve.')
    output = Path(os.environ['ROOT_TEST_RUN_DIR']) / 'six-clients'
    output.mkdir(mode=0o700)
    labs = [PROJECT / f'.lab/clients/seat-{seat}' for seat in range(1, 7)]
    for seat in range(1, 7):
        subprocess.run(['bash', 'scripts/setup-client-lab.sh', str(seat)], cwd=PROJECT, check=True)
    result = dict(status='running', batchSize=args.batch_size, memoryLimitBytes=int(limit),
                  largestIncrease=0, clientMemoryBytes=[], clients=[], groupsChecked=0)
    atomic_json(output / 'test-results.json', result)
    try:
        with ExitStack() as stack:
            started = time.time()
            host = launch(stack, PROJECT / '.lab', 'server', ROOT_LAB_TEST_SEED='12345')
            endpoint_file = PROJECT / '.lab/results/server/endpoint.json'
            def fresh_endpoint():
                return read_json(endpoint_file) if endpoint_file.exists() and endpoint_file.stat().st_mtime >= started else None
            endpoint = await_condition([host], fresh_endpoint, 'Host readiness')
            try:
                initial = snapshots(endpoint)
                accounts = [player['account'] for player in initial[0]['roster']]
                for start in range(0, 6, args.batch_size):
                    batch = dict(enumerate(labs[start:start + args.batch_size], start))
                    run_group(host, endpoint, batch, accounts, group, result, output)
            finally:
                if host.poll() is None:
                    try:
                        exchange(endpoint, {'op': 'shutdown', 'token': endpoint['controlToken']})
                    except (OSError, ValueError):
                        print('Host shutdown request failed. Stopping the isolated host process.', flush=True)
        result['status'] = 'passed'
        print(f'PASS: six native boards in {result["groupsChecked"]} group(s) on one host', flush=True)
    except (Exception, KeyboardInterrupt) as error:
        result.update(status='failed', error=str(error) or type(error).__name__)
        raise
    finally:
        result['memoryPeakBytes'] = int((group / 'memory.peak').read_text())
        atomic_json(output / 'test-results.json', result)


if __name__ == '__main__':
    main()
