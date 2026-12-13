"""Check player visibility and victory in a native match."""
from collections import Counter
from gameplay_driver import cancel_destination
from selection_messages import latest_selection
from test_client_support import exchange

PLAYER_ENTITIES = [
    'MarquiseDeCatPlayer', 'EyrieDynastiesPlayer', 'WoodlandAlliancePlayer',
    'VagabondPlayer', 'LizardCultPlayer', 'RiverfolkCompanyPlayer',
]


def child(entity, name):
    return next(item for item in entity['children'] if item['entityName'] == name)


def check_progress(recent, seat, prompt, scores):
    """Catch a test player cycling between choices without advancing the turn."""
    recent.append((seat, prompt, scores))
    if len(recent) < recent.maxlen:
        return
    if all(player == seat and points == scores for player, _, points in recent):
        prompts = sorted({name for _, name, _ in recent})
        assert len(prompts) > 2, f'Seat {seat + 1} repeated {prompts} over {len(recent)} decisions at scores {scores}'


def check_victory(replies):
    """Each seat must receive exactly one result on the winning poll or rejoin."""
    assert len(replies) == 6 and all(reply['gameOver'] for reply in replies), 'Expected a completed match at all six seats'
    winner = replies[0]['winner']
    assert winner is not None, 'Root ended the game without a winner. Check the host log for a rules error.'
    assert all(reply['winner'] == winner for reply in replies), 'The six seats disagree on the winner'
    accounts = [player['account'] for player in replies[0]['roster']]
    assert len(set(accounts)) == len(accounts) == 6 and winner in accounts, 'Expected six distinct seats including the winner'
    winner_seat = accounts.index(winner) + 1
    results = []
    for reply in replies:
        game, = [message['value']['msg']['value'] for message in reply['messages']
                 if message['name'] == 'SequenceMessage' and message['value']['msg']['name'] == 'GameResults']
        results.append(game['results'])
    assert all(rows == results[0] for rows in results), 'All six seats must receive the same final standings'
    assert Counter(row['accountid'] for row in results[0]) == Counter(accounts), 'Final standings must match the roster'
    assert any(row['accountid'] == winner and row['didWin'] for row in results[0]), 'Results omit the reported winner'
    assert any(row['didWin'] and (row['score'] >= 30 or row['wasDominanceWin']) for row in results[0]), \
        'Native winner must satisfy a victory condition'
    counts = Counter(attribute['value']['id'] for entry in game['actionLog']
                     for attribute in entry['attributes']
                     if isinstance(attribute.get('value'), dict) and 'id' in attribute['value'])
    return winner_seat, results[0], counts


def board_positions(reply):
    state = next(message['value']['msg']['value'] for message in reply['messages']
                 if message['name'] == 'SequenceMessage' and message['value']['msg']['name'] == 'SerializedGameState')
    nodes = child(state['entities'], 'Board')['children']
    positions = {node['entityID']: sorted(piece['entityID'] for piece in node.get('children', [])) for node in nodes}
    assert positions and any(positions.values()), 'Expected a board with pieces'
    return positions


def check_movement_retry(endpoint, seat, before, cancel, prompt, move):
    token = endpoint['tokens'][seat]
    after = exchange(endpoint, {'op': 'join', 'token': token})
    assert board_positions(before) == board_positions(after), 'Cancelling a move displaced a piece'
    assert before['roster'] == after['roster'], 'Cancelling a move changed the score'
    again = latest_selection(after)['value']
    assert again['prompt']['id'] == prompt, 'Cancel did not restore the source prompt'
    assert again['counter'] != move['counter'], 'Old move is still valid'
    request = {**move, 'counter': again['counter']}
    retry = exchange(endpoint, {**request, 'token': token})
    assert retry == {'ok': True}, 'Did not accept the same source after cancelling'
    retried = cancel_destination(latest_selection(exchange(endpoint, {'op': 'join', 'token': token})))
    assert retried and retried['source'] == cancel['source'], 'Retry failed to reach the same destination choice'
    return request, retry


def check_private_snapshots(endpoint):
    own_hands = []
    public_hands = []
    for seat, token in enumerate(endpoint['tokens']):
        reply = exchange(endpoint, {'op': 'join', 'token': token})
        assert reply['ok'] and len(reply['messages']) <= 2, 'Join must return current state without history replay'
        state = next(message['value']['msg']['value'] for message in reply['messages']
                     if message['name'] == 'SequenceMessage' and message['value']['msg']['name'] == 'SerializedGameState')
        assert state['playerAccounts'] == [reply['roster'][seat]['account']]
        assert child(state['entities'], 'Deck')['children'] == [], f'Seat {seat + 1} sees the shared deck'
        # Faction names and turn order do not uniquely identify a seat.
        hands = {}
        for entity in state['entities']['children']:
            for zone in entity.get('children', []):
                if zone['entityName'] == 'Hand':
                    owner = entity['owningPlayerID']
                    assert owner not in hands, 'Duplicate hand for the same seat'
                    hands[owner] = zone['children']
        assert len(hands) == len(reply['roster']) == 6, 'Expected six player hands'
        for other, player in enumerate(reply['roster']):
            cards = hands[player['account']]
            if other == seat:
                own_hands.append(len(cards))
            if player['faction'] == 7:
                public_hands.append(cards)
            elif other != seat:
                assert cards == [], f'Seat {seat + 1} sees seat {other + 1} private cards'
    if public_hands:
        assert len(public_hands) == 6 and all(cards == public_hands[0] for cards in public_hands), \
            'Riverfolk hand must be equally public to all seats'
    return {'ownHandCounts': own_hands, 'riverfolkPublicCards': len(public_hands[0]) if public_hands else 0}
