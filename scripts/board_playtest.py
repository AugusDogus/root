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


def center_changed(board, overlay):
    # A control can respond before its animation renders. Compare the
    # central area, away from prompts, player portraits and cards.
    from PIL import Image, ImageChops, ImageStat

    def center(path):
        with Image.open(path) as source:
            return source.convert('RGB').resize((96, 60)).crop((12, 12, 84, 48))

    difference = ImageChops.difference(center(board), center(overlay))
    return sum(ImageStat.Stat(difference).mean) / 3 > 15


def check_chat_hint(hud):
    chat = next(view for view in hud['chats'] if not view['panelCollapsed'])
    hints = [label for label in hud['labels'] if label['name'] == 'Empty table chat']
    assert len(hints) == (1 if chat['messages'] == 0 else 0), 'Empty chat hint not in sync with messages'
    assert all(not hint['isTextTruncated'] and not hint['isTextOverflowing'] for hint in hints)


def visible_rows(log):
    # Masked log rows keep an active renderer above and below the viewport.
    clip = log['scrolls'][0]['viewport']
    rows = sorted(log['rows'], key=lambda row: row['order'])
    return [row for row in rows if row['visible'] and row['text']['top'] > clip['bottom'] + 1
            and row['text']['bottom'] < clip['top'] - 1]


def ink_contrast(ink):
    def luminance(color):
        def linear(value):
            value /= 255
            return value / 12.92 if value <= .04045 else ((value + .055) / 1.055) ** 2.4

        return sum(linear(v) * weight for v, weight in zip(bytes.fromhex(color), (.2126, .7152, .0722)))

    return (luminance('CABB93') + .05) / (luminance(ink) + .05)


def history(window, capture, geometry, hud_button, directory):
    board = geometry('history-board')
    width, height = board['width'], board['height']

    def settle(name):
        window.pointer(width // 2, 8)
        window.wait_frame(window.frame() + 7, timeout=60)
        capture(name, width, height)
        return geometry(name)

    def open_panel(hud, panel, name):
        control = ('ButtonClose', 'P_ui_Log') if panel == 'log' else ('ShowButton', 'InGameChatPanel')
        target = hud_button(hud, *control)
        window.click(target['x'], target['y'])
        return settle(name)

    latest = open_panel(board, 'log', 'history-latest')
    log = next(item for item in latest['logs'] if item['expanded'])
    first = log['scrolls'][0]['viewport']
    newest = max(log['rows'], key=lambda row: row['order'])
    assert newest['visible'] and newest['bounds']['bottom'] >= first['bottom'] - 1, (
        'History clipped the latest action', newest['bounds'], first, log['scrollValue'])
    card = next((row['card'] for row in visible_rows(log) if row['card'] and
                 first['bottom'] <= row['card']['bottom'] < row['card']['top'] <= first['top']), None)
    if card:
        window.pointer((card['left'] + card['right']) / 2, height - (card['top'] + card['bottom']) / 2)
        window.wait_frame(window.frame() + 10, timeout=60)
        preview = geometry('history-card')
        window.capture(directory / 'history-card.png')
        assert preview['cardPreviews'], 'The card icon did not open a native hover preview'
        assert center_changed(directory / 'history-latest.png', directory / 'history-card.png'), (
            'A card was active but no preview was rendered')
        assert not settle('history-card-dismissed')['cardPreviews'], 'Card preview remained after leaving the log'
    if log['scrollSize'] < .995:
        x = (first['left'] + first['right']) / 2
        y = height - (first['top'] + first['bottom']) / 2
        window.pointer(x, y, 'sleep', '.4', 'click', '--repeat', '10', '--delay', '180', '4')
        older = settle('history-older')
    else:
        older = latest
    chat = open_panel(older, 'chat', 'history-to-chat')
    reopened = open_panel(chat, 'log', 'chat-to-history')
    assert not any(item['expanded'] for item in chat['logs']), 'History stayed open behind chat'
    check_chat_hint(chat)
    assert all(view['panelCollapsed'] for view in reopened['chats']), 'Chat stayed open behind history'
    assert any(item['expanded'] for item in reopened['logs'])
    for hud in (latest, older, reopened):
        panel = next(item for item in hud['logs'] if item['expanded'])
        rows = sorted(panel['rows'], key=lambda row: row['order'])
        ids = [row['id'] for row in rows]
        assert ids and ids == sorted(set(ids)), 'Overlapping or out-of-order history'
        assert all(view['paper']['left'] >= width - 1 for view in hud['chats'] if view.get('paper')), (
            'Closed chat is visible at the edge of the board')
        visible = visible_rows(panel)
        assert visible and all(not row['isTextTruncated'] for row in visible)
        for ink in {code for row in visible for code in row['inks']}:
            assert ink_contrast(ink) >= 4.5, f'Low contrast history label #{ink}'
        for above, below in zip(visible, visible[1:]):
            assert above['text']['bottom'] >= below['text']['top'] - 1, 'Row overlaps the next event'
    if older is not latest:
        previous = next(item for item in older['logs'] if item['expanded'])
        assert visible_rows(previous)[0]['id'] < visible_rows(log)[0]['id'], 'Scrolling did not expose earlier events'
    panel = next(item for item in reopened['logs'] if item['expanded'])
    focus = [row['focus'] for row in visible_rows(panel) if row['focus'] and row['focus']['reachable']]
    if focus:
        button = focus[-1]
        assert button['enabled'] and button['inside']
        window.click(button['x'], button['y'])
        settle('history-focus')
        assert center_changed(directory / 'chat-to-history.png', directory / 'history-focus.png'), (
            'The focus button did not zoom in on the board')
    print(f"Native history order, scrolling and panel switching passed with {log['total']} events.", flush=True)
