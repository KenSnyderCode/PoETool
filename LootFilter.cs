using System.Text.Json;
using System.Text.RegularExpressions;

namespace PoETool;

/// What drops are worth, in Exalted Orbs, and which normal bases are valuable from which item level, from data/prices.json (made by tools/build_prices.py).
record Prices(string League, DateTimeOffset Date, double Divine, Dictionary<string, double[]> Items, Dictionary<string, JsonElement[][]> Uniques,
    Dictionary<string, string[]>? Bases = null, Dictionary<string, Dictionary<string, double[]>>? Tablets = null)
{
    public static Prices Parse(string json) => JsonSerializer.Deserialize<Prices>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
        is { Items.Count: > 0, Uniques.Count: > 0 } prices ? prices : throw new JsonException("No prices in the file.");
}

record Move(string Item, string Group, string From, string To, double Value);

/// Re-sorts a FilterBlade (NeverSink) filter by today's prices. Only the item lists of its price tiers change:
/// an item moves to the tier that fits its price and takes on that tier's colours and sound, and a stack that is worth
/// more than one of it gets the tier for the whole stack.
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

    /// The new filter text and what moved. Drops worth `best` divines get the best look and sound. Uniques and lineage gems worth less than uniquesFrom exalted are hidden; 0 leaves that to the filter.
    /// Throws InvalidDataException when the filter has no price tiers.
    public static (string Text, List<Move> Moves) Build(string source, string sourceName, Prices prices, double best, int uniquesFrom = 0,
        Dictionary<string, string>? sounds = null, bool loudJackpots = false)
    {
        var lines = source.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        ShowBases(lines, prices.Bases ?? []);
        var looks = CurrencyLooks(lines);
        bool verisium = prices.Items.TryGetValue(Verisium, out var each) && each[1] >= FewTrades;
        UseUsualLooks(lines, looks, verisium);
        int length = lines.Count;
        var groups = ReadTiers(lines).GroupBy(t => t.Group).ToList();
        if (!groups.Any(g => g.Key == "currency"))
            throw new InvalidDataException("This filter has no price tiers to update. Pick one made with FilterBlade.");

        // Early in a league a divine is worth few exalted, so each step also has a floor in exalted.
        double divine = prices.Divine;
        double top = Math.Max(divine * best, 10);
        // The next two looks follow the best one. The last two steps decide what shows at all, so they stay.
        double[] steps = [top, Math.Max(top * 0.11, 5), Math.Max(top * 0.037, 3), 2, 1];

        var moves = new List<Move>();
        List<string> cheapGems = [];
        foreach (var group in groups)
        {
            var tiers = group.ToDictionary(t => t.Name);
            if (group.Key == Lineage) cheapGems = TakeCheapGems(group.ToList(), prices, !groups.Any(g => g.Key == "currency" && g.Any(t => t.Name == "e" && t.Shown)), uniquesFrom, moves);
            if (group.Key == "uniques") SortUniques(tiers, prices, top, uniquesFrom, moves);
            else SortItems(tiers, prices, steps, moves);
        }

        var loudest = TopBlock(lines, "currency");
        // Made from the blocks as they are now, before any of them is switched off for want of items.
        var stacks = groups.Where(g => g.Key != "uniques" && !g.Key.StartsWith("gems")).Select(g => ShowStacks(lines, [.. g], prices, steps, moves)).ToList();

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
        foreach (var (at, blocks) in stacks.OrderByDescending(s => s.At)) lines.InsertRange(at, blocks);
        HideGems(lines, cheapGems);
        SortTablets(lines, prices.Tablets ?? [], steps, moves);
        SortSplinters(lines, loudest, prices, steps, moves);
        if (verisium) SortVerisium(lines, looks, each![0], steps, moves);
        if (loudJackpots && loudest is not null) RaiseJackpots(lines, loudest);
        ChangeSounds(lines, sounds ?? []);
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
        bool fine = made.Any(l => l.StartsWith("Show")) && made.Where(l => !l.TrimStart().StartsWith('#')).All(l => SoundLine().IsMatch(l) ||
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
            // A Divine Orb is always among the best, also when its own price is a little under the rate used here.
            int step = item == "Divine Orb" ? 0 : Array.FindIndex(steps, s => price[0] >= s);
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

    private const string Lineage = "gems->lineage";

    /// NeverSink shows every lineage gem in every filter. The filters that hide currency worth less than an exalted hide
    /// those gems as well, and with a limit for uniques the gems worth less than that go too: they are sold one by one just
    /// the same. Few of them are traded, so with few trades it has to be among NeverSink's cheapest too.
    private static List<string> TakeCheapGems(List<Tier> tiers, Prices prices, bool strict, int from, List<Move> moves)
    {
        var cheap = new List<string>();
        if (!strict && from == 0) return cheap;
        var last = tiers.MaxBy(t => Array.IndexOf(Ladder, t.Name));
        foreach (var tier in tiers)
            foreach (var item in tier.Items.ToList())
            {
                if (!prices.Items.TryGetValue(item, out var price) || price[1] < (tier == last ? 1 : FewTrades)) continue;
                if (!(strict && price[0] <= 1) && price[0] >= from) continue;
                tier.Items.Remove(item);
                tier.Changed = true;
                cheap.Add(item);
                moves.Add(new Move(item, Lineage, tier.Name, "hidden", price[0]));
            }
        return cheap;
    }

    private static bool IsSound(string line) => line.TrimStart().StartsWith("PlayAlertSound ");

    /// The bases that can be a unique worth a lot.
    private const string Jackpots = "multispecialhigh";

    /// Shows those like the best drops, whatever unique it turns out to be: some players rather pick up ten cheap ones than miss it.
    private static void RaiseJackpots(List<string> lines, List<string> best)
    {
        int at = lines.FindIndex(l => l.StartsWith("Show") && l.Contains($"$type->uniques $tier->{Jackpots} "));
        if (at < 0) return;
        var block = lines.Skip(at + 1).TakeWhile(l => l.StartsWith('\t')).ToList();
        lines.RemoveRange(at + 1, block.Count);
        lines.InsertRange(at + 1, block.Where(l => !LookLine().IsMatch(l)).Concat(best.Where(l => LookLine().IsMatch(l))));
    }

    /// Every look gets the sound that was chosen for it. An item has the look its price and the strictness give it, so its sound
    /// changes with that.
    private static void ChangeSounds(List<string> lines, Dictionary<string, string> sounds)
    {
        if (sounds.Count == 0) return;
        for (int i = 0; i < lines.Count; i++)
        {
            if (!lines[i].StartsWith("Show")) continue;
            int end = i + 1;
            while (end < lines.Count && lines[end].StartsWith('\t')) end++;
            int at = lines.FindIndex(i, end - i, IsSound);
            if (at >= 0 && LookOf(lines.GetRange(i, end - i)) is { } look && sounds.TryGetValue(look.Id, out var file)) lines[at] = $"\tCustomAlertSound \"{file}\" 300";
        }
    }

    private static string? Value(List<string> block, string word) => block.Find(l => l.StartsWith($"\t{word} "))?[(word.Length + 2)..].Trim();

    private static Sounds.Look? LookOf(List<string> block)
    {
        // The fourth number is how much shines through.
        string Paint(string word) => string.Join(' ', (Value(block, word) ?? "").Split(' ').Take(3));
        var key = $"{Paint("SetTextColor")}|{Paint("SetBackgroundColor")}|{Value(block, "PlayEffect")}";
        return Array.Find(Sounds.Looks, l => l.Keys.Contains(key));
    }

    /// How a drop looks: the beam and the icon are as the filter has them.
    public record Sample(int Size, Color Text, Color Border, Color Back, string Beam, string Icon, List<string> Items, Dictionary<string, string> Kinds);

    /// The looks in a finished filter that have a sound, and what is shown with each.
    public static Dictionary<string, Sample> Samples(string filter)
    {
        var samples = new Dictionary<string, Sample>();
        var seen = new HashSet<string>();
        var lines = filter.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        for (int i = 0; i < lines.Count; i++)
        {
            if (!lines[i].StartsWith("Show") && !lines[i].StartsWith("Hide")) continue;
            var block = lines.Skip(i + 1).TakeWhile(l => l.StartsWith('\t')).ToList();
            var names = block.Find(l => l.StartsWith("\tBaseType == \"")) is { } list ? Quoted().Matches(list).Select(m => m.Groups[1].Value).ToList() : [];
            // Only what is shown so whatever else is true of it, and by the first block, as in the game.
            bool plain = block.All(l => l.StartsWith("\tClass ") || l.StartsWith("\tBaseType ") || LookLine().IsMatch(l));
            names = plain ? names.Where(seen.Add).ToList() : [];
            if (!lines[i].StartsWith("Show") || !block.Any(l => l.Contains("AlertSound ")) || LookOf(block) is not { } look) continue;
            if (!samples.TryGetValue(look.Id, out var sample))
            {
                Color Paint(string word, Color otherwise) => Value(block, word)?.Split(' ').Select(int.Parse).ToArray() is { Length: >= 3 } c ? Color.FromArgb(c.Length > 3 ? c[3] : 255, c[0], c[1], c[2]) : otherwise;
                samples[look.Id] = sample = new(int.Parse(Value(block, "SetFontSize") ?? "32"), Paint("SetTextColor", Color.White), Paint("SetBorderColor", Color.Transparent),
                    Paint("SetBackgroundColor", Color.Black), Value(block, "PlayEffect") ?? "", Value(block, "MinimapIcon") ?? "", [], []);
            }
            sample.Items.AddRange(names);
            string kind = Kind(lines[i]);
            foreach (var name in names) sample.Kinds.TryAdd(name, kind);
        }
        return samples;
    }

    public static readonly string[] KindOrder = ["Currency", "Omens", "Essences", "Catalysts", "Liquid emotions", "Runes, soul cores and idols", "Fragments", "Gems", "Other"];

    /// What sort of items a block is about, by the name the filter gives it.
    private static string Kind(string head) =>
        head.Contains("->omen ") ? "Omens" : head.Contains("->essence ") ? "Essences" : head.Contains("->catalysts ") ? "Catalysts" : head.Contains("->emotions ") ? "Liquid emotions"
        : head.Contains("$type->sockets") ? "Runes, soul cores and idols" : head.Contains("$type->gems") ? "Gems" : head.Contains("$type->fragments") ? "Fragments"
        : head.Contains("$type->currency ") ? "Currency" : "Other";

    private static void HideGems(List<string> lines, List<string> gems)
    {
        int at = lines.FindIndex(l => l.StartsWith("Show") && l.Contains($"$type->{Lineage} "));
        if (at < 0 || gems.Count == 0) return;
        lines.InsertRange(at, [$"Hide # $type->{Lineage} $tier->cheap", "\tClass == \"Skill Gems\" \"Support Gems\"",
            "\tBaseType == " + string.Join(" ", gems.Order(StringComparer.Ordinal).Select(g => $"\"{g}\"")), ""]);
    }

    /// The block for a group's most valuable drops, with the loudest sound, as if it was on. Null when the group has none.
    /// FilterBlade switches it off where it has nothing for it, as with catalysts and essences.
    private static List<string>? TopBlock(List<string> lines, string group)
    {
        int at = lines.FindIndex(l => AnyHead().Match(l) is { Success: true } head && head.Groups[1].Value == group);
        if (at < 0) return null;
        int end = at + 1;
        while (end < lines.Count && (lines[end].StartsWith('\t') || lines[end].StartsWith("#\t"))) end++;
        return [.. lines[at..end].Select(l => l.TrimStart('#'))];
    }

    /// How many have to be in a stack; few numbers, as each is a block of its own. Larger stacks don't drop.
    private static readonly int[] StackSizes = [2, 3, 4, 5, 6, 8, 10, 15, 20, 30, 50];

    /// The blocks for stacks of one group's items, best first, and where they go: before the group, as the game takes
    /// the first block that fits.
    private static (int At, List<string> Blocks) ShowStacks(List<string> lines, List<Tier> tiers, Prices prices, double[] steps, List<Move> moves)
    {
        var ladder = Ladder.Where(n => tiers.Any(t => t.Name == n)).ToList();
        var items = Listed(tiers.ToDictionary(t => t.Name));
        var blocks = new List<string>();
        var done = new Dictionary<string, int>();
        var looks = ladder.Select(n => tiers.First(t => t.Name == n)).Where(t => t.Shown).Select(t => (t.Name, Block: lines[t.First..t.End], Sizes: StackSizes)).ToList();
        // Without a tier for the best there is no list that a single one could be on, so that goes here as well.
        if (!ladder.Contains(Ladder[0]) && TopBlock(lines, tiers[0].Group) is { } top) looks.Insert(0, (Ladder[0], top, [1, .. StackSizes]));
        foreach (var (name, block, some) in looks)
        {
            int rank = Array.IndexOf(Ladder, name);
            var sizes = new SortedDictionary<int, List<string>>();
            foreach (var (item, from) in items.Where(i => !Ladder.Contains(i.From.Name) || Array.IndexOf(Ladder, i.From.Name) > rank))
            {
                if (!prices.Items.TryGetValue(item, out var price) || price[1] < FewTrades) continue;
                int size = some.FirstOrDefault(n => n * price[0] >= steps[rank]);
                // A better block has them already.
                if (size == 0 || (done.TryGetValue(item, out int had) && had <= size)) continue;
                done[item] = size;
                if (!sizes.TryGetValue(size, out var list)) sizes[size] = list = [];
                list.Add(item);
                moves.Add(new Move($"{size}+ {item}", from.Group, from.Name + (from.Shown ? "" : " (hidden)"), name, price[0] * size));
            }
            foreach (var (size, names) in sizes) blocks.AddRange(ForStack(block, size, names));
        }
        return (tiers.Min(t => t.First), blocks);
    }

    /// A copy of a block, for these items in stacks of at least this size.
    private static IEnumerable<string> ForStack(List<string> block, int size, IEnumerable<string> items)
    {
        yield return $"{block[0]} stack{size}";
        yield return $"\tStackSize >= {size}";
        yield return "\tBaseType == " + string.Join(" ", items.Order(StringComparer.Ordinal).Select(i => $"\"{i}\""));
        foreach (var line in block.Skip(1).Where(l => !l.TrimStart().StartsWith("StackSize ") && !l.TrimStart().StartsWith("BaseType "))) yield return line;
        yield return "";
    }

    private const string Fragments = "fragments->generic";

    /// A tablet's price depends on its rarity, which the lists of the filter don't look at, so tablets get blocks of their own
    /// before those. The filter can't tell good modifiers from bad ones, so even the cheapest are shown, without a sound.
    /// Without a price they stay where NeverSink has them.
    private static void SortTablets(List<string> lines, Dictionary<string, Dictionary<string, double[]>> tablets, double[] steps, List<Move> moves)
    {
        int at = lines.FindIndex(l => l.Contains($"$type->{Fragments} "));
        if (at < 0) return;
        var known = lines.SelectMany(l => Quoted().Matches(l)).Select(m => m.Groups[1].Value).ToHashSet();
        string[] looks = ["s", "a", "b", "c", "e"];
        var priced = tablets.Where(t => known.Contains(t.Key)).SelectMany(t => t.Value.Select(r => (Name: t.Key, Rarity: r.Key, Price: r.Value[0], Listed: r.Value[1])))
            .Where(t => t.Listed >= FewListings && t.Rarity is "Normal" or "Magic" or "Rare")
            .Select(t => (t.Name, t.Rarity, t.Price, Step: Array.FindIndex(steps, 0, 4, s => t.Price >= s) is var step && step < 0 ? 4 : step));
        var blocks = new List<string>();
        foreach (var some in priced.GroupBy(t => (t.Step, t.Rarity)).OrderBy(g => g.Key))
        {
            // Switched off where NeverSink has nothing for it.
            int from = lines.FindIndex(l => l.TrimStart('#').StartsWith("Show ") && l.Contains($"$type->{Fragments} $tier->{looks[some.Key.Step]} ") && !l.Contains(" stack"));
            if (from < 0) continue;
            blocks.Add($"Show # $type->{Fragments}->tablets $tier->{looks[some.Key.Step]} {some.Key.Rarity.ToLowerInvariant()}");
            blocks.Add($"\tRarity {some.Key.Rarity}");
            blocks.Add("\tBaseType == " + string.Join(" ", some.Select(t => t.Name).Order(StringComparer.Ordinal).Select(n => $"\"{n}\"")));
            blocks.AddRange(lines.Skip(from + 1).Select(l => l.TrimStart('#')).TakeWhile(l => l.StartsWith('\t')).Where(l => LookLine().IsMatch(l)));
            blocks.Add("");
            moves.AddRange(some.Select(t => new Move($"{t.Name}, {t.Rarity}", Fragments + "->tablets", "NeverSink's", looks[t.Step], t.Price)));
        }
        lines.InsertRange(at, blocks);
    }

    private const string Verisium = "Verisium";

    /// How the filter shows ordinary currency, by tier: the colours, sound, beam and icon.
    private static Dictionary<string, (bool Shown, List<string> Look)> CurrencyLooks(List<string> lines)
    {
        var looks = new Dictionary<string, (bool, List<string>)>();
        for (int i = 0; i < lines.Count; i++)
            if (BlockHead().Match(lines[i]) is { Success: true } head && head.Groups[2].Value == "currency")
                looks.TryAdd(head.Groups[3].Value, (head.Groups[1].Value == "Show", lines.Skip(i + 1).TakeWhile(l => l.StartsWith('\t')).Where(l => LookLine().IsMatch(l)).ToList()));
        return looks;
    }

    /// NeverSink shows the things of a new league in blue. Here they look and sound like any currency of the same worth.
    /// With `verisium`, stacks of it that are worth something get blocks of their own, so what is left is quiet.
    private static void UseUsualLooks(List<string> lines, Dictionary<string, (bool Shown, List<string> Look)> looks, bool verisium)
    {
        for (int i = 0; i < lines.Count; i++)
        {
            if (LeagueHead().Match(lines[i]) is not { Success: true } head) continue;
            var tier = verisium && head.Groups[1].Value == "verisium" ? "e" : head.Groups[2].Value;
            // A hidden tier has no sound to take over; the lowest never has.
            if (!looks.TryGetValue(tier, out var usual) || (!usual.Shown && tier != "e")) continue;
            int end = i + 1;
            while (end < lines.Count && lines[end].StartsWith('\t')) end++;
            var block = lines[(i + 1)..end].Where(l => !LookLine().IsMatch(l)).Concat(usual.Look).ToList();
            lines.RemoveRange(i + 1, end - i - 1);
            lines.InsertRange(i + 1, block);
        }
    }

    /// Verisium drops in stacks of any size, so its blocks go by what the whole stack is worth.
    private static void SortVerisium(List<string> lines, Dictionary<string, (bool Shown, List<string> Look)> looks, double price, double[] steps, List<Move> moves)
    {
        int at = lines.FindIndex(l => BlockHead().Match(l) is { Success: true } head && head.Groups[2].Value == "verisium");
        if (at < 0) return;
        var blocks = new List<string>();
        for (int rank = 0; rank < Ladder.Length; rank++)
        {
            if (!looks.TryGetValue(Ladder[rank], out var usual) || !usual.Shown) continue;
            int size = Math.Max(1, (int)Math.Ceiling(steps[rank] / price));
            // The largest number in NeverSink's own filters; nobody knows if the game takes a larger one, and no such stack drops.
            if (size > 5000) continue;
            blocks.AddRange(ForStack([$"Show # $type->verisium $tier->{Ladder[rank]}", .. usual.Look], size, [Verisium]));
            moves.Add(new Move($"{size}+ {Verisium}", "verisium", "by size", Ladder[rank], size * price));
        }
        lines.InsertRange(at, blocks);
    }

    /// Splinters have blocks by stack size already, with the same sizes for all of them whatever they are worth. Even the
    /// first is not the filter's best look, so stacks worth that get `best`.
    private static void SortSplinters(List<string> lines, List<string>? best, Prices prices, double[] steps, List<Move> moves)
    {
        for (int i = lines.Count - 1; i >= 0; i--)
        {
            var head = BlockHead().Match(lines[i]);
            // "t1" is the best; the last one, for any number, has no size.
            if (!head.Success || head.Groups[2].Value != "currency->splinter" || Array.IndexOf(["t1", "t2", "t3", "t4"], head.Groups[3].Value) is var step && step < 0) continue;
            int end = lines.FindIndex(i, string.IsNullOrWhiteSpace);
            var block = lines[i..end];
            if (block.Find(l => l.StartsWith("\tStackSize >= ")) is not { } old || block.Find(l => l.StartsWith("\tBaseType == \"")) is not { } list) continue;
            int usual = int.Parse(old.Split(' ')[^1]);
            var items = Quoted().Matches(list).Select(m => m.Groups[1].Value).ToList();
            bool Known(string item) => prices.Items.TryGetValue(item, out var price) && price[1] >= FewTrades;
            List<string> Sorted(List<string> look, string name, int rank, IEnumerable<string> some)
            {
                var sizes = some.GroupBy(item => Known(item) ? Math.Max(1, (int)Math.Ceiling(steps[rank] / prices.Items[item][0])) : usual).OrderBy(g => g.Key).ToList();
                foreach (var g in sizes) moves.AddRange(g.Where(Known).Select(item => new Move($"{g.Key}+ {item}", "currency->splinter", $"{usual}+", name, g.Key * prices.Items[item][0])));
                return [.. sizes.SelectMany(g => ForStack(look, g.Key, g))];
            }
            lines.RemoveRange(i, end - i + 1);
            lines.InsertRange(i, Sorted(block, head.Groups[3].Value, step + 1, items));
            if (step == 0 && best is not null) lines.InsertRange(i, Sorted(best, Ladder[0], 0, items.Where(Known)));
        }
    }

    /// The filter only sees a unique's base, not which unique it is. So a base is judged by the worst unique it
    /// can be, and when only some are valuable it goes to the "might be good" tier with its calmer sound.
    private static void SortUniques(Dictionary<string, Tier> tiers, Prices prices, double top, int uniquesFrom, List<Move> moves)
    {
        // The same in every filter: the strictest one hides uniques below `high`.
        double high = Math.Max(prices.Divine * 0.033, 5), jackpot = Math.Max(prices.Divine * 3, 100);
        foreach (var (item, from) in Listed(tiers))
        {
            if (!prices.Uniques.TryGetValue(item, out var uniques)) continue;
            var sure = uniques.Where(u => u[2].GetInt32() >= FewListings).Select(u => u[1].GetDouble()).ToList();
            if (sure.Count == 0) continue;
            double worst = sure.Min(), most = sure.Max();
            bool tooCheap = uniques.Max(u => u[1].GetDouble()) < uniquesFrom;
            var to = tooCheap ? "hideable" : worst >= top ? "t1" : most >= jackpot ? "multispecialhigh" : worst >= high ? "t2" : most >= high ? "multispecial"
                // Uniques nobody wants are still listed for an exalted.
                : most >= 1.5 || uniquesFrom > 0 ? "t3" : "hideable";
            // Boss drops keep their own look when they are not worth more than that.
            if (!tooCheap && from.Name == "t3boss" && to is ("t3" or "hideable")) continue;
            if (to == "multispecialhigh" && !tiers.ContainsKey(to)) to = "multispecial";
            if (tiers.TryGetValue(to, out var tier)) Put(item, from, tier, most, moves);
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
    [GeneratedRegex(@"^#?Show\b.*\$type->(\S+) \$tier->s !apex_stier$")] private static partial Regex AnyHead();
    [GeneratedRegex(@"^Show\b.*\$type->(\S+) \$tier->\S+ !xeno_([a-e])$")] private static partial Regex LeagueHead();
    [GeneratedRegex(@"^\t(Set|Play|Minimap|CustomAlertSound|DisableDropSound|EnableDropSound)")] private static partial Regex LookLine();
    [GeneratedRegex(@"^#Show\b.*\$type->endgame->normalcraft->economy \$tier->(\S+)")] private static partial Regex BaseHead();
    [GeneratedRegex(@"^\s+(#|Class |BaseType == |Rarity Unique|Set|Play|Minimap|CustomAlertSound|DisableDropSound|EnableDropSound)")] private static partial Regex PlainLine();
    /// The only line that is not NeverSink's.
    [GeneratedRegex("^\tCustomAlertSound \"PoETool sound [A-Za-z0-9 _-]+\\.mp3\" 300$")] private static partial Regex SoundLine();
    [GeneratedRegex("\"([^\"]+)\"")] private static partial Regex Quoted();
}
