"""Follow six private native message streams, including AI handoffs."""
from dataclasses import dataclass
import time

from selection_messages import latest_selection
from test_client_support import exchange


@dataclass
class Spectator:
    seat: int
    updates: int = 0
    movements: int = 0

    def observe(self, reply):
        assert reply['lobby'][self.seat]['State'] == 'Resigned', 'The spectator seat is no longer marked as resigned'
        assert reply['offer'] is None, 'Spectator offered a move'
        for message in reply['messages']:
            # A later SelectionFinished in the batch must not hide a leaked prompt.
            assert latest_selection({'messages': [message]}) is None, 'Spectator received a playable choice'
            if reply['reset']:
                continue  # A rejoin snapshot does not prove live delivery.
            self.updates += 1
            if message['name'] == 'SequenceMessage' and message['value']['msg']['name'] == 'EntityMoved':
                self.movements += 1


class GameplaySeats:
    def __init__(self, endpoint):
        self.endpoint = endpoint
        self.spectators = {}
        self.cursors = [0] * 6
        self.selections = [None] * 6
        for seat in range(6):
            self._read(seat, 'join')

    def _request(self, seat, op, **fields):
        reply = exchange(self.endpoint, {'op': op, 'token': self.endpoint['tokens'][seat], **fields})
        assert reply['ok'], (seat + 1, op, reply.get('error'))
        return reply

    def _read(self, seat, op):
        if op == 'join':
            reply = self._request(seat, 'join')
        else:
            reply = self._request(seat, 'poll', after=self.cursors[seat])
        self.cursors[seat] = reply['next']
        previous = None if reply['reset'] else self.selections[seat]
        self.selections[seat] = latest_selection(reply, previous)
        if seat in self.spectators:
            self.spectators[seat].observe(reply)
        return reply

    def resign(self, seat):
        assert seat not in self.spectators and self.selections[seat] is not None
        assert self._request(seat, 'resign')['pending'], 'Native resignation did not start'
        deadline = time.monotonic() + 30
        while self._request(seat, 'join')['transitioning']:
            assert time.monotonic() < deadline, 'Native resignation did not finish'
            time.sleep(.1)
        self.spectators[seat] = Spectator(seat)
        self._read(seat, 'join')

    def poll(self):
        deadline = time.monotonic() + 45
        while True:
            replies = [self._read(seat, 'poll') for seat in range(6)]
            if any(reply['gameOver'] for reply in replies):
                # An AI can win between two polls. Keep each seat's live result.
                if self.spectators:
                    for seat, reply in enumerate(replies):
                        if not reply['gameOver']:
                            replies[seat] = self._read(seat, 'poll')
                return replies, []
            active = [(seat, choice) for seat, choice in enumerate(self.selections) if choice is not None]
            if active or not self.spectators or time.monotonic() >= deadline:
                return replies, active
            time.sleep(.06)
