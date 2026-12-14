#!/usr/bin/env python3
"""Deliver a desktop maximize and restore to the real, isolated Proton client."""
from contextlib import closing
import json
import os

from Xlib import X, Xatom, Xutil, display

from native_launcher_test import PROJECT, online_session
from native_window import menu_target
from playtest import Playtest
from test_budget import require_test_budget


def accept_display_prompt(window):
    controls = json.loads((window.output / 'hud.json').read_text())['controls']
    bottom = [b for b in controls if b['parent'] == 'Bottom' and b['bounds']]
    if menu_target(bottom, 'P_ui_MenuButtonsDeny'):
        confirm = menu_target(bottom, 'P_ui_MenuButtonsConfirm')
        assert confirm, 'The display confirmation is unreachable'
        window.click(*confirm)


def exercise(test, server):
    window = test.window
    root = server.screen().root
    game = server.create_resource_object('window', int(window.window()))
    atom = server.intern_atom
    state = atom('_NET_WM_STATE')
    axes = [atom('_NET_WM_STATE_MAXIMIZED_VERT'), atom('_NET_WM_STATE_MAXIMIZED_HORZ')]
    active = atom('_NET_ACTIVE_WINDOW')
    # Stand in for a compositor that reports the actual client area and both
    # maximize flags together, without advertising panel sizes via _NET_WORKAREA.
    root.change_attributes(event_mask=X.SubstructureRedirectMask)
    root.change_property(atom('_NET_SUPPORTED'), Xatom.ATOM, 32, [state, *axes, active])
    game.set_wm_state(state=Xutil.NormalState, icon=X.NONE)
    game.change_property(state, Xatom.ATOM, 32, [])
    root.change_property(active, Xatom.WINDOW, 32, [game.id])
    game.set_input_focus(X.RevertToParent, X.CurrentTime)
    server.sync()
    window.wait_frame(window.frame() + 3)

    for name, width, height, flags in [('maximize', 1920, 948, axes), ('restore', 1280, 800, []),
                                       ('maximize-again', 1920, 948, axes)]:
        with test.log.stage(name):
            game.configure(x=0, y=68, width=width, height=height)
            game.change_property(state, Xatom.ATOM, 32, flags)
            server.sync()
            window.wait_frame(window.frame() + 6)
            snapshot = window.command('hud')
            geometry = game.get_geometry()
            actual = geometry.width, geometry.height
            rendered = snapshot['width'], snapshot['height']
            if actual != (width, height) or rendered != actual:
                window.capture(test.directory / (name + '-clipped.png'))
                raise AssertionError(f'Expected {width}x{height}, window is {actual}, Unity rendered {rendered}')
            accept_display_prompt(window)
            test.wait('setup')
            measured = test.measure(name)
            assert (measured['width'], measured['height']) == actual, 'Root reverted the confirmed size'
            buttons = window.state()['setup']['buttons']
            for button in ('P_ui_MenuButtonsBack', 'P_ui_MenuButtonsReset', 'P_ui_MenuButtons'):
                assert menu_target(buttons, button), f'{name} hid {button}'
            assert server.get_input_focus().focus == game, 'Root lost focus during resize'
            current = game.get_full_property(state, Xatom.ATOM)
            assert current and set(current.value) == set(flags), 'Window state changed'
    window.click_button(lambda snapshot: snapshot['setup']['buttons'], 'P_ui_MenuButtonsBack')
    test.wait('home')
    test.report()


def main():
    require_test_budget()
    os.umask(0o077)
    with online_session(PROJECT / '.lab/native-session-probe') as session:
        test = Playtest(session)
        test.window.click_menu('Host a game')
        test.wait('setup')
        # NativeWindow verified both the client prefix and the Xvfb service.
        os.environ.update(test.window.env)
        with closing(display.Display(test.window.env['DISPLAY'])) as server:
            exercise(test, server)


if __name__ == '__main__':
    main()
