namespace PoETool;

/// Looks on the trade site for timeless jewels with one of the best numbers. The site takes only so many at once, so they go in
/// parts, the best ones first, and each part is a click of the player's.
class JewelSearch(Timeless timeless, JewelKind kind, JewelSocket socket, List<NumberFound> best, int counted, Leader? leader)
{
    /// How many modifiers the site takes in a search: it found about twenty too many without a login, and about fifty with one.
    private const int Small = 15, Big = 45;
    private int most = Small;
    private readonly Dictionary<int, NumberFound> known = best.ToDictionary(b => b.Number);

    public TradeItem Item { get; } = new()
    {
        Rarity = "Unique", Name = kind.Name, Base = "Timeless Jewel", WrittenBase = "Timeless Jewel", Category = "Jewel",
        // The numbers need all the room there is, so nothing is asked about corruption: it changes nothing that matters here.
        Sanctified = true,
    };

    /// The best one that is searched for now.
    public int From { get; private set; }
    /// A search for each leader, and one for any, which has room for fewer numbers.
    public List<TradePreset> Presets { get; private set; } = [];

    private int Each(Leader? of) => Math.Max(1, most / (of is null ? kind.Leaders.Length : 1));
    private int Until(Leader? of) => Math.Min(best.Count, From + Each(of));

    public TradePreset Start(bool login)
    {
        most = login ? Big : Small;
        Make();
        return Presets[leader is null ? ^1 : Array.IndexOf(kind.Leaders, leader)];
    }

    private void Make() => Presets = [.. kind.Leaders.Append(null).Select(l => new TradePreset
    {
        Name = l?.Name ?? "Anyone", Item = Item,
        Filters = [new() { Ids = ["number"], Text = "", Kind = "not", Hidden = true, On = true,
            OneOf = [.. best.Skip(From).Take(Each(l)).SelectMany(b => (l is null ? kind.Leaders : [l]).Select(x => ($"explicit.stat_3418580811|{x.Option}", b.Number)))] }],
    })];

    private Leader? Of(TradePreset tab) => kind.Leaders.FirstOrDefault(l => l.Name == tab.Name);

    public bool HasNext(TradePreset tab) => Until(Of(tab)) < best.Count;
    public string NextText(TradePreset tab) => $"Search the next {Math.Min(Each(Of(tab)), best.Count - Until(Of(tab)))} numbers";

    /// Gives back the same tab for the numbers after these, or for the first ones again.
    public TradePreset Next(TradePreset tab) => Again(tab, Until(Of(tab)));
    public TradePreset Restart(TradePreset tab) => Again(tab, 0);

    /// The site found it too much. False when there is nothing left to take away.
    public TradePreset? Smaller(TradePreset tab)
    {
        if (Each(Of(tab)) == 1) return null;
        most /= 2;
        return Again(tab, From);
    }

    /// With a login there is room for more.
    public TradePreset Bigger(TradePreset tab) { most = Big; return Again(tab, From); }

    private TradePreset Again(TradePreset tab, int from)
    {
        From = from;
        Make();
        return Presets.First(p => p.Name == tab.Name);
    }

    public string Where => "For the socket near " + timeless.Near(socket);
    public string Shown(TradePreset tab)
    {
        int until = Until(Of(tab));
        var (top, low) = (best[From].Hits, best[until - 1].Hits);
        return $"Numbers {From + 1} to {until} of {best.Count:N0}, best first: {(top == low ? top : $"{low} to {top}")} of your {counted} notables become what you want";
    }

    /// What an offer has: its number, and how good that is.
    public (string Number, string Hits) On(TradeItem offer) =>
        Timeless.NumberOn(offer) is { } n ? (n.ToString(), known.TryGetValue(n, out var f) ? $"{f.Hits} of {counted}" : "") : ("?", "");
}
