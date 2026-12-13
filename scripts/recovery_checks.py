"""Crash a dedicated lab host and compare all six recovered native snapshots."""
from contextlib import ExitStack
import json
import os
from pathlib import Path
import signal
import subprocess
import time
from test_client_support import exchange, stop


def canonical(value, owner=None):
    # Native loading materializes inherited ownership and reorders attribute
    # dictionaries. Normalize only those representations, preserving card order.
    if isinstance(value, dict):
        if 'entityID' in value:
            value = dict(value)
            value['owningPlayerID'] = value.get('owningPlayerID', owner)
            owner = value['owningPlayerID']
        return {key: canonical(item, owner) for key, item in value.items()}
    if isinstance(value, list):
        result = [canonical(item, owner) for item in value]
        if result and all(isinstance(item, dict) and isinstance(item.get('name'), int) for item in result):
            result.sort(key=lambda item: item['name'])
        return result
    return value


def crash_test_host(project, checkpoint, proc=Path('/proc')):
    group = (proc / 'self/cgroup').read_text().strip()
    if not group.endswith('/root-private-test.service'):
        raise RuntimeError('Crash recovery requires the isolated test service. No process was interrupted.')
    with ExitStack() as stack:
        matches = []
        for process in proc.iterdir():
            if not process.name.isdigit():
                continue
            try:
                if (process / 'comm').read_text().strip() != 'Root.exe':
                    continue
                # Pin this process before inspecting its identity. A reused PID
                # cannot receive the signal if the host exits during inspection.
                handle = os.pidfd_open(int(process.name))
                stack.callback(os.close, handle)
                if (process / 'cgroup').read_text().strip() != group:
                    continue
                env = dict(item.split('=', 1) for item in (process / 'environ').read_text().split('\0') if '=' in item)
                if (env.get('ROOT_LAB_MODE') == 'server' and
                        env.get('ROOT_LAB_SAVE_FILE') == str(checkpoint) and
                        Path(env.get('WINEPREFIX', '')) == project / '.lab/compatdata/pfx'):
                    matches.append(handle)
            except (FileNotFoundError, PermissionError, ProcessLookupError, UnicodeError):
                continue
        if len(matches) != 1:
            raise RuntimeError('Expected exactly one isolated server for this checkpoint. No process was interrupted.')
        signal.pidfd_send_signal(matches[0], signal.SIGKILL)


def crash_and_resume(project, process, endpoint, checkpoint, log):
    before = [exchange(endpoint, {'op': 'join', 'token': token}) for token in endpoint['tokens']]
    evidence = checkpoint.parent / 'recovery-before.json'
    evidence.write_text(json.dumps([reply['messages'] for reply in before], indent=2))
    evidence.chmod(0o600)
    assert checkpoint.is_file() and checkpoint.stat().st_mode & 0o777 == 0o600
    assert json.loads(checkpoint.read_text())['Version'] == 4
    crash_test_host(project, checkpoint)
    stop(process)
    started = time.time()
    resumed = subprocess.Popen(['bash', 'scripts/run-lab.sh', 'server'], cwd=project,
        env={**os.environ, 'ROOT_LAB_SAVE_FILE': str(checkpoint), 'ROOT_LAB_RESUME': '1', 'ROOT_LAB_LIFETIME_SECONDS': '1800'},
        stdout=log, stderr=subprocess.STDOUT, start_new_session=True)
    try:
        deadline = time.monotonic() + 90
        endpoint_file = project / '.lab/results/server/endpoint.json'
        restored = None
        while time.monotonic() < deadline:
            assert resumed.poll() is None, 'Restored host exited before readiness'
            try:
                if endpoint_file.stat().st_mtime >= started:
                    restored = json.loads(endpoint_file.read_text())
                    break
            except (FileNotFoundError, json.JSONDecodeError):
                pass
            time.sleep(0.2)
        assert restored is not None, 'Restored host did not become ready'
        after_messages = []
        for seat, token in enumerate(restored['tokens']):
            after = exchange(restored, {'op': 'join', 'token': token})
            after_messages.append(after['messages'])
            evidence = checkpoint.parent / 'recovery-after.json'
            evidence.write_text(json.dumps(after_messages, indent=2))
            evidence.chmod(0o600)
            assert after['ok'] and after['gameId'] == before[seat]['gameId']
            assert after['roster'] == before[seat]['roster']
            assert canonical(after['messages']) == canonical(before[seat]['messages']), f'Seat {seat + 1} recovered snapshot or pending decision differs'
            assert exchange(restored, {'op': 'join', 'token': endpoint['tokens'][seat]}) == {'ok': False, 'error': 'Unauthorized'}
        return resumed, restored
    except BaseException:
        stop(resumed)
        raise
