#!/usr/bin/env python3
"""Check code-audited six-player UI paths in one muted isolated game."""
import argparse
import json
import os
from pathlib import Path
import sys
import time

from native_launcher_test import PROJECT, fixture_save, online_session, open_fixture
from test_diagnostics import Diagnostics, atomic_json
sys.path.insert(0, str(PROJECT / 'launcher'))
from test_budget import require_test_budget

from native_window import NativeWindow
from board_playtest import center_changed, check_chat_hint, history


def hud_button(hud, name, parent):
    targets = [control['bounds'] for control in hud['controls'] if control['name'] == name
               and control['parent'] == parent and control['bounds'] and control['bounds']['inside']]
    assert len(targets) == 1 and targets[0]['reachable'] and targets[0]['enabled'], (name, parent, targets)
    return targets[0]


def check_sheet(info, hud):
    for side in ('previous', 'next'):
        target = info[side]
        assert target['reachable'] and target['enabled'] and target['inside'], (side, target)
        assert min(target['visibleWidth'], target['visibleHeight']) >= 44, (side, target)
    if info['view'] == 'P_ui_PlayerInformationAlliance(Clone)':
        rules = [label['bounds'] for label in hud['labels'] if label['parent'] == 'MartialLaw']
        arrow = info['previous']
        assert rules and arrow['x'] + arrow['width'] / 2 < min(rule['left'] for rule in rules), (
            'Previous arrow covers Martial Law', arrow, rules)
    if info['view'] == 'P_ui_PlayerInformationEyrie(Clone)':
        rules = [label['bounds'] for label in hud['labels'] if label['parent'] == 'Passive' and label['name'] == 'Description']
        assert rules and info['leader'] and info['leader']['right'] < min(rule['left'] for rule in rules), (
            'Leader covers Eyrie abilities', info['leader'], rules)


def check_sheet_wrap(window, wait, capture_sheet):
    # The small letterboxed window is the tightest fit. Cross the boundary
    # in each direction using the actual arrow positions after the resize.
    def resize(width, height):
        window.command('resize', width=width, height=height)

        def resized():
            frame = window.state()
            return (frame['width'], frame['height']) == (width, height)

        wait(f'sheet size {width}x{height}', resized, 30)

    def at_page(index):
        page = window.state()['info']
        return page and page['index'] == index and page['active'] and page['next']['enabled']

    original = window.state()
    resize(1024, 768)
    for side, expected in [('previous', 5), ('next', 0)]:
        button = window.state()['info'][side]
        window.click(button['x'], button['y'])
        wait('wrap ' + side, lambda: at_page(expected), 60)
        capture_sheet('table-board', 'sheet-small-' + side)
    resize(original['width'], original['height'])


def check_toolbar(hud):
    match = hud_button(hud, 'Match', 'Game area')
    chat = hud_button(hud, 'ShowButton', 'InGameChatPanel')
    history = hud_button(hud, 'ButtonClose', 'P_ui_Log')
    settings = hud_button(hud, 'P_ui_SettingsButton_InGame', 'AspectRatioFitter')
    assert match['visibleWidth'] >= 44 and match['visibleHeight'] >= 44, match
    for field in ('width', 'height', 'y'):
        assert abs(match[field] - chat[field]) < 2, (field, match, chat)
    spacing = history['x'] - chat['x']
    assert abs(chat['x'] - match['x'] - spacing) < 2, (match, chat, history)
    assert match['x'] + match['width'] / 2 < chat['x'] - chat['width'] / 2 < settings['x']
    for label in hud['labels']:
        if label['parent'] == 'BannerContainer':
            assert label['container']['right'] < match['x'] - match['width'] / 2, (label, match)
    assert len(hud['players']) == 6 and {player['promptIndex'] for player in hud['players']} == set(range(6))
    for chat_view in hud['chats']:
        if chat_view['panelCollapsed'] and chat_view['paper']:
            assert chat_view['paper']['left'] >= hud['width'] - 1, 'Closed chat obscures the board'


def main():
    require_test_budget()
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--targets-only", action="store_true", help="Only check player-target dialogs and rendering")
    parser.add_argument("--full-hd", action="store_true", help="Check 1920x1080 instead of repeating the smaller resolutions")
    parser.add_argument('--fixture', type=Path, help='Resume a copied graphical-test checkpoint; preserve the source')
    parser.add_argument('--trading', action='store_true', help='Check the native Riverfolk price controls without submitting moves')
    parser.add_argument('--explore-item', action='store_true', help='Resume an Explore checkpoint and take an item through the native prompt')
    parser.add_argument('--reported-ui', action='store_true', help='Check expanded satchels and native resignation after a simulated disconnect')
    parser.add_argument('--hud', action='store_true', help='Measure the native board, toolbar and history at multiple aspect ratios')
    parser.add_argument('--history', action='store_true', help='Read older entries and switch directly between the native log and chat')
    parser.add_argument('--table', action='store_true', help='Open each account’s native player sheet through the match menu')
    args = parser.parse_args()
    if (args.explore_item or args.hud or args.table or args.history) and args.fixture is None:
        parser.error('Board journeys require --fixture so the test plays a disposable copy')
    os.umask(0o077)
    diagnostics = Diagnostics.from_environment()
    lab = PROJECT / '.lab/native-session-probe'
    output = lab / 'client/results/online-setup-probe'
    output.mkdir(parents=True, exist_ok=True)
    for name in ('ui-audit-command.json', 'ui-audit-state.json', 'owned-content.fixture', 'fixture-ownership-active', 'view.txt', 'command.txt', 'error.txt', 'blocked-online-flow.txt'):
        (output / name).unlink(missing_ok=True)
    evidence = []
    untimed = args.explore_item or args.reported_ui or args.hud or args.table or args.history
    with fixture_save(lab, args.fixture, untimed=untimed) as target, online_session(lab) as session:
        launched_at = time.time()
        session.start()

        def wait(name, predicate, seconds=240):
            def check():
                connection_error = session.status()['error']
                if args.reported_ui and connection_error == 'Simulated host disconnect.':
                    connection_error = None
                problem = connection_error
                player_log = lab / 'client/results/steam-online-test/player.log'
                if player_log.exists() and player_log.stat().st_mtime >= launched_at:
                    text = player_log.read_text()
                    if 'Prefab lookup failed for prompt' in text or 'at Lib.src.match.prompt.behaviours.RiverfolkSetPricesPromptBehaviour.initialize' in text:
                        problem = 'A native UI fixture failed to initialize. Inspect the isolated player.log.'
                if problem:
                    raise RuntimeError(problem)
                return predicate()
            return diagnostics.wait(name, check, timeout=seconds)

        def screen(name):
            path = lab / 'client/native-menu-interactive'
            return path.exists() and path.read_text() == name

        wait('native home', lambda: screen('home'))
        window = NativeWindow(lab)
        click = window.click
        state = window.state

        command = window.command

        def capture(name, width, height):
            # Native hover cards can outlive a dialog transition. Park over the
            # top-center background before judging the next dialog's appearance.
            window.pointer(width // 2, 8)
            frame = window.frame()
            wait('render ' + name, lambda: window.frame() >= frame + 3, 60)
            window.capture(diagnostics.directory / (name + '.png'))
            actual = state()
            atomic_json(diagnostics.directory / (name + '.json'), actual)
            assert (actual['width'], actual['height']) == (width, height), (
                f"Root changed the requested {width}x{height} size to {actual['width']}x{actual['height']} during {name}")

        def toolbar_visible():
            buttons = state().get('toolbar', [])
            return len(buttons) == 1 and all(button['active'] and button['bounds']['reachable'] for button in buttons)

        def toolbar_hidden():
            buttons = state().get('toolbar', [])
            return len(buttons) == 1 and all(not button['active'] for button in buttons)

        def geometry(name):
            command('hud')
            hud = json.loads((output / 'hud.json').read_text())
            atomic_json(diagnostics.directory / (name + '-geometry.json'), hud)
            return hud

        def capture_sheet(board, name):
            # A table row can be above a quest card on the new sheet. Leave
            # that location before the card's hover delay starts counting.
            sheet = state()
            window.pointer(sheet['width'] // 2, 8)
            window.wait_frame(sheet['frame'] + 7)

            def unobscured():
                hud = geometry(name)
                return hud if not hud['cardPreviews'] else None

            hud = wait('unobscured ' + name, unobscured, 45)
            capture(name, sheet['width'], sheet['height'])
            check_sheet(state()['info'], hud)
            assert center_changed(diagnostics.directory / (board + '.png'), diagnostics.directory / (name + '.png')), (
                'Player sheet is active but the captured image still shows the board', name)

        # Exercise the normal private setup entry, not a test-only content hook.
        window.click_menu('Host a game')
        wait('private setup', lambda: (output / 'view.txt').exists())
        command('capture')
        products = state()['playtestProducts']
        assert len(products) == 9 and all(product['gameplay'] and (not product['requiresPurchase'] or product['menu']) for product in products), products
        assert not (output / 'fixture-ownership-active').exists(), 'Demo must work without the old ownership fixture'
        (output / 'command.txt').write_text('back')
        wait('back from setup', lambda: screen('home'))
        window.click_menu('Resume a game')
        wait('saved matches', lambda: screen('saves'))
        open_fixture(window, target)
        wait('resumed board', lambda: (lab / 'client/native-menu-screen').read_text() == 'playing' and
             any(panel['count'] == 6 for panel in state().get('panels', [])))
        session.assert_launcher_exited()
        command('capture')
        if args.table:
            from playtest import layout_errors
            window.complete_zoom_tutorial()
            hud = geometry('table-board')
            capture('table-board', hud['width'], hud['height'])
            positions = {player['seat']: player['promptIndex'] for player in hud['players']}
            assert set(positions) == set(range(1, 7)) and set(positions.values()) == set(range(6)), positions
            for seat, index in sorted(positions.items()):
                window.click_menu('Match')
                wait('table', lambda: screen('match'), 30)
                if seat == 1:
                    capture('table', state()['width'], state()['height'])
                    assert not layout_errors(state()), layout_errors(state())
                    modal = geometry('table')
                    shortcuts = [control for control in modal['controls'] if control['name'] in
                                 ('P_ui_SettingsButton_InGame', 'P_ui_ShopButton', 'ShowButton', 'ButtonClose')]
                    assert shortcuts and all(not control['bounds']['reachable'] for control in shortcuts), shortcuts
                window.click_menu(f'Inspect {seat}')
                wait('sheet for seat ' + str(seat), lambda: (state().get('info') or {}).get('initialized') and
                     state()['info']['active'] and state()['info']['next']['enabled'], 60)
                capture_sheet('table-board', f'sheet-seat-{seat}')
                assert state()['info']['index'] == index, (seat, index, state()['info'])
                assert toolbar_hidden()
                if index == 0:
                    check_sheet_wrap(window, wait, capture_sheet)
                command('info-close')
                wait('return to board', lambda: state().get('info') is None and toolbar_visible(), 45)
            print('All six native sheets matched their accounts, including the local player.', flush=True)
            if not args.history:
                return
        if args.history:
            window.complete_zoom_tutorial()
            history(window, capture, geometry, hud_button, diagnostics.directory)
            return
        if args.hud:
            from playtest import SIZES
            window.complete_zoom_tutorial()
            for width, height in SIZES:
                command('resize', width=width, height=height)
                wait('window size', lambda: (state().get('width'), state().get('height')) == (width, height), 30)
                wait('board toolbar responds', toolbar_visible, 45)
                name = f'hud-{width}x{height}'
                capture(name, width, height)
                hud = geometry(name)
                check_toolbar(hud)
                if width in (1280, 1920) and height in (800, 1080):
                    for panel, button, parent in [('history', 'ButtonClose', 'P_ui_Log'),
                                                   ('chat', 'ShowButton', 'InGameChatPanel')]:
                        target = hud_button(hud, button, parent)
                        click(target['x'], target['y'])
                        window.pointer(width // 2, 8)
                        tag = f'{panel}-{width}x{height}'
                        window.wait_frame(state()['frame'] + 8)
                        capture(tag, width, height)
                        opened = geometry(tag)
                        if panel == 'history':
                            log = next(log for log in opened['logs'] if log['expanded'])
                            viewport = log['scrolls'][0]['viewport']
                            if log['total'] == 1:
                                assert viewport['top'] - viewport['bottom'] < height * .3, 'Single event filled the board'
                        else:
                            check_chat_hint(opened)
                        close = hud_button(opened, 'HideButton' if panel == 'chat' else button, parent)
                        click(close['x'], close['y'])
                        # Native controls grow by 5% on hover. Move off the
                        # close button before checking the resting toolbar.
                        window.pointer(width // 2, 8)
                        window.wait_frame(state()['frame'] + 8)
                        hud = geometry(tag + '-closed')
                        assert not any(log['expanded'] for log in hud['logs'])
                        assert all(view['panelCollapsed'] for view in hud['chats'])
                        check_toolbar(hud)
            print('Native HUD captured at five sizes.', flush=True)
            return
        if args.reported_ui:
            for width, height in [(1920, 1080), (1280, 800), (1280, 720)]:
                command('resize', width=width, height=height)
                wait('window size', lambda: (state().get('width'), state().get('height')) == (width, height), 30)
                command('show-satchels')
                time.sleep(2)
                capture(f'satchel-{width}x{height}', width, height)
                satchels = state()['satchels']
                assert satchels, 'Fixture has no visible Vagabond inventory'
                for satchel in satchels:
                    bounds, drawer = satchel['bounds'], satchel['drawer']
                    assert bounds['left'] >= drawer['right'], satchel
                    assert abs(bounds['bottom'] - drawer['bottom']) <= 2, satchel
                    assert 0 <= bounds['bottom'] < bounds['top'] <= height, satchel
                    assert 0 <= bounds['left'] < bounds['right'] <= width, satchel
                    cards = [card for card in satchel['cards'] or [] if card]
                    assert cards, 'Fixture must show cards beside the inventory'
                    for card in cards:
                        assert card['left'] >= bounds['right'], (satchel, card)
                        assert card['right'] <= satchel['actions']['left'], (satchel, card)
            command('settings')
            wait('native settings', lambda: state().get('settingsOpen'), 30)
            command('native-resign')
            wait('private resign confirmation', lambda: screen('confirm'), 30)
            assert any(panel['count'] == 6 for panel in state()['panels']), 'Native resign exited the board before confirmation'
            command('menu-button', name='Cancel')
            command('back-to-board')
            command('connection-lost')
            wait('lost transport', lambda: session.status()['error'] == 'Simulated host disconnect.', 30)
            command('settings')
            wait('native settings after disconnect', lambda: state().get('settingsOpen'), 30)
            command('native-resign')
            wait('disconnected resignation error', lambda: screen('error'), 30)
            assert 'Return to menu' in state()['matchControls']
            capture('resign-disconnected', state()['width'], state()['height'])
            command('menu-button', name='Return to menu')
            try:
                wait('return after disconnected resignation', lambda: screen('home'), 120)
            finally:
                capture('return-after-disconnect', state()['width'], state()['height'])
            print('Satchel bounds and native resignation recovery passed.', flush=True)
            return
        if args.explore_item:
            from network import exchange
            endpoint = session.endpoint
            def poll():
                return json.loads(exchange(endpoint['port'], json.dumps({'op': 'join', 'token': endpoint['tokens'][0]}).encode()))
            def explore_pending(response):
                return any(message.get('value', {}).get('msg', {}).get('value', {}).get('targetType') == 'ExploreItemChoice'
                           for message in response['messages'])
            before = poll()
            assert explore_pending(before), 'Fixture has no pending Explore choice for the host'
            atomic_json(diagnostics.directory / 'explore-snapshot.json', before)
            wait('native Explore item prompt', lambda: state().get('itemSelection'), 30)
            capture('explore-items', state()['width'], state()['height'])
            items = state()['itemSelection']
            assert items['choices'] == 2 and items['views'] == 2, items
            command('take-first-item')
            wait('Explore choice accepted by host', lambda: not explore_pending(poll()), 30)
            wait('Explore prompt closed', lambda: state().get('itemSelection') is None, 30)
            capture('explore-complete', state()['width'], state()['height'])
            wait('Match control visible after Explore', toolbar_visible, 30)
            button = state()['toolbar'][0]['bounds']
            click(button['x'], button['y'])
            wait('Match menu after Explore', lambda: screen('match'), 30)
            assert not {'I\'m ready', 'Not ready', 'Invite friends'} & set(state()['matchControls'])
            capture('explore-match-menu', state()['width'], state()['height'])
            command('back-to-board')
            print('Native Explore displayed both items and the host accepted the choice.', flush=True)
            return
        wait('six player panels', lambda: any(p['count'] == 6 for p in state().get('panels', [])), 30)
        assert any(p['count'] == 6 and all(view['active'] for view in p['views']) for p in state()['panels'])
        cases = [(1920, 1080)] if args.full_hd else [(1280, 800), (1280, 720)]
        for width, height in cases:
            command('resize', width=width, height=height)
            wait('window size', lambda: (state().get('width'), state().get('height')) == (width, height), 30)
            tag = f'{width}x{height}'
            capture(f'board-{tag}', width, height)
            wait('toolbar visible on board', toolbar_visible, 30)
            check_toolbar(geometry('board-' + tag))
            seen = set()
            if not args.targets_only:
                command('info-open')
                wait('six info pages', lambda: (state().get('info') or {}).get('count') == 6, 30)
                wait('toolbar hidden behind information', toolbar_hidden, 30)
                for _ in range(6):
                    wait('info navigation reachable', lambda: (state().get('info') or {}).get('initialized') and
                         (state()['info'].get('next') or {}).get('reachable') and state()['info']['next']['enabled'] and state()['info']['active'], 60)
                    current = state()['info']
                    seen.add(current['index'])
                    capture_sheet(f'board-{tag}', f"info-{tag}-page-{current['index']}")
                    assert toolbar_hidden(), state()['toolbar']
                    button = current['next']
                    click(button['x'], button['y'])
                    wait('next info page', lambda: state()['info']['index'] != current['index'], 60)
                assert seen == set(range(6)), seen
                wait('info animation complete', lambda: state()['info']['next']['enabled'], 60)
                command('info-close')
                wait('info closed', lambda: state().get('info') is None, 30)
                wait('toolbar restored after information', toolbar_visible, 30)
            command('select-open')
            wait('six reachable player choices', lambda: (state().get('selector') or {}).get('choices') == 6 and
                 len(state()['selector']['slots']) == 6 and all(s['button'] and s['button']['reachable'] for s in state()['selector']['slots']), 60)
            capture(f'select-{tag}', width, height)
            assert toolbar_hidden(), state()['toolbar']
            selector = state()['selector']
            assert all(s['button']['inside'] and s['button']['enabled'] and s['button']['reachable'] for s in selector['slots']), selector
            button = selector['slots'][-1]['button']
            click(button['x'], button['y'])
            wait('native choice resolves', lambda: state().get('selectionResolved'), 30)
            wait('selection closes', lambda: state().get('selector') is None, 30)
            wait('toolbar restored after selection', toolbar_visible, 30)
            if args.trading:
                command('prices-open')
                wait('Riverfolk price controls', lambda: (state().get('prices') or {}).get('rows') and
                     all(control['control']['reachable'] for row in state()['prices']['rows'] for control in row), 60)
                rows = state()['prices']['rows']
                assert len(rows) == 3 and all(len(row) == 4 for row in rows), rows
                assert all(control['control']['inside'] for row in rows for control in row), rows
                capture(f'prices-{tag}', width, height)
                assert toolbar_hidden()
                for row_index, row in enumerate(rows):
                    button = row[-1]['control']
                    click(button['x'], button['y'])
                    wait('Riverfolk price changes', lambda: state()['prices']['rows'][row_index][-1]['isOn'], 30)
                command('prices-close')
                wait('Riverfolk prices resolved', lambda: state().get('pricesResolved') and state().get('prices') is None, 30)
                wait('toolbar restored after prices', toolbar_visible, 30)
            # Exercise the match control and its return path with real clicks.
            button = next(button['bounds'] for button in state()['toolbar'] if button['name'] == 'Match')
            click(button['x'], button['y'])
            wait('match', lambda: screen('match'), 30)
            assert not {"I'm ready", 'Not ready', 'Invite friends'} & set(state()['matchControls'])
            wait('diagnostics button reachable', lambda: (state().get('diagnosticsButton') or {}).get('reachable'), 30)
            copied = lab / 'client/diagnostics-copy-verified'
            copied.unlink(missing_ok=True)
            button = state()['diagnosticsButton']
            click(button['x'], button['y'])
            wait('safe diagnostics copied', lambda: copied.exists() and copied.read_text() == 'True', 30)
            capture(f'diagnostics-{tag}', width, height)
            # Invoke the current menu's actual back-button listener.
            command('back-to-board')
            wait('toolbar return path', lambda: screen('playing') and toolbar_visible(), 30)
            evidence.append({'width': width, 'height': height, 'platform': state()['platform'], 'infoPages': sorted(seen), 'reachableChoices': 6})
        session.stop()
    result = {'status': 'passed', 'resolutions': evidence, 'syntheticSelectionPresentation': True,
              'gameplayMoveSubmitted': False, 'privatePlaytestProducts': 9, 'diagnosticsCopied': True,
              'targetsOnly': args.targets_only, 'riverfolkPrices': args.trading,
              'playerPanels': state().get('panels', []), 'screenshots': str(diagnostics.directory)}
    result_name = 'native-ui-fixture-test.json' if args.fixture else 'native-ui-1080p-test.json' if args.full_hd else 'native-ui-targets-test.json' if args.targets_only else 'native-ui-test.json'
    atomic_json(PROJECT / 'results' / result_name, result)
    print(json.dumps(result), flush=True)


if __name__ == '__main__':
    main()
