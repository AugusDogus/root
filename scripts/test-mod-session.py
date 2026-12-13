#!/usr/bin/env python3
"""Exercise mod-owned resume, return, and quit with the launcher already exited."""
import json
import os
from pathlib import Path
import sys

from native_launcher_test import PROJECT, online_session
sys.path.insert(0, str(PROJECT / 'launcher'))
from test_budget import require_test_budget
from test_diagnostics import Diagnostics

from native_window import NativeWindow


def main():
    require_test_budget()
    os.umask(0o077)
    diagnostics = Diagnostics.from_environment()
    lab = PROJECT / '.lab/native-session-probe'
    saves = sorted((file for file in (lab / 'saves').glob('*.json') if not file.is_symlink()),
                   key=lambda file: (file.stat().st_mtime_ns, file.name), reverse=True)
    assert saves, 'Run the native online lobby test to create a saved-match fixture first'
    expected_save = saves[0].name
    with online_session(lab) as session:
        session.start()

        def wait(name, predicate, seconds=240):
            def check():
                error = session.status()['error']
                if error:
                    raise RuntimeError(error)
                return predicate()
            return diagnostics.wait(name, check, timeout=seconds)

        def screen(name):
            path = lab / 'client/native-menu-interactive'
            return path.exists() and path.read_text() == name

        wait('interactive native home', lambda: screen('home'))
        session.assert_launcher_exited()
        session.assert_running_game_is_protected()
        original_process = session.status()['processId']
        window = NativeWindow(lab)
        for attempt in (1, 2):
            window.click_menu('Resume a game')
            wait(f'open saved matches {attempt}', lambda: screen('saves'))
            window.click_menu('Save 1')
            wait(f'mod resumes host {attempt}', lambda: session.status()['phase'] == 'hosting')
            window.complete_zoom_tutorial()
            wait(f'interactive resumed board {attempt}', lambda: screen('playing'))
            assert session.status()['processId'] == original_process
            assert session.status()['save'] == expected_save
            session.assert_launcher_exited()
            window.capture(diagnostics.directory / f'resumed-{attempt}.png')
            if attempt == 1:
                window.click_menu('Match')
                wait('interactive match controls', lambda: screen('match'))
                window.click_menu('Return to menu')
                wait('interactive return confirmation', lambda: screen('confirm'))
                window.click_menu('Confirm')
                wait('interactive home in same process', lambda: screen('home'))
                assert session.status()['phase'] == 'menu'
                assert session.status()['processId'] == original_process
                assert session.endpoint is None, 'Returning left an orphaned authority'
                assert (lab / 'saves' / expected_save).is_file()
        session.stop()
        assert session.status()['phase'] == 'stopped'
        assert session.endpoint is None
    result = {'status': 'passed', 'launcherExited': True, 'controlAPIAbsent': True,
              'runningGameProtected': True, 'modStartsAndResumesHost': True, 'returnKeepsGameProcess': True,
              'repeatResume': True, 'quitStopsAuthority': True, 'savePreserved': True,
              'nativeWindowsGameplayTested': False}
    (PROJECT / 'results/mod-session-test.json').write_text(json.dumps(result, indent=2) + '\n')
    print(json.dumps(result), flush=True)


if __name__ == '__main__':
    main()
