#!/usr/bin/env python3
"""Verify native package contents, then prepare real game copies from embedded files."""
import argparse
from contextlib import closing
import hashlib
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile

PROJECT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(PROJECT / 'launcher'))
from steam import VERSION, discover
from runtime import GameProcess
from test_budget import require_test_budget
from test_diagnostics import Diagnostics
from appimage_package import appimage_name, validate_appimage
from gameplay_checks import check_private_snapshots
from recovery_checks import canonical
from test_client_support import exchange
from windows_installer import installer_name, validate_installer


def main():
    require_test_budget()
    os.umask(0o077)
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--fresh', action='store_true')
    parser.add_argument('--data', type=Path, help='Keep the fresh copies in a new lab directory after this run')
    args = parser.parse_args()
    diagnostics = Diagnostics.from_environment()
    executable = PROJECT / 'dist' / appimage_name(VERSION)
    command = [executable, '--appimage-extract-and-run']
    with diagnostics.stage('native package integrity'):
        validate_appimage(executable)
        assert subprocess.check_output([*command, '--version'], text=True).strip() == VERSION
        validate_installer(PROJECT / "dist" / installer_name(VERSION))
        for line in (PROJECT / 'dist/SHA256SUMS').read_text().splitlines():
            expected, name = line.split('  ', 1)
            assert hashlib.sha256((PROJECT / 'dist' / name).read_bytes()).hexdigest() == expected
        licenses = diagnostics.directory / 'dependency-notices'
        subprocess.run([*command, '--headless', '--licenses', licenses], check=True, timeout=20)
        assert (licenses / 'THIRD-PARTY-NOTICES.txt').stat().st_size > 1000
        assert (licenses / 'dependency-sources.zip').is_file()
    if not args.fresh:
        return
    if args.data:
        check_preparation(command, diagnostics, args.data.resolve())
    else:
        with tempfile.TemporaryDirectory(dir=diagnostics.directory) as scratch:
            check_preparation(command, diagnostics, Path(scratch) / 'fresh')


def check_preparation(command, diagnostics, lab):
    if lab.exists():
        raise FileExistsError(f'{lab} already exists. Preserve it and choose a new dedicated fresh-test directory.')
    prepare = [*command, '--headless', '--prepare-only', '--data', lab]
    bindings = {}
    with diagnostics.stage('fresh offline preparation and binding generation'):
        subprocess.run(prepare, check=True, timeout=1250)
        manifest = json.loads((lab / 'prepared.json').read_text())
        assert manifest['version'] == VERSION
        for role in ('host', 'client'):
            root = lab / role
            plugin = root / 'game/BepInEx/plugins/EngineProbe.dll'
            assert hashlib.sha256(plugin.read_bytes()).hexdigest() == manifest['plugin_sha256']
            for path in (root / 'bindings-ready', root / 'game/BepInEx/interop/tuber-canis.dll'):
                assert path.is_file()
                bindings[path] = path.stat().st_mtime_ns
            config = (root / 'game/BepInEx/config/BepInEx.cfg').read_text()
            assert 'UnityBaseLibrariesSource = 2022.3.62.zip' in config
            log = (root / 'game/BepInEx/LogOutput.log').read_text()
            assert 'Downloading unity base libraries' not in log
            assert 'Private launcher bindings ready' in log
    # Exercise the plugin extracted from the AppImage. Do not replace it
    # with a local build, even if the working tree changed after packaging.
    installation = discover()
    save = lab / 'saves' / 'packaged-game.json'
    with diagnostics.stage('start the packaged host and place the keep'):
        save.parent.mkdir(mode=0o700, exist_ok=True)
        with closing(GameProcess(installation, lab / 'host', 'server', headless=True, save=save, test_seed=12345)) as game:
            endpoint = game.endpoint()
            assert len(endpoint['tokens']) == 6
            assert exchange(endpoint, {'op': 'chat', 'token': endpoint['tokens'][5], 'text': 'Ready'})['ok']
            place(endpoint, 'MarquiseDeCatSetup.ChooseStarting')
            before = [exchange(endpoint, {'op': 'join', 'token': token}) for token in endpoint['tokens']]
            assert all(seat['ok'] and seat['chat']['Messages'][-1]['Text'] == 'Ready' for seat in before)
    with diagnostics.stage('reuse local bindings and preserve a save on the next launch'):
        original = save.read_bytes()
        subprocess.run(prepare, check=True, timeout=60)
        assert save.read_bytes() == original
        for path, modified in bindings.items():
            assert path.stat().st_mtime_ns == modified, f'Regenerated {path} on the second launch'
    with diagnostics.stage('reopen all six private views and place the sawmill'):
        with closing(GameProcess(installation, lab / 'host', 'server', headless=True, save=save, resume=True)) as game:
            restored = game.endpoint()
            assert len(restored['tokens']) == 6
            for seat, token in enumerate(restored['tokens']):
                stale = exchange(restored, {'op': 'join', 'token': endpoint['tokens'][seat]})
                assert stale == {'ok': False, 'error': 'Unauthorized'}
                after = exchange(restored, {'op': 'join', 'token': token})
                for field in ('gameId', 'roster', 'chat', 'messages'):
                    assert canonical(before[seat][field]) == canonical(after[field]), f'Seat {seat + 1} changed {field}'
            check_private_snapshots(restored)
            place(restored, '.Sawmill')
            assert save.read_bytes() != original
    print(json.dumps({'status': 'passed', 'nativeExecutable': True, 'bundledDependencies': True,
                      'freshCopiesPrepared': True, 'localBindingsGenerated': True,
                      'reusedBindings': True, 'preservedSave': True,
                      'packagedHostResumed': True, 'privateSeats': 6,
                      'unityDependencyDownload': False, 'gameMenuOpened': False}), flush=True)


def place(endpoint, prompt):
    token = endpoint['tokens'][0]
    offer = exchange(endpoint, {'op': 'join', 'token': token})['offer']
    assert offer['Prompt'].endswith(prompt)
    result = exchange(endpoint, {'op': 'targets', 'token': token, 'counter': offer['Counter'],
                                 'source': offer['Source'], 'targets': [{'kind': 'entities', 'values': [offer['Targets'][0]]}]})
    assert result == {'ok': True}, result


if __name__ == '__main__':
    main()
