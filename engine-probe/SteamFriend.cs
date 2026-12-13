using System.Globalization;

namespace RootEngineProbe;

// The suffix stays in the host's picker and confirmation. It is never sent
// to the room. Use just enough digits to distinguish friends with one name.
internal sealed record SteamFriend(ulong Id, string Name, string Label)
{
    public static SteamFriend[] List(IEnumerable<(ulong Id, string Name)> people)
    {
        var friends = new List<SteamFriend>();
        foreach (var group in people.Where(person => person.Id != 0).DistinctBy(person => person.Id)
                     .Select(person => (person.Id, Name: MatchLobby.CleanName(person.Name).Trim()))
                     .GroupBy(person => person.Name.Length == 0 ? "Steam friend" : person.Name,
                         StringComparer.OrdinalIgnoreCase))
        {
            var digits = 4;
            var count = group.Count();
            while (group.Select(friend => Suffix(friend.Id, digits)).Distinct().Count() < count) digits++;
            foreach (var person in group)
            {
                var name = person.Name.Length == 0 ? "Steam friend" : person.Name;
                friends.Add(new(person.Id, name, count > 1 ? $"{name} · {Suffix(person.Id, digits)}" : name));
            }
        }
        return friends.OrderBy(friend => friend.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(friend => friend.Id).ToArray();
    }

    private static string Suffix(ulong id, int digits) =>
        id.ToString("D" + digits, CultureInfo.InvariantCulture)[^digits..];
}
