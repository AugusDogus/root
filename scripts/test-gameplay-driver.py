#!/usr/bin/env python3
from collections import deque
import hashlib
import json
import os
from pathlib import Path
import random
import tempfile
import unittest
from unittest.mock import patch
from gameplay_driver import choose, choose_undo, cancel_destination, prompt_id
from gameplay_checks import check_private_snapshots, check_progress, check_victory
from gameplay_seats import GameplaySeats, Spectator
from alliance_actions import AllianceActions
from recovery_checks import crash_test_host
from test_client_support import prepared_lab
from expansion_cases import expansion_setup


class ExpansionTests(unittest.TestCase):
    def test_seed_replays_six_distinct_seats_with_compatible_expansions(self):
        setups = [expansion_setup(seed) for seed in range(256)]
        self.assertEqual([expansion_setup(seed) for seed in reversed(range(256))], setups[::-1])
        self.assertGreater(len({frozenset(item['Factions']) for item in setups}), 100)
        for key, expected in [('Map', range(4)), ('Deck', range(2)), ('AdvancedSetup', [False, True])]:
            self.assertEqual({setup[key] for setup in setups}, set(expected))
        for key, expected in [('Hirelings', range(16, 29)), ('Landmarks', range(6)), ('Characters', range(10)),
                              ('Factions', [0, 1, 2, 3, 5, 6, 7, 8, 9, 14, 15])]:
            self.assertEqual({value for setup in setups for value in setup[key]}, set(expected))
        for setup in setups:
            factions = setup['Factions']
            self.assertEqual(len(factions), len(set(factions)))
            self.assertEqual(len(factions), 6)
            self.assertTrue(5 not in factions or 3 in factions)
            self.assertEqual([bool(c) for c in setup['Characters']], [f in (3, 5) for f in factions])
            characters = [c for c in setup['Characters'] if c]
            self.assertEqual(len(set(characters)), len(characters))
            self.assertEqual(len(set(setup['Landmarks'])), 2)
            self.assertNotIn({2: 1, 3: 0}.get(setup['Map']), setup['Landmarks'])
            self.assertEqual(len(set(setup['Hirelings'])), 3)
            for faction, hireling in [(0, 16), (1, 17), (2, 18), (3, 19), (5, 19), (6, 24), (7, 25),
                                      (8, 28), (9, 27), (14, 22), (15, 21)]:
                if faction in factions:
                    self.assertNotIn(hireling, setup['Hirelings'])
        self.assertTrue(any(8 in item['Factions'] and 26 in item['Hirelings'] for item in setups))


class PreparedLabTests(unittest.TestCase):
    def test_prepared_run_requires_matching_packaged_plugins(self):
        with tempfile.TemporaryDirectory() as directory, patch('test_client_support.TEST_RUNS', Path(directory).resolve()):
            run = '20261213T000000Z-01234567'
            lab = Path(directory).resolve() / run / 'release-lab'
            for role in ('host', 'client'):
                plugin = lab / role / 'game/BepInEx/plugins/EngineProbe.dll'
                plugin.parent.mkdir(parents=True)
                plugin.write_bytes(b'packaged')
            manifest = {'version': 'test', 'plugin_sha256': hashlib.sha256(b'packaged').hexdigest()}
            (lab / 'prepared.json').write_text(json.dumps(manifest))
            self.assertEqual(prepared_lab(run), lab)
            plugin.write_bytes(b'local')
            with self.assertRaisesRegex(ValueError, 'client plugin'):
                prepared_lab(run)
            with self.assertRaisesRegex(ValueError, 'run ID'):
                prepared_lab('../' + run)
            if os.name == 'posix':
                (lab / 'host/compatdata').symlink_to(directory)
                with self.assertRaisesRegex(ValueError, 'prefix'):
                    prepared_lab(run)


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


class PrivateViewTests(unittest.TestCase):
    def snapshots(self):
        # Shared entity names are common with two Vagabonds. Only the owner
        # may see their own hand, except for the public Riverfolk hand.
        roster = [{'account': str(i), 'faction': faction} for i, faction in enumerate([3, 7, 5, 9, 8, 15])]
        replies = []
        for viewer in roster:
            nodes = [{'entityName': 'Deck', 'children': []}]
            for player in reversed(roster):
                visible = viewer == player or player['faction'] == 7
                cards = [player['account']] if visible else []
                nodes.append({'entityName': 'Player', 'owningPlayerID': player['account'],
                              'children': [{'entityName': 'Hand', 'children': cards}]})
            state = {'playerAccounts': [viewer['account']], 'entities': {'children': nodes}}
            message = {'name': 'SequenceMessage', 'value': {'msg': {'name': 'SerializedGameState', 'value': state}}}
            replies.append({'ok': True, 'roster': roster, 'messages': [message]})
        return replies

    def test_hands_follow_accounts_and_public_faction(self):
        with patch('gameplay_checks.exchange', side_effect=self.snapshots()):
            result = check_private_snapshots({'tokens': range(6)})
            self.assertEqual(result, {'ownHandCounts': [1] * 6, 'riverfolkPublicCards': 1})

    def test_other_vagabond_cannot_see_the_first_hand(self):
        views = self.snapshots()
        nodes = views[2]['messages'][0]['value']['msg']['value']['entities']['children']
        nodes[-1]['children'][0]['children'] = ['private']
        with patch('gameplay_checks.exchange', side_effect=views):
            with self.assertRaisesRegex(AssertionError, 'Seat 3 sees seat 1'):
                check_private_snapshots({'tokens': range(6)})

    def test_riverfolk_public_hand_must_agree(self):
        views = self.snapshots()
        nodes = views[2]['messages'][0]['value']['msg']['value']['entities']['children']
        nodes[-2]['children'][0]['children'] = []
        with patch('gameplay_checks.exchange', side_effect=views):
            with self.assertRaisesRegex(AssertionError, 'Riverfolk'):
                check_private_snapshots({'tokens': range(6)})


class VictoryTests(unittest.TestCase):
    def replies(self):
        return [{'gameOver': True, 'winner': '5', 'roster': [{'account': str(i)} for i in range(6)],
                 'messages': [{'name': 'SequenceMessage', 'value': {'msg': {'name': 'GameResults', 'value': {
                     'results': [{'accountid': str(i), 'didWin': i == 5, 'score': 30 if i == 5 else i, 'wasDominanceWin': False}
                                 for i in range(6)], 'actionLog': []}}}}]} for _ in range(6)]

    def test_all_six_seats_must_agree_on_the_results(self):
        replies = self.replies()
        self.assertEqual(check_victory(replies)[0], 6)
        replies[4]['messages'][0]['value']['msg']['value']['results'][0]['score'] = 24
        with self.assertRaisesRegex(AssertionError, 'same final standings'):
            check_victory(replies)

    def test_a_winner_must_reach_a_victory_condition(self):
        replies = self.replies()
        for reply in replies:
            reply['messages'][0]['value']['msg']['value']['results'][5]['score'] = 29
        with self.assertRaisesRegex(AssertionError, 'victory condition'):
            check_victory(replies)

    def test_rules_error_with_six_identical_results_is_not_a_victory(self):
        replies = self.replies()
        for reply in replies:
            reply['winner'] = None
            for row in reply['messages'][0]['value']['msg']['value']['results']:
                row.update(didWin=False, score=5)
        with self.assertRaisesRegex(AssertionError, 'without a winner'):
            check_victory(replies)

    def test_winner_and_participants_must_match_the_roster_even_if_all_views_agree(self):
        replies = self.replies()
        for reply in replies:
            reply['winner'] = '1'
        with self.assertRaisesRegex(AssertionError, 'reported winner'):
            check_victory(replies)
        for reply in replies:
            reply['winner'] = '5'
            reply['messages'][0]['value']['msg']['value']['results'][1]['accountid'] = '0'
        with self.assertRaisesRegex(AssertionError, 'roster'):
            check_victory(replies)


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
    def test_null_prompt_does_not_hide_a_valid_selection(self):
        target = {'name': 'EntityListTargetInformation', 'targetPrompt': None, 'overrideKind': None,
                  'numberToSelect': 1, 'validTargets': ['forest'], 'forced': True}
        selection = {'name': 'SelectionWithTargetsRequired', 'value': {
            'counter': 17, 'prompt': None, 'forced': True, 'targetMap': {'source': [target]}}}
        self.assertEqual(prompt_id(selection), selection['name'])
        self.assertIsNone(choose_undo(selection))
        self.assertEqual(choose(selection, random.Random(0), set())['targets'], [{'kind': 'entities', 'values': ['forest']}])

    def test_unavailable_hireling_move_acknowledges_forced_source(self):
        target = {'name': 'EntityListTargetInformation', 'targetPrompt': {'id': 'prompts.hirelings.forced.move.unavailable'},
                  'validTargets': [], 'selected': True, 'numberToSelect': 1, 'minimumToSelect': 1, 'forced': False}
        selection = {'name': 'SelectionWithTargetsRequired', 'value': {
            'counter': 19, 'forced': True, 'ignoreFirst': True, 'prompt': {'id': 'tuber.canis.actions.RequiredAbilitySelect'},
            'targetMap': {'hireling': [target]}}}
        expected = {'counter': 19, 'op': 'targets', 'source': 'hireling', 'targets': [{'kind': 'entities', 'values': []}]}
        self.assertEqual(choose(selection, random.Random(0), set()), expected)
        selection['value']['ignoreFirst'] = False
        selection['value']['targetMap']['undo'] = [{'name': 'EntityListTargetInformation', 'selected': False,
                                                    'targetPrompt': {'id': 'undoAbility.prompt'}}]
        self.assertEqual(choose(selection, random.Random(0), set()), expected)

    def test_hireling_with_only_a_target_prompt(self):
        target = {'name': 'EntityListTargetInformation', 'targetPrompt': {'id': 'prompts.stoic.protector.when.hired'},
                  'selected': True, 'numberToSelect': 1, 'validTargets': ['forest'], 'forced': True}
        choice = {'name': 'SelectionWithTargetsRequired',
                  'value': {'counter': 16, 'forced': True, 'targetMap': {'hireling': [target]}}}
        self.assertEqual(prompt_id(choice), 'prompts.stoic.protector.when.hired')
        self.assertIsNone(cancel_destination(choice))
        self.assertEqual(choose(choice, random.Random(7), set()), {
            'counter': 16, 'op': 'targets', 'source': 'hireling', 'targets': [{'kind': 'entities', 'values': ['forest']}]})

    def test_no_progress_requires_same_seat_and_scores_across_repeated_choices(self):
        recent = deque(maxlen=6)
        for step in range(20):
            check_progress(recent, step % 2, 'reveal', (0, 0))
        for step in range(20):
            check_progress(recent, 0, 'reveal', (step, 0))
        for step in range(5):
            check_progress(recent, 1, ('reveal', 'unavailable')[step % 2], (20, 0))
        with self.assertRaisesRegex(AssertionError, 'Seat 2.*reveal.*unavailable'):
            check_progress(recent, 1, 'unavailable', (20, 0))

    def test_duchy_can_end_sway_after_failing_to_reveal_enough_cards(self):
        target = {'name': 'EntityListTargetInformation', 'forced': False, 'selected': True,
                  'minimumToSelect': 0, 'numberToSelect': 1, 'validTargets': ['first', 'second'],
                  'overrideKind': 'DuchySwayMinister'}
        selection = {'name': 'SelectionWithTargetsRequired', 'value': {
            'counter': 41, 'forced': False, 'ignoreFirst': True, 'sourceID': 'sway',
            'prompt': {'id': 'prompt.duchy.sway.minister.noneavailable'}, 'targetMap': {'sway': [target]}}}
        self.assertEqual(choose(selection, random.Random(0), set()), {'counter': 41, 'op': 'pass'})
        with patch.dict(selection['value'], forced=True):
            self.assertEqual(choose(selection, random.Random(0), set())['op'], 'targets')
        with patch.dict(selection['value']['prompt'], id='prompt.duchy.sway.minister'):
            actions = {choose(selection, random.Random(seed), set())['op'] for seed in range(20)}
            self.assertEqual(actions, {'targets', 'pass'})
            with patch.dict(selection['value'], forced=True):
                self.assertTrue(all(choose(selection, random.Random(seed), set())['op'] == 'targets'
                                    for seed in range(20)))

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

    def test_duchy_build_uses_only_enabled_buttons_at_their_original_indexes(self):
        value = {'counter': 21, 'forced': False,
                 'prompt': {'id': 'tuber.canis.abilities.UndergroundDuchyAbilities.DuchyChooseBuilding'},
                 'buttons': [[{'name': 500041, 'value': False}], [{'name': 500041, 'value': True}]]}
        selection = {'name': 'ArchetypeCustomChoiceRequired', 'value': value}
        for enabled in (0, 1):
            for seed in range(10):
                self.assertEqual(choose(selection, random.Random(seed), set()),
                                 {'op': 'custom', 'counter': 21, 'choice': enabled})
            value['buttons'].reverse()
        value['buttons'][0][0]['value'] = True
        self.assertIsNone(choose(selection, random.Random(0), set())['choice'])
        value['forced'] = True
        with self.assertRaisesRegex(ValueError, 'DuchyChooseBuilding'):
            choose(selection, random.Random(0), set())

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
