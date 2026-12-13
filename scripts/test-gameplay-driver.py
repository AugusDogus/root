#!/usr/bin/env python3
import os
from pathlib import Path
import random
import tempfile
import unittest
from unittest.mock import patch
from gameplay_driver import choose, choose_undo, cancel_destination
from gameplay_seats import GameplaySeats, Spectator
from alliance_actions import AllianceActions
from recovery_checks import crash_test_host


@unittest.skipUnless(hasattr(os, 'pidfd_open'), 'The isolated host crash test requires Linux')
class RecoveryTests(unittest.TestCase):
    def test_only_the_services_matching_server_can_be_interrupted(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            proc = root / 'proc'
            (proc / 'self').mkdir(parents=True)
            group = '0::/tests/root-private-test.service\n'
            (proc / 'self/cgroup').write_text(group)
            checkpoint = root / 'checkpoint.json'

            def process(pid, service=group, prefix='.lab', mode='server', save=checkpoint):
                path = proc / str(pid)
                path.mkdir()
                (path / 'comm').write_text('Root.exe\n')
                (path / 'cgroup').write_text(service)
                (path / 'environ').write_text(f'WINEPREFIX={root / prefix}/compatdata/pfx/\0'
                                              f'ROOT_LAB_MODE={mode}\0ROOT_LAB_SAVE_FILE={save}\0')

            process(10, service='0::/other/root-private-test.service\n')
            process(11, mode='client')
            process(12, prefix='.lab/client')
            process(13, save=root / 'other.json')
            with patch('os.pidfd_open', create=True, side_effect=lambda pid: pid + 10), \
                    patch('os.close'), patch('signal.pidfd_send_signal', create=True) as send:
                with self.assertRaisesRegex(RuntimeError, 'exactly one'):
                    crash_test_host(root, checkpoint, proc)
                send.assert_not_called()
                process(14)
                crash_test_host(root, checkpoint, proc)
                send.assert_called_once_with(24, 9)
                process(15)
                with self.assertRaisesRegex(RuntimeError, 'exactly one'):
                    crash_test_host(root, checkpoint, proc)
                self.assertEqual(send.call_count, 1)


class SpectatorTests(unittest.TestCase):
    def test_finished_selection_cannot_hide_a_playable_message(self):
        watcher = Spectator(0)
        reply = {'lobby': [{'State': 'Resigned'}], 'offer': None, 'reset': False,
                 'messages': [{'name': 'SequenceMessage', 'value': {'msg': {
                     'name': 'SelectionWithTargetsRequired', 'value': {'counter': 7}}}},
                     {'name': 'SelectionFinished'}]}
        with self.assertRaisesRegex(AssertionError, 'playable choice'):
            watcher.observe(reply)
        with self.assertRaisesRegex(AssertionError, 'offered a move'):
            watcher.observe({**reply, 'messages': [], 'offer': {'Counter': 7}})

    def test_ai_victory_mid_poll_keeps_each_live_result_once(self):
        def reply(cursor, finished):
            return {'ok': True, 'next': cursor, 'reset': cursor == 0, 'gameOver': finished,
                    'lobby': [{'State': 'Resigned'}], 'offer': None,
                    'messages': [{'name': 'SequenceMessage', 'value': {'msg': {'name': 'GameResults'}}}] if finished else []}

        # Seat one was polled before the AI won. Reading seat two again would
        # discard the final standings from its first poll.
        responses = [reply(0, False)] * 6 + [reply(1, False)] + [reply(1, True)] * 5 + [reply(2, True)]
        with patch('gameplay_seats.exchange', side_effect=responses) as send:
            seats = GameplaySeats({'tokens': list(range(6))})
            seats.spectators[0] = Spectator(0)
            replies, active = seats.poll()
            self.assertFalse(active)
            self.assertTrue(all(r['gameOver'] and len(r['messages']) == 1 for r in replies))
            self.assertEqual(send.call_args.args[1], {'op': 'poll', 'token': 0, 'after': 1})


class DriverTests(unittest.TestCase):
    def test_movement_cancel_only_skips_an_offered_optional_destination(self):
        target = {'name': 'EntityListTargetInformation', 'forced': False, 'minimumToSelect': 1,
                  'selected': True, 'validTargets': ['clearing'], 'numberToSelect': 1}
        selection = {'name': 'SelectionWithTargetsRequired', 'value': {
            'counter': 18, 'forced': False, 'sourceID': 'ability', 'ignoreFirst': True,
            'prompt': {'id': 'tuber.canis.actions.MovePieces.SelectDestination'},
            'targetMap': {'move': [target]}}}
        self.assertEqual(cancel_destination(selection),
                         {'counter': 18, 'op': 'targets', 'source': 'move', 'targets': [{'kind': 'entities', 'values': []}]})
        for field, value in [('forced', True), ('selected', False), ('validTargets', [])]:
            with self.subTest(field=field), patch.dict(target, {field: value}):
                self.assertIsNone(cancel_destination(selection))
        for field, value in [('forced', True), ('targetMap', {}), ('prompt', {'id': 'discard'})]:
            with self.subTest(field=field), patch.dict(selection['value'], {field: value}):
                self.assertIsNone(cancel_destination(selection))

    def test_alliance_regression_requires_recruit_organize_then_undo(self):
        sequence = AllianceActions()
        rng = random.Random(0)
        def offer(label, selected, targets, forced):
            return {'name': 'SelectionWithTargetsRequired', 'value': {
                'counter': 41, 'forced': False,
                'prompt': {'id': 'tuber.canis.actions.WoodlandAllianceActions.WoodlandAllianceEveningAction'},
                'targetMap': {'action': [{'name': 'EntityListTargetInformation', 'selected': selected,
                    'validTargets': targets, 'numberToSelect': 1, 'minimumToSelect': 0, 'forced': forced,
                    'targetPrompt': {'id': label}}]}}}
        recruit = sequence.request(offer('WoodlandAllianceRecruitAbility', False, ['base'], True), rng, set())
        self.assertEqual(recruit['targets'], [])
        organize = sequence.request(offer('OrganizeAbility', True, ['clearing'], True), rng, set())
        self.assertEqual(organize['targets'], [{'kind': 'entities', 'values': ['clearing']}])
        self.assertFalse(sequence.done)
        undo = sequence.request(offer('undoAbility.prompt', False, [], False), rng, set())
        self.assertEqual(undo['targets'], [])
        self.assertTrue(sequence.done)

    def test_recruit_omits_automatic_targets(self):
        selection = {'name': 'SelectionWithTargetsRequired', 'value': {
            'counter': 41, 'forced': True, 'prompt': {'id': 'WoodlandAllianceEveningAction'},
            'targetMap': {'recruit': [{'name': 'EntityListTargetInformation', 'selected': False,
                'validTargets': ['base'], 'numberToSelect': 1, 'minimumToSelect': 1, 'forced': True}]}}}
        self.assertEqual(choose(selection, random.Random(0), set()), {
            'counter': 41, 'op': 'targets', 'source': 'recruit', 'targets': []})

    def test_undo_uses_the_offered_undo_action(self):
        selection = {'name': 'SelectionWithTargetsRequired', 'value': {
            'counter': 42, 'targetMap': {
                'move': [],
                'undo': [{'name': 'EntityListTargetInformation', 'forced': False,
                          'validTargets': [], 'targetPrompt': {'id': 'undoAbility.prompt'}}]}}}
        self.assertEqual(choose_undo(selection), {'counter': 42, 'op': 'targets', 'source': 'undo',
                                                 'targets': [{'kind': 'entities', 'values': []}]})
        selection['value']['targetMap']['undo'][0]['selected'] = False
        self.assertEqual(choose_undo(selection), {'counter': 42, 'op': 'targets', 'source': 'undo', 'targets': []})
        selection['value']['targetMap']['undo'][0]['forced'] = True
        self.assertIsNone(choose_undo(selection))
        del selection['value']['targetMap']['undo']
        self.assertIsNone(choose_undo(selection))

    def test_riverfolk_can_buy_available_services_or_decline(self):
        selection = {'name': 'ArchetypeCustomChoiceRequired', 'value': {
            'counter': 231, 'forced': False,
            'prompt': {'id': 'tuber.canis.actions.RiverfolkCompanyActions.BuyRiverfolkServices'},
            'buttons': [[{'name': 500041, 'value': disabled}] for disabled in (False, True, False)]}}
        choices = {choose(selection, random.Random(seed), set())['choice'] for seed in range(20)}
        self.assertEqual(choices, {None, 0, 2})
        selection['value']['buttons'] = [[{'name': 500041, 'value': True}]]
        self.assertIsNone(choose(selection, random.Random(0), set())['choice'])

    def test_optional_steps_can_end_even_when_sources_remain(self):
        selection = {'name': 'SelectionWithTargetsRequired', 'value': {
            'counter': 1, 'forced': False, 'prompt': {'id': 'optional-step'},
            'targetMap': {'clearing': []}}}
        choices = {choose(selection, random.Random(seed), set())['op'] for seed in range(20)}
        self.assertEqual(choices, {'pass', 'targets'})
        selection['value']['forced'] = True
        self.assertTrue(all(choose(selection, random.Random(seed), set())['op'] == 'targets'
                            for seed in range(20)))

    def test_weighted_choice_fills_budget_without_exceeding_it(self):
        weights = {'first': 2, 'second': 3, 'third': 4}
        selection = {'name': 'SelectionWithTargetsRequired', 'value': {
            'counter': 1, 'forced': True, 'prompt': {'id': 'weighted'},
            'targetMap': {'source': [{'name': 'KnapsackEntityListTargetInformation',
                                      'selectionMode': 'AsMuchAsPossibleButNoMoreThan',
                                      'targetWeight': 5, 'validTargets': weights}]}}}
        for seed in range(10):
            chosen = choose(selection, random.Random(seed), set())['targets'][0]['values']
            total = sum(weights[target] for target in chosen)
            self.assertLessEqual(total, 5)
            self.assertEqual(len(chosen), len(set(chosen)))
            self.assertTrue(all(total + cost > 5 for target, cost in weights.items() if target not in chosen))

    def test_automatically_selected_source_still_requires_its_targets(self):
        selection = {'name': 'SelectionWithTargetsRequired', 'value': {
            'counter': 33, 'forced': False, 'ignoreFirst': True, 'sourceID': 'recruiter',
            'prompt': {'id': 'place-recruiter'}, 'targetMap': {'recruiter': [{
                'name': 'EntityListTargetInformation', 'validTargets': ['clearing'],
                'numberToSelect': 1, 'minimumToSelect': 1, 'forced': True}]}}}
        for seed in range(20):
            self.assertEqual(choose(selection, random.Random(seed), set())['op'], 'targets')

    def test_optional_action_without_required_targets_passes(self):
        selection = {'name': 'SelectionWithTargetsRequired', 'value': {
            'counter': 243, 'forced': False,
            'prompt': {'id': 'tuber.canis.actions.LordOfTheHundredsActions.NoClearingsForMob'},
            'targetMap': {'mob': [{'name': 'EntityListTargetInformation', 'validTargets': [],
                                   'numberToSelect': 1, 'minimumToSelect': 1, 'forced': False}]}}}
        self.assertEqual(choose(selection, random.Random(0), set()), {'counter': 243, 'op': 'pass'})
        selection['value']['targetMap']['mob'][0]['validTargets'] = ['clearing']
        self.assertEqual(choose(selection, random.Random(0), set()), {
            'counter': 243, 'op': 'targets', 'source': 'mob',
            'targets': [{'kind': 'entities', 'values': ['clearing']}]})


if __name__ == '__main__':
    unittest.main()
