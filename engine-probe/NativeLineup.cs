using tuber.client.data;
using tuber.client.match.data;
using tuber.client.menus.prompts;
using tuber_canis.data;
using static RootEngineProbe.LineupSeat;
using PlayerType = tuber.client.data.PlayerTypeData.PlayerType;

namespace RootEngineProbe;

// A preview owns a copy of the host's choices. Only Apply touches the prompt.
internal sealed class NativeLineup
{
    private readonly ConfigureGamePrompt prompt;
    private readonly LineupPlanner planner;
    private readonly Draw[] choices;
    private readonly LineupSeat[] seats;
    private readonly Factions[] pool;
    private readonly (PlayerType Type, Factions Faction)[] original;
    public Lineup? Preview { get; private set; }
    public int Minimum => planner.Minimum;

    public static string? Restriction(ConfigureGamePrompt prompt)
    {
        var config = prompt.PromptData.GetOne<TuberMatchConfigData>();
        if (config.AdvancedSetup && !config.DisableFactionDraft)
            return "Players draft their factions in this game. Turn off the faction draft in Game Settings to choose a lineup here.";
        if (config.RandomFactions)
            return "Root will assign factions when the match starts. Turn off Random Factions in Game Settings to preview a lineup here.";
        return null;
    }

    private static Factions[] Pool(ConfigureGamePrompt prompt)
    {
        var enabled = prompt.PromptData.GetOne<AvailableFactionsData>();
        return enabled.Available.data.ToArray().Except(enabled.Banned.data.ToArray())
            .Where(id => id != Factions.Invalid && (lib.data.FactionUtils.ReleasedPlayerFactions.Contains(id) ||
                lib.data.FactionUtils.ClockworkFactions.Contains(id))).ToArray();
    }

    private int[] Allowed(int seat)
    {
        var allowed = prompt.PlayerSlots[seat].GetOne<AllowedRandomFactionsData>().AllowedFactions.ToArray();
        // Online guest slots have no personal filter until they become local.
        return pool.Where(id => allowed.Length == 0 || allowed.Contains(id)).Select(id => (int)id).ToArray();
    }

    public NativeLineup(ConfigureGamePrompt prompt)
    {
        this.prompt = prompt;
        pool = Pool(prompt);
        planner = new LineupPlanner(pool.Select(Rule), lib.data.FactionUtils.MinimumReachForPlayerCount(6));
        seats = new LineupSeat[6];
        choices = new Draw[6];
        original = new (PlayerType, Factions)[6];
        for (var index = 0; index < 6; index++)
        {
            var slot = prompt.PlayerSlots[index];
            choices[index] = new Draw(Allowed(index));
            var type = slot.GetOne<PlayerTypeData>().Type;
            var selected = NativeSeatCaption.Read(slot.GetOne<FactionData>())
                ?? throw new InvalidDataException("Root could not read one of the faction choices. Close the preview and select the faction again.");
            original[index] = (type, selected);
            seats[index] = type switch
            {
                PlayerType.Human when index != 0 => new Guest(),
                PlayerType.Clockwork when MatchSetup.IsClockwork((int)selected) => new Keep((int)selected),
                PlayerType.Clockwork => throw new InvalidDataException("Choose a Clockwork faction for each bot before shuffling the other seats."),
                PlayerType.CPU or PlayerType.Human => selected == Factions.Invalid ? choices[index] : new Keep((int)selected),
                _ => throw new InvalidDataException("Open all six seats before choosing a lineup.")
            };
        }
        Shuffle();
    }

    private static FactionRule Rule(Factions id) => new((int)id,
        lib.data.FactionUtils.reachForFaction.TryGetValue(id, out var value) ? value : null,
        lib.data.FactionUtils.mutuallyExclusiveFactions.TryGetValue(id, out var conflicts)
            ? conflicts.Select(value => (int)value).ToArray() : Array.Empty<int>());

    public int Faction(int seat) => seats[seat] switch
    {
        Keep keep => keep.Faction,
        Guest => (int)Factions.Invalid,
        _ => Preview?.Factions[seat] ?? (int)Factions.Invalid
    };

    public bool Open(int seat) => seats[seat] is Guest;
    public bool Pinned(int seat) => seats[seat] is Keep;
    public bool CanShuffle => seats.Any(seat => seat is Draw);
    public int Guests => seats.Count(seat => seat is Guest);

    public void TogglePin(int seat)
    {
        if (Open(seat) || MatchSetup.IsClockwork(Faction(seat))) return;
        if (Pinned(seat)) seats[seat] = choices[seat];
        else if (Preview is { } preview) seats[seat] = new Keep(preview.Factions[seat]);
        if (Preview is null) Shuffle();
    }

    public void SwitchSeat(int seat)
    {
        if (seat == 0 || MatchSetup.IsClockwork(Faction(seat))) return;
        seats[seat] = Open(seat) ? choices[seat] : new Guest();
        Shuffle();
    }

    public void Fill()
    {
        for (var index = 1; index < 6; index++)
            if (Open(index)) seats[index] = choices[index];
        Shuffle();
    }

    public void Shuffle() => Preview = planner.Suggest(seats, Random.Shared, Preview?.Factions);

    public bool Apply()
    {
        if (Preview is not { } proposal || prompt.Resolved || Restriction(prompt) is not null ||
            prompt.PlayerSlots.Count != 6 || !Pool(prompt).SequenceEqual(pool)) return false;
        // Don't apply an old preview over a changed native choice.
        for (var index = 0; index < 6; index++)
        {
            var slot = prompt.PlayerSlots[index];
            if (slot.GetOne<PlayerTypeData>().Type != original[index].Type ||
                NativeSeatCaption.Read(slot.GetOne<FactionData>()) != original[index].Faction ||
                !Allowed(index).SequenceEqual(choices[index].Allowed)) return false;
        }
        for (var index = 0; index < 6; index++)
        {
            var slot = prompt.PlayerSlots[index];
            if (MatchSetup.IsClockwork(proposal.Factions[index])) continue;
            var type = slot.GetOne<PlayerTypeData>();
            var target = index == 0 || Open(index) ? PlayerType.Human : PlayerType.CPU;
            if (type.Type != target) type.Type = target;
            var faction = (Factions)proposal.Factions[index];
            if (faction != original[index].Faction)
                slot.GetOne<FactionData>().Faction = new Il2CppSystem.Nullable<Factions>(faction);
        }
        return true;
    }
}
