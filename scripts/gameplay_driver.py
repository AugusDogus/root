"""Seeded legal-action policy for exercising the six-faction match."""


def target_prompt(item):
    return (item.get('targetPrompt') or {}).get('id') or ''


def prompt_id(selection):
    # The Protector hireling puts its prompt on the target, with no
    # selection-level prompt. Keep these distinct in progress reports.
    value = selection['value']
    if prompt := (value.get('prompt') or {}).get('id'):
        return prompt
    return next((prompt for items in value.get('targetMap', {}).values()
                 for item in items if (prompt := target_prompt(item))), selection['name'])


def disabled_buttons(buttons):
    # CoreAttributes.Disabled is serialized as attribute 500041. Keep the
    # original indexes because they are used in the native response.
    return {index for index, button in enumerate(buttons)
            if any(attribute['name'] == 500041 and attribute['value'] for attribute in button)}


def cancel_destination(selection):
    if selection['name'] != 'SelectionWithTargetsRequired':
        return None
    value = selection['value']
    if (prompt_id(selection) != 'tuber.canis.actions.MovePieces.SelectDestination' or
            value['forced'] or not value.get('ignoreFirst') or len(value['targetMap']) != 1):
        return None
    # Native movement offers the selected clearing as its response key.
    # The ability's sourceID can be a completely different entity.
    source, targets = next(iter(value['targetMap'].items()))
    if len(targets) != 1:
        return None
    target = targets[0]
    if (target['name'] != 'EntityListTargetInformation' or target['forced'] or
            not target['selected'] or not target['validTargets']):
        return None
    return {'counter': value['counter'], 'op': 'targets', 'source': source,
            'targets': [{'kind': 'entities', 'values': []}]}


def choose_undo(selection):
    if selection['name'] != 'SelectionWithTargetsRequired':
        return None
    value = selection['value']
    for source, information in value['targetMap'].items():
        if not any(target_prompt(item) == 'undoAbility.prompt' for item in information):
            continue
        if all(item['name'] == 'EntityListTargetInformation' and not item.get('forced', False)
               and not item['validTargets'] for item in information):
            return {'counter': value['counter'], 'op': 'targets', 'source': source,
                    'targets': [{'kind': 'entities', 'values': []} for item in information if item.get('selected', True)]}
    return None


def choose(selection, rng, undo_ids):
    value = selection['value']
    request = {'counter': value['counter']}
    name = selection['name']
    if name == 'RiverfolkPricesRequired':
        return {**request, 'op': 'prices', 'handCard': 1, 'riverboats': 1, 'mercenaries': 1}
    if name == 'ArchetypeCustomChoiceRequired':
        disabled = disabled_buttons(value['buttons'])
        available = [index for index in range(len(value['buttons'])) if index not in disabled]
        prompt = prompt_id(selection)
        if not value['forced'] and (not available or (prompt.endswith('.BuyRiverfolkServices') and rng.randrange(4) == 0)):
            return {**request, 'op': 'custom', 'choice': None}
        if not available:
            raise ValueError(f'No enabled button for forced choice {prompt}')
        return {**request, 'op': 'custom', 'choice': rng.choice(available)}
    if name == 'CustomChoiceRequired':
        return {**request, 'op': 'custom', 'choice': rng.randrange(len(value['buttons']))}
    if name == 'IntChoiceRequired':
        return {**request, 'op': 'custom', 'choice': value['min']}
    if name != 'SelectionWithTargetsRequired':
        raise ValueError(f'Unsupported selection: {name}')
    prompt = prompt_id(selection)
    for source, information in value['targetMap'].items():
        if any(target_prompt(item) == 'undoAbility.prompt' for item in information):
            undo_ids.add(source)
    # Sway auto-selects the source but still permits finishing the phase.
    # Root lists ministers even with no eligible cards. A failed reveal
    # can also return to the ordinary minister prompt for another try.
    if not value['forced'] and (prompt == 'prompt.duchy.sway.minister.noneavailable'
                                or (prompt == 'prompt.duchy.sway.minister' and rng.randrange(2) == 0)):
        return {**request, 'op': 'pass'}
    if not value['forced'] and ('.undo.' in prompt or prompt.endswith(('.ChooseDecrees', '.NoActions'))):
        return {**request, 'op': 'pass'}
    # Optional phases can keep offering sources after an attempted action.
    # Exercise their Skip/Continue choice too, rather than retrying forever.
    if not value['forced'] and not value.get('ignoreFirst', False) and rng.randrange(4) == 0:
        return {**request, 'op': 'pass'}
    candidates = []
    for source, information in value['targetMap'].items():
        if any(target_prompt(item) == 'undoAbility.prompt' or 'Undo' in (item.get('overrideKind') or '') for item in information):
            continue
        targets = []
        actionable = True
        for item in information:
            if not item.get('selected', True):
                continue
            kind = item['name']
            if kind in ('EntityListTargetInformation', 'RevealEntityListTargetInformation'):
                valid = [target for target in item['validTargets'] if target not in undo_ids]
                if not valid and item['validTargets']:
                    actionable = False
                    break
                count = min(item['numberToSelect'], len(valid))
                if count < 0:
                    raise ValueError(f'Negative selection count: {item}')
                # A required hireling ability can have no legal destination.
                # Root still requires the ability's source and an empty
                # optional target. Passing the entire selection is illegal.
                acknowledge = (value['forced'] and not valid and
                               target_prompt(item) == 'prompts.hirelings.forced.move.unavailable')
                if not item.get('forced', False) and count < item.get('minimumToSelect', 0) and not acknowledge:
                    actionable = False
                    break
                targets.append({'kind': 'entities', 'values': rng.sample(valid, count)})
            elif kind == 'KnapsackEntityListTargetInformation':
                if item['selectionMode'] != 'AsMuchAsPossibleButNoMoreThan':
                    raise ValueError(f'Unsupported weighted selection mode: {item["selectionMode"]}')
                remaining = item['targetWeight']
                weights = list(item['validTargets'].items())
                if remaining < 0 or any(weight < 0 for _, weight in weights):
                    raise ValueError('Negative weighted selection budget or cost')
                chosen = []
                for target, weight in rng.sample(weights, len(weights)):
                    if weight <= remaining:
                        chosen.append(target)
                        remaining -= weight
                targets.append({'kind': 'entities', 'values': chosen})
            elif kind == 'XTargetInformation':
                targets.append({'kind': 'number', 'value': item['max']})
            elif kind == 'CustomChoiceTargetInformation':
                targets.append({'kind': 'number', 'value': rng.randrange(len(item['choices']))})
            else:
                raise ValueError(f'Unsupported target: {kind}')
        if not actionable:
            continue
        label = ' '.join(target_prompt(item) for item in information)
        priority = 2 if 'BattleAbility' in label else 1
        candidates.append((priority, {**request, 'op': 'targets', 'source': source, 'targets': targets}))
    if candidates:
        best = max(priority for priority, _ in candidates)
        return rng.choice([request for priority, request in candidates if priority == best])
    if not value['forced']:
        return {**request, 'op': 'pass'}
    raise ValueError('No non-undo action is available for the forced selection')
