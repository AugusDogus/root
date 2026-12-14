"""Deterministic six-human lineups for the isolated native expansion sweep."""
import random


# The native validator still checks each table against the installed game.
# Root 2.1.5 FactionUtils.mutuallyExclusiveFactions, restricted to human
# factions and hirelings. The Protector (26) conflicts with no faction.
FACTION_HIRELINGS = {0: 16, 1: 17, 2: 18, 3: 19, 5: 19, 6: 24, 7: 25, 8: 28, 9: 27, 14: 22, 15: 21}


def expansion_setup(seed):
    rng = random.Random(seed)
    militants = (0, 1, 8, 14, 15)
    factions = rng.sample(militants, 2)
    remaining = [f for f in (*militants, 2, 3, 6, 7, 9) if f not in factions]
    if rng.randrange(4) == 0:
        factions.extend([3, 5])
        remaining.remove(3)
    factions.extend(rng.sample(remaining, 6 - len(factions)))
    rng.shuffle(factions)
    characters = iter(rng.sample(range(1, 10), 2))
    excluded = {FACTION_HIRELINGS.get(f) for f in factions}
    layout = rng.randrange(4)
    built_in = {2: 1, 3: 0}.get(layout)
    return {
        'Factions': factions,
        'Characters': [next(characters) if f in (3, 5) else 0 for f in factions],
        'Map': layout, 'Deck': rng.randrange(2), 'AdvancedSetup': rng.choice([False, True]),
        'Hirelings': rng.sample([h for h in range(16, 29) if h not in excluded], 3),
        'Landmarks': rng.sample([item for item in range(6) if item != built_in], 2),
    }
