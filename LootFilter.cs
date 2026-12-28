using System.Text.Json;
using System.Text.RegularExpressions;

namespace PoETool;

/// What drops are worth, in Exalted Orbs, and which normal bases are valuable from which item level, from data/prices.json (made by tools/build_prices.py).
record Prices(string League, DateTimeOffset Date, double Divine, Dictionary<string, double[]> Items, Dictionary<string, JsonElement[][]> Uniques,
    Dictionary<string, string[]>? Bases = null)
{
    public static Prices Parse(string json) => JsonSerializer.Deserialize<Prices>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
        is { Items.Count: > 0, Uniques.Count: > 0 } prices ? prices : throw new JsonException("No prices in the file.");
}

record Move(string Item, string Group, string From, string To, double Value);

/// Re-sorts a FilterBlade (NeverSink) filter by today's prices. Only the item lists of its price tiers change:
/// an item moves to the tier that fits its price and takes on that tier's colours and sound.
static partial class LootFilter
{
    /// First line of every filter made here; a file without it is somebody else's.
    public const string Mark = "# PoETool filter: do not edit, PoETool writes this file again when prices change.";

    private static readonly string[] Ladder = ["s", "a", "b", "c", "d"];
    /// Where FilterBlade keeps things that are worth less than the ladder.
    private static readonly string[] Cheap = ["e", "supplylow", "supplymagic", "supplieslow", "exhide"];
    private static readonly string[] UniqueTiers = ["t1", "t2", "multispecialhigh", "multispecial", "t3boss", "t3", "hideable"];
    /// Fewer trades than this say little about a price.
    private const int FewTrades = 20, FewListings = 10;

    private class Tier
    {
        public required string Group, Name;
        public required bool Shown;
        public required int First, End, ListLine;
        public required List<string> Items;
        public bool Changed;
    }

    /// The new filter text and what moved. Uniques worth less than uniquesFrom exalted are hidden; 0 leaves that to the filter.
    /// Throws InvalidDataException when the filter has no price tiers.
    public static (string Text, List<Move> Moves) Build(string source, string sourceName, Prices prices, int uniquesFrom = 0)
    {
        var lines = source.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        ShowBases(lines, prices.Bases ?? []);
        int length = lines.Count;
        var groups = ReadTiers(lines).GroupBy(t => t.Group).ToList();
        if (!groups.Any(g => g.Key == "currency"))
            throw new InvalidDataException("This filter has no price tiers to update. Pick one made with FilterBlade.");

        // Early in a league a divine is worth few exalted, so each step also has a floor in exalted.
        double divine = prices.Divine;
        double top = Math.Max(divine * 0.3, 10), high = Math.Max(divine * 0.033, 5);
        double[] steps = [top, high, Math.Max(divine * 0.011, 3), 2, 1];

        var moves = new List<Move>();
        foreach (var group in groups)
        {
            var tiers = group.ToDictionary(t => t.Name);
            if (group.Key == "uniques") SortUniques(tiers, prices, top, high, uniquesFrom, moves);
            else SortItems(tiers, prices, steps, moves);
        }

        foreach (var tier in groups.SelectMany(g => g).Where(t => t.Changed))
        {
            var line = lines[tier.ListLine];
            if (tier.Items.Count > 0)
                lines[tier.ListLine] = line[..line.IndexOf('"')] + string.Join(" ", tier.Items.Order(StringComparer.Ordinal).Select(i => $"\"{i}\""));
            else // The game rejects an empty list, so switch the whole block off, as FilterBlade does.
                for (int i = tier.First; i < tier.End; i++) lines[i] = "#" + lines[i];
        }
        if (uniquesFrom > 0) HideCheapUniques(lines);
        if (lines.Count != length) throw new InvalidDataException("The new loot filter did not pass its check, so the last one stays.");
        Check(source, lines);
        string[] header =
        [
            Mark,
            $"# Made from {sourceName} with prices of {prices.Date:yyyy-MM-dd HH:mm} UTC, {prices.League}.",
            "# The filter itself is NeverSink's (MIT licence), see filterblade.xyz. Prices are from poe.ninja.",
            "",
        ];
        return (string.Join("\r\n", header.Concat(lines)), moves);
    }

    /// NeverSink's blocks for valuable normal bases are switched off and without names in his standard filters.
    private static readonly Dictionary<string, string> BaseBlocks = new()
    {
        ["group1t1"] = "82 loud", ["group1t2"] = "82", ["group2t1"] = "81 loud", ["group2t2"] = "81", ["group3t2"] = "79",
    };

    /// Switches those blocks on, with the bases from our list that this filter knows: a wrong name would break the filter.
    private static void ShowBases(List<string> lines, Dictionary<string, string[]> bases)
    {
        var known = lines.SelectMany(l => Quoted().Matches(l)).Select(m => m.Groups[1].Value).ToHashSet();
        for (int i = 0; i < lines.Count; i++)
        {
            var head = BaseHead().Match(lines[i]);
            if (!head.Success || !BaseBlocks.TryGetValue(head.Groups[1].Value, out var list) || !bases.TryGetValue(list, out var all)) continue;
            int end = i + 1;
            while (end < lines.Count && lines[end].StartsWith("#\t")) end++;
            var block = lines[i..end];
            var names = all.Where(known.Contains).Distinct().Order(StringComparer.Ordinal).ToList();
            // Only a block that still means what the list does.
            if (names.Count == 0 || block.Any(l => l.Contains("BaseType")) || !block.Contains("#\tRarity Normal")
                || !block.Contains($"#\tItemLevel >= {list.Split(' ')[0]}")) continue;
            for (int l = i; l < end; l++) lines[l] = lines[l][1..];
            lines.Insert(lines.IndexOf("\tRarity Normal", i) + 1, "\tBaseType == " + string.Join(" ", names.Select(n => $"\"{n}\"")));
        }
    }

    /// The soft filters show even their lowest tier of uniques, and all of them show every unique ring for a recipe.
    private static void HideCheapUniques(List<string> lines)
    {
        for (int i = 0; i < lines.Count; i++)
        {
            var head = BlockHead().Match(lines[i]);
            if (!head.Success || head.Groups[2].Value != "uniques") continue;
            if (head.Groups[3].Value == "hideable") lines[i] = "Hide" + lines[i][4..];
            if (head.Groups[3].Value != "loreweaverecipe") continue;
            do lines[i] = "#" + lines[i];
            while (++i < lines.Count && lines[i].Trim().Length > 0 && char.IsWhiteSpace(lines[i][0]));
        }
    }

    /// The game drops the whole filter over one bad line, so nothing may be in the new one that was not in the old:
    /// no new kind of line, no new item name, no list without names. Throws rather than hand out a doubtful filter.
    private static void Check(string source, List<string> made)
    {
        static string Word(string line) => line.TrimStart().Split(' ', 2)[0];
        var before = source.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        var words = before.Select(Word).ToHashSet();
        var names = before.SelectMany(l => Quoted().Matches(l)).Select(m => m.Value).ToHashSet();
        bool fine = made.Any(l => l.StartsWith("Show")) && made.Where(l => !l.TrimStart().StartsWith('#')).All(l =>
            words.Contains(Word(l)) && l.Count(c => c == '"') % 2 == 0 && Quoted().Matches(l).All(m => names.Contains(m.Value))
            && (Word(l) != "BaseType" || l.Contains('"')));
        if (!fine) throw new InvalidDataException("The new loot filter did not pass its check, so the last one stays.");
    }

    private static List<Tier> ReadTiers(List<string> lines)
    {
        var tiers = new List<Tier>();
        for (int i = 0; i < lines.Count; i++)
        {
            var head = BlockHead().Match(lines[i]);
            if (!head.Success) continue;
            int end = i + 1;
            while (end < lines.Count && lines[end].Length > 0 && char.IsWhiteSpace(lines[end][0]) && lines[end].Trim().Length > 0) end++;
            int list = lines.FindIndex(i, end - i, l => l.TrimStart().StartsWith("BaseType == \""));
            // Blocks that also ask for a stack size, area level or the like mean something else than a price.
            bool plain = lines[(i + 1)..end].All(l => PlainLine().IsMatch(l));
            var (group, name) = (head.Groups[2].Value, head.Groups[3].Value);
            bool known = group == "uniques" ? UniqueTiers.Contains(name) : Ladder.Contains(name) || Cheap.Contains(name);
            if (list < 0 || !plain || !known || tiers.Any(t => t.Group == group && t.Name == name)) continue;
            tiers.Add(new Tier
            {
                Group = group, Name = name, Shown = head.Groups[1].Value == "Show", First = i, End = end, ListLine = list,
                Items = [.. Quoted().Matches(lines[list]).Select(m => m.Groups[1].Value)],
            });
        }
        return tiers;
    }

    private static void SortItems(Dictionary<string, Tier> tiers, Prices prices, double[] steps, List<Move> moves)
    {
        var ladder = Ladder.Where(tiers.ContainsKey).ToList();
        if (ladder.Count == 0) return;
        var cheap = Cheap.Where(tiers.ContainsKey).ToList();
        foreach (var (item, from) in Listed(tiers))
        {
            if (item == "Exalted Orb")
            {
                // The smallest drop worth picking up: always shown.
                Put(item, from, tiers[ladder.LastOrDefault(t => tiers[t].Shown) ?? ladder[^1]], 1, moves);
                continue;
            }
            if (!prices.Items.TryGetValue(item, out var price) || price[1] < FewTrades) continue;
            int step = Array.FindIndex(steps, s => price[0] >= s);
            if (step < 0)
            {
                if (cheap.Count > 0 && !cheap.Contains(from.Name)) Put(item, from, tiers[cheap[0] == "e" || !cheap.Contains("exhide") ? cheap[0] : "exhide"], price[0], moves);
                continue;
            }
            // Not every group has every tier; take the nearest, the quieter one when two are as near.
            var to = ladder.OrderBy(t => Math.Abs(Array.IndexOf(Ladder, t) - step)).ThenByDescending(t => Array.IndexOf(Ladder, t)).First();
            Put(item, from, tiers[to], price[0], moves);
        }
    }

    /// The filter only sees a unique's base, not which unique it is. So a base is judged by the worst unique it
    /// can be, and when only some are valuable it goes to the "might be good" tier with its calmer sound.
    private static void SortUniques(Dictionary<string, Tier> tiers, Prices prices, double top, double high, int uniquesFrom, List<Move> moves)
    {
        foreach (var (item, from) in Listed(tiers))
        {
            if (!prices.Uniques.TryGetValue(item, out var uniques)) continue;
            var sure = uniques.Where(u => u[2].GetInt32() >= FewListings).Select(u => u[1].GetDouble()).ToList();
            if (sure.Count == 0) continue;
            double worst = sure.Min(), best = sure.Max();
            bool tooCheap = uniques.Max(u => u[1].GetDouble()) < uniquesFrom;
            var to = tooCheap ? "hideable" : worst >= top ? "t1" : best >= top * 10 ? "multispecialhigh" : worst >= high ? "t2" : best >= high ? "multispecial"
                // Uniques nobody wants are still listed for an exalted.
                : best >= 1.5 || uniquesFrom > 0 ? "t3" : "hideable";
            // Boss drops keep their own look when they are not worth more than that.
            if (!tooCheap && from.Name == "t3boss" && to is ("t3" or "hideable")) continue;
            if (to == "multispecialhigh" && !tiers.ContainsKey(to)) to = "multispecial";
            if (tiers.TryGetValue(to, out var tier)) Put(item, from, tier, best, moves);
        }
    }

    private static List<(string Item, Tier From)> Listed(Dictionary<string, Tier> tiers) =>
        [.. tiers.Values.OrderBy(t => t.First).SelectMany(t => t.Items.Select(i => (i, t))).DistinctBy(p => p.i)];

    private static void Put(string item, Tier from, Tier to, double value, List<Move> moves)
    {
        if (from == to) return;
        from.Items.Remove(item);
        if (!to.Items.Contains(item)) to.Items.Add(item);
        from.Changed = to.Changed = true;
        moves.Add(new Move(item, from.Group, from.Name + (from.Shown ? "" : " (hidden)"), to.Name + (to.Shown ? "" : " (hidden)"), value));
    }

    [GeneratedRegex(@"^(Show|Hide)\b.*\$type->(\S+) \$tier->(\S+)")] private static partial Regex BlockHead();
    [GeneratedRegex(@"^#Show\b.*\$type->endgame->normalcraft->economy \$tier->(\S+)")] private static partial Regex BaseHead();
    [GeneratedRegex(@"^\s+(#|Class |BaseType == |Rarity Unique|Set|Play|Minimap|CustomAlertSound|DisableDropSound|EnableDropSound)")] private static partial Regex PlainLine();
    [GeneratedRegex("\"([^\"]+)\"")] private static partial Regex Quoted();
}
