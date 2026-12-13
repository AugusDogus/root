#!/usr/bin/env python3
"""Render the original six-piece launcher diorama in an isolated Baku session."""
import argparse
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys

PROJECT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(PROJECT / 'launcher'))
from test_budget import require_test_budget


def main():
    require_test_budget()
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--draft', action='store_true', help='Render a quick preview at the normal launcher size')
    args = parser.parse_args()
    cli = shutil.which(os.environ.get('BAKU_CLI', 'ba'))
    if not cli:
        parser.error('Install Baku 0.5.1 or set BAKU_CLI to the absolute path of ba.')
    output = Path(os.environ['ROOT_TEST_RUN_DIR'])
    source = shutil.copytree(PROJECT / 'tools/launcher-art', output / 'source')
    env = {**os.environ, 'BAKU_GPU': '0', 'OMP_NUM_THREADS': '2'}
    for key in ('DISPLAY', 'WAYLAND_DISPLAY', 'WAYLAND_SOCKET', 'BAKU_TOKEN', 'BAKU_SESSION'):
        env.pop(key, None)
    runtime = output / 'baku'
    runtime.mkdir(mode=0o700)
    command = [str(Path(cli).resolve()), '--runtime-dir', str(runtime), '--session', 'woodland']
    params = json.dumps({'output': str(output), 'draft': args.draft})
    try:
        subprocess.run([*command, 'script', '--root', str(output), '--module_paths', str(source),
                        '--params', params, '--timeout_ms', '900000', str(source / 'render.js')],
                       cwd=source, env=env, check=True)
    finally:
        subprocess.run([*command, '--no-start', 'session.shutdown'], cwd=source, env=env, check=False)
    from PIL import Image
    with Image.open(output / 'woodland.png') as scene:
        assert scene.mode == 'RGBA' and scene.getchannel('A').getextrema() == (0, 255)
        assert scene.size == ((800, 320) if args.draft else (1600, 640))
        left, top, right, bottom = scene.getchannel('A').getbbox()
        assert left > 0 and top > 0 and right < scene.width and bottom < scene.height, 'Cropped scene'
        scene.save(output / 'shelf.png', optimize=True)
    print(f'Launcher artwork rendered under {output}. No bundled artwork was replaced.')


if __name__ == '__main__':
    main()
