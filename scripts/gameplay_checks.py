"""Check player visibility in current native match snapshots."""
from gameplay_driver import cancel_destination
from selection_messages import latest_selection
from test_client_support import exchange

PLAYER_ENTITIES = [
    'MarquiseDeCatPlayer', 'EyrieDynastiesPlayer', 'WoodlandAlliancePlayer',
    'VagabondPlayer', 'LizardCultPlayer', 'RiverfolkCompanyPlayer',
]


def child(entity, name):
    return next(item for item in entity['children'] if item['entityName'] == name)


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
    states = []
    for seat, token in enumerate(endpoint['tokens']):
        reply = exchange(endpoint, {'op': 'join', 'token': token})
        assert reply['ok'] and len(reply['messages']) <= 2, 'Join must return current state without history replay'
        state = next(message['value']['msg']['value'] for message in reply['messages']
                     if message['name'] == 'SequenceMessage' and message['value']['msg']['name'] == 'SerializedGameState')
        assert state['playerAccounts'] == [reply['roster'][seat]['account']]
        assert child(state['entities'], 'Deck')['children'] == [], f'Seat {seat + 1} sees the shared deck'
        for other, name in enumerate(PLAYER_ENTITIES):
            if other != seat and other != 5:
                assert child(child(state['entities'], name), 'Hand')['children'] == [], f'Seat {seat + 1} sees seat {other + 1} private cards'
        states.append(state)
    riverfolk = child(child(states[5]['entities'], PLAYER_ENTITIES[5]), 'Hand')['children']
    assert all(child(child(state['entities'], PLAYER_ENTITIES[5]), 'Hand')['children'] == riverfolk for state in states), 'Riverfolk hand must be equally public to all seats'
    return {'ownHandCounts': [len(child(child(state['entities'], PLAYER_ENTITIES[seat]), 'Hand')['children'])
                              for seat, state in enumerate(states)], 'riverfolkPublicCards': len(riverfolk)}
