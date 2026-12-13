"""Private board journeys. Only the dedicated, copied lab match may receive input."""
import json
from concurrent.futures import ThreadPoolExecutor
from threading import Event

from native_launcher_test import open_fixture
from network import exchange
from test_diagnostics import atomic_json


def talk(test, target):
    window = test.window
    window.click_menu('Resume a game')
    test.wait('saves')
    open_fixture(window, target)
    test.enter_board()
    endpoint = test.session.endpoint
    assert endpoint and window.state()['simulatedInvitations'], 'An isolated table is required'

    def guest(op, **fields):
        payload = json.dumps({'op': op, 'token': endpoint['tokens'][1], **fields}).encode()
        response = json.loads(exchange(endpoint['port'], payload))
        assert response['ok'], response.get('error')
        return response

    def current_chat():
        status = json.loads((window.output / 'communication-state.json').read_text())
        return next(view for view in status['chats'] if view['active'] and view['name'] == 'InGameChatPanel')

    def visible(text):
        return any(entry['text'] == text and entry['textActive'] and not entry['textCulled'] and
                   entry['textAlpha'] > .01 for entry in current_chat()['rendered'])

    def choose(button, screen, label):
        window.click_menu(button)
        test.wait(screen)
        test.measure(label)

    joined = guest('join', name='Guest with a very long woodland name <b>1234567890</b>')
    stop = Event()

    def heartbeat():
        cursor = joined['next']
        while not stop.wait(2):
            cursor = guest('poll', after=cursor)['next']

    # Rendering on the budgeted lab can take longer than the authority's
    # presence window. Poll like a real guest while the host uses the menus.
    with ThreadPoolExecutor(max_workers=1) as pool:
        pending = pool.submit(heartbeat)
        try:
            check_delivery(test, guest, current_chat, visible, choose)
        finally:
            stop.set()
            pending.result()


def check_delivery(test, guest, current_chat, visible, choose):
    window = test.window
    greeting = "Can we agree on a truce until spring?"
    guest('chat', text=greeting)
    choose('Match', 'match', 'table-with-guest')
    choose('Talk 2', 'talk', 'public-replies')
    choose('Mute player', 'talk', 'muted-player')
    assert 'Unmute player' in window.state()['matchControls']
    guest('chat', text='This message is muted.')
    test.log.wait('filter guest locally', lambda: current_chat()['messageCount'] == sum(
        item['Seat'] != 2 for item in guest('poll', after=0)['chat']['Messages']), timeout=30)
    choose('Unmute player', 'talk', 'restored-player')
    test.log.wait('restore guest chat', lambda: current_chat()['messageCount'] == len(
        guest('poll', after=0)['chat']['Messages']), timeout=30)
    window.click_menu('Send line 4')
    test.wait('playing')

    def last_reply():
        messages = guest('poll', after=0)['chat']['Messages']
        sent = [message for message in messages if message['Seat'] == 1 and 'typo' in message['Text']]
        if not sent:
            return None
        assert len(sent) == 1 and sent[0]['Text'] == 'Eyrie Dynasties, your decree has a typo.'
        assert messages[-2]['Text'] == 'This message is muted.'
        return sent[0]['Text']

    reply = test.log.wait('one public, addressed reply', last_reply, timeout=30)
    test.log.wait('render acknowledged reply', lambda: not current_chat()['panelCollapsed'] and visible(reply), timeout=30)
    test.measure('talk-delivered')
    chat = current_chat()
    viewport = chat['viewportBounds']
    rendered = [entry for entry in chat['rendered'] if entry['text'] in (greeting, reply)]
    atomic_json(test.directory / 'talk-lines.json', {
        'viewport': viewport,
        'lines': [{key: value for key, value in entry.items() if key not in ('name', 'text')} for entry in rendered]
    })
    assert len(rendered) == 2 and rendered[0]['name'] != rendered[1]['name']
    for entry in rendered:
        assert entry['nameSize'] >= 21 and entry['nameRichText'] is False and not entry['truncated']
        sender, stamp, body = (entry[key] for key in ('nameGlyphBounds', 'timeGlyphBounds', 'textGlyphBounds'))
        assert sender['x'] + sender['width'] <= stamp['x'] + 1
        assert all(viewport['x'] - 1 <= box['x'] and
                   box['x'] + box['width'] <= viewport['x'] + viewport['width'] + 1
                   for box in (sender, stamp, body))
    window.command('hud')
    atomic_json(test.directory / 'talk-geometry.json', json.loads((window.output / 'hud.json').read_text()))
    choose('Match', 'match', 'table-after-reply')
    choose('Talk 1', 'talk', 'quick-replies')
    assert 'Mute player' not in window.state()['matchControls']
    choose('Back to table', 'match', 'no-send-on-back')
    assert guest('poll', after=0)['chat']['Messages'][-1]['Text'] == reply
    print('Public reply, local mute, unmute and back without sending passed.', flush=True)
