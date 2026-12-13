"""Local test transport and process cleanup, without starting a game on import."""
import hashlib
import json
import os
from pathlib import Path
import re
import signal
import socket
import subprocess

TEST_RUNS = Path(__file__).resolve().parents[1] / '.lab/test-runs'


def prepared_lab(run):
    """Use only a pair of copies prepared inside a private test run."""
    if not re.fullmatch(r'\d{8}T\d{6}Z-[0-9a-f]{8}', run):
        raise ValueError('Expected a test run ID, not a data directory.')
    lab = TEST_RUNS / run / 'release-lab'
    if lab.resolve() != lab:
        raise ValueError('A prepared lab cannot be a link.')
    manifest = json.loads((lab / 'prepared.json').read_text())
    for role in ('host', 'client'):
        root = lab / role
        plugin = root / 'game/BepInEx/plugins/EngineProbe.dll'
        if any(path.resolve() != path for path in (plugin, root / 'game/Root.exe', root / 'compatdata/pfx', root / 'results')):
            raise ValueError('The game, prefix and results must stay inside the prepared lab.')
        if hashlib.sha256(plugin.read_bytes()).hexdigest() != manifest['plugin_sha256']:
            raise ValueError(f'The {role} plugin differs from the prepared package.')
    print(f"Testing packaged version {manifest['version']}, plugin {manifest['plugin_sha256']}", flush=True)
    return lab


def exchange(endpoint, payload):
    with socket.create_connection(('127.0.0.1', endpoint['port']), timeout=10) as client:
        client.sendall(json.dumps(payload).encode() + b'\n')
        with client.makefile('rb') as stream:
            return json.loads(stream.readline(4 * 1024 * 1024))


def stop(process):
    try:
        process.wait(timeout=15)
    except subprocess.TimeoutExpired:
        os.killpg(process.pid, signal.SIGTERM)
        process.wait(timeout=15)
