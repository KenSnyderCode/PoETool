using System.Text.Json;
using System.Text.RegularExpressions;

namespace PoETool;

/// One way the game writes a modifier, with # for its numbers. Some words stand for a number of their own (Value).
record StatText(string Text, double? Value = null, bool Negate = false, string? Advanced = null, int Oils = 0)
{
    public bool Is(string text) => Text == text || Advanced == text;
}

/// A modifier as the trade site knows it: its ids there, by kind ("explicit", "implicit", "pseudo"...).
/// Better is 1 when a higher roll is better, -1 when a lower one is, 0 when neither.
record Stat(string Ref, int Better, StatText[] Matchers, Dictionary<string, string[]> Ids, bool Dp = false, bool Exact = false, bool Option = false, bool Inverted = false);

/// A roll and the lowest and highest it could have been.
record struct Roll(double Value, double Min, double Max)
{
    public static Roll operator +(Roll a, Roll b) => new(a.Value + b.Value, a.Min + b.Min, a.Max + b.Max);
    public static Roll operator *(Roll a, double by) => new(a.Value * by, a.Min * by, a.Max * by);
}

/// A line of an item that was recognised.
record StatLine(Stat Stat, StatText Text, Roll? Roll, bool Dp, bool Unscalable, string Line);

/// A unique a base can turn out to be. Fixed is null, or which of its modifiers it always has; the others differ from one to the next.
record UniqueKind(string Name, string? Icon = null, string[]? Fixed = null);

/// The names the trade site uses for modifiers, item bases and currencies. See tools/build_trade.py.
partial class TradeData
{
    private record Group(Stat[] Stats, string? Pick, JsonElement[]? Test);

    private readonly Dictionary<string, Group> byText = [], byRef = [];
    /// Each base and its category.
    public Dictionary<string, string> Bases { get; }
    /// Each currency's short name on the trade site, with its full name and its picture's address.
    public Dictionary<string, string[]> Currencies { get; }

    /// The uniques of each base.
    public Dictionary<string, UniqueKind[]> Uniques { get; }
    /// Each skill gem and its kind on the trade site, "activegem", "supportgem" or "metagem"; a few names are two kinds.
    public Dictionary<string, string> Gems { get; }
    /// What is traded by the stack, with its picture's address, if known, and the list poe.ninja has it on.
    public Dictionary<string, string?[]> Goods { get; }

    private record File(FileGroup[] Stats, Dictionary<string, string> Bases, Dictionary<string, string[]> Currencies, Dictionary<string, UniqueKind[]> Uniques, Dictionary<string, string> Gems, Dictionary<string, string?[]> Goods);
    private record FileGroup(Stat[] Stats, string? Pick, JsonElement[]? Test);

    private TradeData(File file)
    {
        Bases = file.Bases;
        Currencies = file.Currencies;
        Uniques = file.Uniques;
        Gems = file.Gems;
        Goods = file.Goods;
        foreach (var g in file.Stats)
        {
            var group = new Group(g.Stats, g.Pick, g.Test);
            foreach (var stat in g.Stats)
            {
                byRef.TryAdd(stat.Ref, group);
                foreach (var m in stat.Matchers)
                {
                    byText.TryAdd(m.Text, group);
                    if (m.Advanced is not null) byText.TryAdd(m.Advanced, group);
                }
            }
        }
    }

    public static TradeData Load(string path)
    {
        using var stream = System.IO.File.OpenRead(path);
        return new(JsonSerializer.Deserialize<File>(stream, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidDataException("data/trade.json is empty"));
    }

    public Stat Pseudo(string text) => byRef[text].Stats.First(s => s.Ref == text && s.Ids.ContainsKey("pseudo"));

    /// A modifier by its name, in the version for this kind of item. Null when it does not exist there.
    public Stat? ByRef(string text, string kind, string category) =>
        byRef.GetValueOrDefault(text) is { } group && Pick(group, "", kind, category, "", "") is { } stat && stat.Ids.ContainsKey(kind) ? stat : null;

    // A number, with its possible range behind it: "+32(25-34)".
    [GeneratedRegex(@"((?<!\d|\))[+-]?\d+(?:\.\d+)?)(?:\((.[^)-]*)(?:-([^)]+))?\))?")]
    private static partial Regex Number();

    private class Found
    {
        public string Text = "";
        public double Value;
        public double? Min, Max;
        public bool Decimal;
    }

    /// Recognises a modifier's text. Any number may be part of the fixed text ("for 4 seconds"), so all combinations are tried.
    public StatLine? Read(string line, string kind, string category, string rarity, string name)
    {
        const string Unscalable = " — Unscalable Value";
        var text = line;
        bool unscalable = text.EndsWith(Unscalable);
        if (unscalable) text = text[..^Unscalable.Length];

        var numbers = new List<Found>();
        var open = Number().Replace(text.Replace("()", "").Replace("(...)", ""), m =>
        {
            string low = m.Groups[2].Value, high = m.Groups[3].Success ? m.Groups[3].Value : low;
            var n = new Found { Text = m.Groups[1].Value, Value = Parse(m.Groups[1].Value) ?? 0, Min = Parse(low), Max = Parse(high) };
            n.Decimal = m.Value.Contains('.');
            numbers.Add(n);
            if (n.Min is not null && n.Max is not null) return "#";
            (n.Min, n.Max) = (null, null);
            return m.Groups[2].Success ? $"#({low}-{high})" : "#";
        });
        StatLine? known = null;
        foreach (var kept in Combinations(numbers.Count))
        {
            int at = -1;
            var tried = numbers.Count > 4 ? open : Hash().Replace(open, _ => kept.Contains(++at) && at < numbers.Count ? numbers[at].Text : "#");
            var used = numbers.Where((_, i) => !kept.Contains(i)).ToList();
            if (Match(tried, used, line, kind, category, rarity, name, unscalable) is { } found) return found;
            // The site may not know it as crafted, say, but as any other modifier.
            known ??= Match(tried, used, line, null, category, rarity, name, unscalable);
        }
        return Match(text, [], line, kind, category, rarity, name, unscalable) ?? known;
    }

    [GeneratedRegex("#")] private static partial Regex Hash();

    private static double? Parse(string text) => double.TryParse(text, System.Globalization.CultureInfo.InvariantCulture, out double n) ? n : null;

    /// Which of the numbers to leave as they are: more and more of them become placeholders.
    private static int[][] Combinations(int count) => count switch
    {
        0 => [[]],
        1 => [[0], []],
        2 => [[0, 1], [0], [1], []],
        3 => [[0, 1, 2], [1, 2], [0, 2], [0, 1], [2], [1], [0], []],
        4 => [[0, 1, 2, 3], [1, 2, 3], [0, 2, 3], [0, 1, 3], [0, 1, 2], [2, 3], [1, 3], [1, 2], [0, 3], [0, 2], [0, 1], [3], [2], [1], [0], []],
        _ => [],
    };

    private StatLine? Match(string text, List<Found> numbers, string line, string? kind, string category, string rarity, string name, bool unscalable)
    {
        if (!byText.TryGetValue(text, out var group)) return null;
        if ((Pick(group, text, kind ?? "explicit", category, rarity, name) ?? (kind is null ? group.Stats.FirstOrDefault(s => s.Matchers.Any(m => m.Is(text))) : null)) is not { } stat) return null;
        if (stat.Matchers.FirstOrDefault(m => m.Is(text)) is not { } matcher) return null;
        if (kind is not null && !stat.Ids.ContainsKey(kind) && !stat.Ref.StartsWith("Grants Skill")) return null;

        int sign = matcher.Negate ? -1 : 1;
        Roll? roll = null;
        if (numbers.Count > 0)
        {
            var rolls = numbers.Select(n =>
            {
                double value = sign * n.Value, a = sign * (n.Min ?? n.Value), b = sign * (n.Max ?? n.Value);
                return new Roll(value, Math.Min(value, Math.Min(a, b)), Math.Max(value, Math.Max(a, b)));
            }).ToList();
            // "Adds 5 to 9 Damage" counts as its average.
            roll = rolls.Count is 2 or 4 ? rolls.Aggregate((a, b) => a + b) * (1.0 / rolls.Count) : rolls[0];
        }
        else if (matcher.Value is { } fix && fix != 0) roll = new(fix, fix, fix);
        return new(stat, matcher, roll, stat.Dp || numbers.Any(n => n.Decimal), unscalable, line);
    }

    /// Several modifiers can share a text: on armour "increased Armour" is the item's own, on a ring it is everyone's.
    private static Stat? Pick(Group group, string text, string kind, string category, string rarity, string name)
    {
        if (group.Pick is null) return group.Stats[0];
        var options = group.Stats.Select((s, i) => (Stat: s, Test: group.Test?[i] ?? default)).Where(o => o.Stat.Ids.ContainsKey(kind)).ToList();
        if (options.Count == 1) return options[0].Stat;
        bool Any(JsonElement t) => t.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined;
        bool Says(JsonElement t, Func<string, bool> test) => t.ValueKind == JsonValueKind.String && test(t.GetString()!);
        Stat? First(params Func<JsonElement, bool>[] tests)
        {
            foreach (var test in tests)
                if (options.FindIndex(o => test(o.Test)) is >= 0 and var i) return options[i].Stat;
            return null;
        }
        switch (group.Pick)
        {
            case "select":
                return First(t => Says(t, c => IsIn(category, c)), t => Says(t, r => r == rarity), Any);
            case "with-ref":
                return First(t => Says(t, n => n == name), Any);
            case "only-type":
                return First(t => t.ValueKind == JsonValueKind.Object && t.TryGetProperty(kind, out var c) && Says(c, x => IsIn(category, x)), Any);
            case "filter":
                var fitting = options.Where(o => Says(o.Test, c => IsIn(category, c))).ToList();
                if (fitting.Count == 0) fitting = options.Where(o => Any(o.Test)).ToList();
                return fitting.Select(o => o.Stat).FirstOrDefault(s => s.Matchers.Any(m => m.Is(text)));
            case "trivial-merge":
                // Nobody can tell these apart, so the search accepts any of them.
                var same = options.Select(o => o.Stat).Where(s => text == "" || s.Matchers.Any(m => m.Is(text))).ToList();
                if (same.Count == 0) return null;
                var ids = same[0].Ids.ToDictionary(p => p.Key, p => p.Value);
                foreach (var (k, more) in same.Skip(1).SelectMany(s => s.Ids))
                    ids[k] = ids.TryGetValue(k, out var had) ? [.. had.Union(more.Take(1))] : [more[0]];
                return same[0] with { Ids = ids };
            default: return null;
        }
    }

    private static bool IsIn(string category, string expected) => expected switch
    {
        "WEAPON" => TradeItem.Weapons.Contains(category),
        "ARMOUR" => TradeItem.Armours.Contains(category),
        _ => expected == category,
    };
}
