using System.Globalization;
using System.Text.RegularExpressions;

namespace PoETool;

/// One modifier of an item, which can have several lines.
class ItemMod(string kind)
{
    /// "explicit", "implicit", "fractured", "desecrated", "crafted", "enchant", "rune" or "skill".
    public string Kind = kind;
    public string? Side;
    public int Tier;
    /// Percent added by a catalyst.
    public double Increase;
    public List<StatLine> Lines = [];

    private static readonly HashSet<string> Rolled = ["explicit", "fractured", "desecrated", "crafted"];
    public bool IsRolled => Rolled.Contains(Kind);
    public static bool GoTogether(string a, string b) => a == b || (Rolled.Contains(a) && Rolled.Contains(b));
}

/// Where a part of a total comes from.
record StatSource(ItemMod Mod, StatLine Line, Roll? Part);

/// Everything an item has of one modifier, added up.
record StatTotal(Stat Stat, string Kind, List<StatSource> Sources)
{
    /// Null when the modifier has no number.
    public Roll? Total => Sources.Count == 1 ? Sources[0].Part : Sources.Select(s => s.Part ?? new Roll(1, 1, 1)).Aggregate((a, b) => a + b);
    public bool Dp => Stat.Dp || Sources.Any(s => s.Line.Stat.Ref == Stat.Ref && s.Line.Dp);
}

/// An item as the game copies it, with the details of its modifiers.
partial class TradeItem
{
    public static readonly HashSet<string> Armours = ["Body Armour", "Boots", "Gloves", "Helmet", "Focus", "Buckler", "Shield", "Targe", "CrestShield"];
    public static readonly HashSet<string> Weapons = ["Staff", "Sceptre", "Wand", "One Hand Axe", "One Hand Mace", "One Hand Sword", "Claw", "Dagger", "Spear",
        "Flail", "Two Hand Axe", "Two Hand Mace", "Two Hand Sword", "Warstaff", "Talisman", "Bow", "Crossbow", "TrapTool"];
    private static readonly HashSet<string> TwoSockets = ["Body Armour", "Two Hand Axe", "Two Hand Mace", "Two Hand Sword", "Crossbow", "Bow", "Warstaff", "Staff", "Talisman", "TrapTool"];

    /// Listed with the crossbows, but nothing like one.
    public const string Cannon = "Trarthan Cannon";
    public const string GemKind = "Gem";
    /// What the trade data calls the category of wombgifts.
    private const string WombgiftKind = "BrequelFruit";
    /// And of the keys to the two trials of ascendancy, tablets and waystones.
    private const string TrialKeyKind = "MiscMapItem";
    public const string TabletKind = "TowerAugment", WaystoneKind = "Map";

    public string Rarity = "", Name = "", Base = "", Category = "";
    /// The base as the item has it, which the trade data may not know.
    public string WrittenBase = "";
    public int ItemLevel, AreaLevel, Quality, Sockets, UnidentifiedTier;
    public bool Unidentified, Corrupted, TwiceCorrupted, Mirrored, Sanctified;
    public double Armour, Evasion, EnergyShield, Ward, Block, Physical, Elemental, Crit, AttacksPerSecond, Reload, Spirit;
    public List<ItemMod> Mods = [];
    /// Such as "Armour", with its whole line.
    public Dictionary<string, string> Properties = [];
    /// What a waystone adds to its map, by our ids for it, such as "item.map_iir".
    public Dictionary<string, double> MapBonuses = [];
    /// The lines of its tooltip below the item level, by their parts.
    public List<List<string>> Shows = [];
    /// And its other lines, such as the flavour text.
    public List<string> Rest = [];
    /// Desecrated modifiers that still have to be revealed at the Well of Souls.
    public int UnrevealedPrefixes, UnrevealedSuffixes;
    /// Modifiers the trade data does not know.
    public List<string> Unknown = [];

    /// Which of a unique's modifiers it always has, when some differ from one to the next.
    public string[]? Fixed;

    public bool IsUnique => Rarity == "Unique";
    /// Has no modifiers; only which one it is and its item level count.
    public bool IsWombgift => Category == WombgiftKind;
    /// Only which one it is and its area level count; how many trials there are follows from that.
    public bool IsTrialKey => Category == TrialKeyKind;
    /// A skill or support gem: only which one it is, its level, quality and sockets count.
    public bool IsGem => Category == GemKind;
    /// For a gem whose name is two kinds of gems: which one it is, as the site calls it.
    public string? GemSort;
    public int GemLevel;
    /// The lines at the top of a gem's tooltip, below its name.
    public List<string> GemLines = [];
    public bool IsTablet => Category == TabletKind;
    public bool IsWaystone => Category == WaystoneKind;
    public bool IsModifiable => !Corrupted && !Mirrored && !Sanctified;
    public bool IsFractured => Mods.Any(m => m.Kind == "fractured");
    private static readonly Dictionary<string, int> UniqueSockets = new()
    {
        ["Atziri's Splendour"] = 6, ["Runeseeker's Call"] = 5, ["Greymake"] = 4, ["Morior Invictus"] = 4, ["The Bringer of Rain"] = 4, ["Serle's Grit"] = 3,
        ["Darkness Enthroned"] = 2, ["Mahuxotl's Machination"] = 2,
    };
    public int UsualSockets => IsUnique && UniqueSockets.TryGetValue(Name, out int own) ? own : TwoSockets.Contains(Category) ? 2 : Armours.Contains(Category) || Weapons.Contains(Category) ? 1 : 0;
    /// Above this, a higher item level makes no difference; 1 when it never does.
    public int BestLevel => Category switch { "Wand" or "Staff" => 81, "Jewel" or TrialKeyKind or TabletKind or WaystoneKind => 1, WombgiftKind => 100, _ => 82 };

    [GeneratedRegex("^\\{ (?<kind>[^\"—]+?)(?: \"[^\"]*\")?(?: \\(Tier: (?<tier>\\d+)\\))?(?: \\(Rank: \\d+\\))?(?: — (?<rest>.*))? \\}$")]
    private static partial Regex Heading();
    [GeneratedRegex(@"(\d+)% Increased$")] private static partial Regex Increased();
    [GeneratedRegex(@"^Unidentified(?:\s*\(Tier\s*(\d+)\))?$")] private static partial Regex NotIdentified();
    [GeneratedRegex(@"\[([^\]|]+)\|?([^\]]*)\]")] private static partial Regex Markup();

    /// What the site writes as "[Resistances|Fire Resistance]".
    public static string Plain(string text) => Markup().Replace(text, m => m.Groups[2].Length > 0 ? m.Groups[2].Value : m.Groups[1].Value);

    /// Throws a FormatException with a message for the player when it is no item to look up.
    public static TradeItem Parse(string copied, TradeData data)
    {
        var sections = new List<List<string>> { new() };
        foreach (var line in copied.Replace("\u200b", "").ReplaceLineEndings("\n").Trim().Split('\n'))
            if (line == "--------") sections.Add([]); else sections[^1].Add(line.TrimEnd());
        sections.RemoveAll(s => s.Count == 0);
        // The game leaves the class out on some gems.
        if (sections.Count == 0 || !sections[0][0].StartsWith("Item Class:") && sections[0][0] != "Rarity: Gem") throw new FormatException("That is not an item, or the game is not in English.");
        // "You cannot use this item. Its stats will be ignored" comes with a section break of its own.
        if (sections.Count > 1 && sections[0].Count == 3 && sections[0][2].StartsWith("You cannot use"))
        {
            sections[1].InsertRange(0, sections[0].Take(2));
            sections.RemoveAt(0);
        }

        var item = new TradeItem { Rarity = sections[0].FirstOrDefault(l => l.StartsWith("Rarity: "))?[8..] ?? "" };
        if (item.Rarity == "Gem") return ReadGem(sections, data);
        // Whatever rarity the game gives those.
        if (sections[0].Any(l => data.Bases.GetValueOrDefault(l) is WombgiftKind or TrialKeyKind)) item.Rarity = "Normal";
        if (item.Rarity is not ("Normal" or "Magic" or "Rare" or "Unique")) throw new FormatException("There is no price for this kind of item yet.");
        foreach (var section in sections)
        {
            if (NotIdentified().Match(section[0]) is { Success: true } hidden)
            {
                item.Unidentified = true;
                item.UnidentifiedTier = hidden.Groups[1].Success ? int.Parse(hidden.Groups[1].Value) : 0;
            }
            var state = section[0].Trim();
            if (state is "Corrupted" or "Twice Corrupted" or "Unmodifiable") (item.Corrupted, item.TwiceCorrupted) = (true, state == "Twice Corrupted");
            if (section.Count == 1 && state == "Mirrored") item.Mirrored = true;
            if (section.Count == 1 && state == "Sanctified") item.Sanctified = true;
        }

        item.Name = sections[0].Count > 2 ? sections[0][2] : "";
        item.Base = sections[0].Count > 3 ? sections[0][3] : item.Name;
        if (item.Rarity == "Normal" || item.Unidentified)
            foreach (var word in new[] { "Superior ", "Exceptional " })
                if (item.Base.StartsWith(word)) item.Base = item.Base[word.Length..];
        // A magic item's name is around its base: "Crackling Temple Maul of the Brute".
        item.WrittenBase = item.Base;
        if (!data.Bases.ContainsKey(item.Base)) item.Base = Phrases(item.Base).Where(data.Bases.ContainsKey).MaxBy(p => p.Length) ?? item.Base;
        if (!data.Bases.TryGetValue(item.Base, out var category) || (!item.IsUnique && UniquesOnly.Contains(category)))
            throw new FormatException("There is no price for this kind of item yet.");
        item.Category = category;
        if (item.IsUnique) item.Fixed = data.Uniques.GetValueOrDefault(item.Base)?.FirstOrDefault(u => u.Name == item.Name)?.Fixed;

        foreach (var section in sections.Skip(1))
        {
            item.ReadShown(section);
            if (section.Any(l => l.StartsWith('{') && l.EndsWith('}'))) item.ReadMods(section, data);
            else if (section.FirstOrDefault(l => l.EndsWith(" (enchant)") || l.EndsWith(" (rune)") || l.StartsWith("Grants Skill: ")) is { } line)
                item.ReadLines(new(line.EndsWith(" (enchant)") ? "enchant" : line.EndsWith(" (rune)") ? "rune" : "skill"), section, data);
            else foreach (var property in section) item.ReadProperty(property);
        }
        return item;
    }

    private static TradeItem ReadGem(List<List<string>> sections, TradeData data)
    {
        var name = sections[0][^1].Trim();
        // A new gem can be on sale before the trade data has it.
        var kinds = data.Gems.GetValueOrDefault(name, "");
        var item = new TradeItem { Rarity = "Gem", Category = GemKind, Name = name, Base = name, WrittenBase = name, Corrupted = sections.Any(s => s[0].Trim() is "Corrupted") };
        if (kinds.Contains(' ')) item.GemSort = kinds.Split(' ').FirstOrDefault(k => k == "supportgem" == sections[0][0].Contains("Support"));
        int needs = sections.FindLastIndex(s => s[0].StartsWith("Requires"));
        item.GemLines = sections.Skip(1).Take(Math.Max(1, needs)).SelectMany(s => s).ToList();
        // What it does, in a sentence or two.
        if (sections.Skip(Math.Max(1, needs) + 1).FirstOrDefault(s => !s[0].Contains(": ")) is { } does) item.Rest.AddRange(does);
        // The first of each is the gem's own; what is in its sockets can come after it.
        foreach (var line in sections.Skip(1).SelectMany(s => s).Reverse()) item.ReadProperty(line);
        return item;
    }

    [GeneratedRegex(@" \((augmented|unmet|rune|enchant|implicit|fractured|desecrated|crafted|lightning|fire|cold|chaos)\)")] private static partial Regex Notes();

    /// Keeps what the tooltip shows of this part of the text: no headings, no explanations in brackets.
    private void ReadShown(List<string> section)
    {
        bool mods = section.Any(l => l.StartsWith('{') || l.EndsWith(" (rune)") || l.EndsWith(" (enchant)"));
        if (!mods && !section[0].StartsWith("Requires: ") && !section[0].StartsWith("Quality") && !section.All(l => l.Contains(": ")))
        {
            Rest.AddRange(section);
            return;
        }
        if (section[0].StartsWith("Item Level: ") || section[0].StartsWith("Sockets: ")) return;
        var lines = new List<string>();
        bool reminder = false;
        foreach (var line in section)
        {
            if (line.TrimStart().StartsWith('(')) reminder = true;
            if (!reminder && line != "" && !line.StartsWith('{')) lines.Add(Notes().Replace(line, ""));
            if (line.TrimEnd().EndsWith(')')) reminder = false;
        }
        // The implicits, and what else has a heading, are parts of their own in the text already.
        if (lines.Count > 0) Shows.Add(lines);
    }

    private static readonly HashSet<string> UniquesOnly = ["Charm", "Flask", "Relic"];

    /// An unidentified unique when it turns out to be this one.
    public TradeItem As(UniqueKind unique)
    {
        var item = (TradeItem)MemberwiseClone();
        (item.Name, item.Fixed) = (unique.Name, unique.Fixed);
        return item;
    }

    private static IEnumerable<string> Phrases(string name)
    {
        var words = name.Split(' ');
        return from start in Enumerable.Range(0, words.Length) from count in Enumerable.Range(1, words.Length - start) select string.Join(' ', words, start, count);
    }

    /// An item from a search result, to compare with: only its modifiers count.
    public static TradeItem Listed(TradeItem like, IEnumerable<(string Kind, string Text)> mods, TradeData data)
    {
        var item = new TradeItem { Rarity = like.Rarity, Category = like.Category, Base = like.Base };
        foreach (var (kind, text) in mods) item.ReadLines(new(kind), [.. Plain(text).Split('\n').Select(l => l.TrimEnd())], data);
        return item;
    }

    private static readonly HashSet<string> Shown = ["Armour", "Evasion Rating", "Energy Shield", "Runic Ward", "Block chance", "Critical Hit Chance", "Attacks per Second", "Reload Time", "Spirit"];

    /// What the game and the site call a waystone's numbers, now or before, our id for each, and its name here.
    /// The site kept its old ids when two of them came to mean something else.
    private static readonly Dictionary<string, (string Id, string Name)> MapNumbers = new()
    {
        ["Waystone Drop Chance"] = ("item.map_bonus", "Waystone Drop Chance"), ["Item Rarity"] = ("item.map_iir", "Item Rarity"),
        ["Pack Size"] = ("item.map_packsize", "Pack Size"), ["Monster Pack Size"] = ("item.map_packsize", "Pack Size"),
        ["Monster Rarity"] = ("item.map_rare_monsters", "Monster Rarity"), ["Rare Monsters"] = ("item.map_rare_monsters", "Monster Rarity"),
        ["Monster Effectiveness"] = ("item.map_magic_monsters", "Monster Effectiveness"), ["Magic Monsters"] = ("item.map_magic_monsters", "Monster Effectiveness"),
        ["Revives Available"] = ("item.map_revives", "Revives Available"),
    };

    public void ReadProperty(string line)
    {
        int colon = line.IndexOf(": ");
        if (colon < 0) return;
        var value = line[(colon + 2)..];
        if (IsWaystone && MapNumbers.TryGetValue(line[..colon], out var number))
        {
            MapBonuses[number.Id] = First(value);
            Properties[number.Name] = line.Replace(" (augmented)", "");
            return;
        }
        if (IsGem)
        {
            switch (line[..colon])
            {
                case "Level": GemLevel = (int)First(value); break;
                case "Quality": Quality = (int)First(value); break;
                case "Sockets": Sockets = value.Split([' ', '-'], StringSplitOptions.RemoveEmptyEntries).Length; break;
            }
            return;
        }
        if (Shown.Contains(line[..colon])) Properties[line[..colon]] = line.Replace(" (augmented)", "");
        switch (line[..colon])
        {
            case "Area Level": AreaLevel = (int)First(value); break;
            case "Item Level": ItemLevel = (int)First(value); break;
            case "Quality" when Armours.Contains(Category) || Weapons.Contains(Category): Quality = (int)First(value); break;
            case "Sockets": Sockets = value.Count(c => c == 'S'); break;
            case "Armour": Armour = First(value); break;
            case "Evasion Rating": Evasion = First(value); break;
            case "Energy Shield": EnergyShield = First(value); break;
            case "Runic Ward": Ward = First(value); break;
            case "Block chance": Block = First(value); break;
            case "Physical Damage": Physical = Average(value); break;
            case "Elemental Damage" or "Fire Damage" or "Cold Damage" or "Lightning Damage": Elemental += value.Split(", ").Sum(Average); break;
            case "Critical Hit Chance": Crit = First(value); break;
            case "Attacks per Second": AttacksPerSecond = First(value); break;
            case "Reload Time": Reload = First(value); break;
            case "Spirit": Spirit = First(value); break;
        }
    }

    [GeneratedRegex(@"\d+(\.\d+)?")] private static partial Regex Numbers();
    private static double First(string text) => Numbers().Match(text.Replace(",", "")) is { Success: true } m ? double.Parse(m.Value, CultureInfo.InvariantCulture) : 0;
    private static double Average(string range) => Numbers().Matches(range.Replace(",", "")).Select(m => double.Parse(m.Value, CultureInfo.InvariantCulture)).DefaultIfEmpty().Average();

    private void ReadMods(List<string> section, TradeData data)
    {
        for (int i = 0; i < section.Count; i++)
        {
            if (Heading().Match(section[i]) is not { Success: true } heading) continue;
            var lines = section.Skip(i + 1).TakeWhile(l => !(l.StartsWith('{') && l.EndsWith('}'))).ToList();
            var mod = new ItemMod("explicit");
            foreach (var kind in new[] { "enchant", "implicit", "fractured", "crafted", "rune", "desecrated" })
                if (lines.Any(l => l.EndsWith($" ({kind})"))) { mod.Kind = kind; break; }
            var words = heading.Groups["kind"].Value;
            if (words.StartsWith("Fractured ")) mod.Kind = "fractured";
            else if (words.StartsWith("Desecrated ")) mod.Kind = "desecrated";
            else if (words.StartsWith("Crafted ")) mod.Kind = "crafted";
            if (words.EndsWith("Prefix Modifier")) mod.Side = "prefix";
            else if (words.EndsWith("Suffix Modifier")) mod.Side = "suffix";
            else if (words.EndsWith("Implicit Modifier")) mod.Kind = "implicit";
            else if (words.EndsWith("Enhancement")) mod.Kind = "enchant";
            mod.Tier = heading.Groups["tier"].Success ? int.Parse(heading.Groups["tier"].Value) : 0;
            if (Increased().Match(heading.Groups["rest"].Value) is { Success: true } more) mod.Increase = double.Parse(more.Groups[1].Value);
            ReadLines(mod, lines, data);
        }
    }

    private void ReadLines(ItemMod mod, IReadOnlyList<string> lines, TradeData data)
    {
        Mods.Add(mod);
        var ending = $" ({mod.Kind})";
        var texts = lines.Select(l => (l.EndsWith(ending) ? l[..^ending.Length] : l).Replace(" (fractured)", "").Replace(" (desecrated)", "").Replace(" (crafted)", "")).ToList();
        bool reminder = false;
        for (int start = 0; start < texts.Count; start++)
        {
            // The game explains some words in brackets, on lines of their own.
            if (texts[start].TrimStart().StartsWith('(')) reminder = true;
            if (reminder)
            {
                if (texts[start].TrimEnd().EndsWith(')')) reminder = false;
                continue;
            }
            if (texts[start] == "Desecrated Prefix") { UnrevealedPrefixes++; continue; }
            if (texts[start] == "Desecrated Suffix") { UnrevealedSuffixes++; continue; }
            // Some modifiers take more than one line.
            int end = start;
            StatLine? found = null;
            for (; end < texts.Count && found is null; end++)
                found = data.Read(string.Join("\n", texts.Skip(start).Take(end - start + 1)), mod.Kind, Category, Rarity, Base);
            if (found is null) { if (texts[start] != "") Unknown.Add(texts[start]); continue; }
            start = end - 1;
            if (found.Stat.Ref is "Grants Skill: Parry" or "Grants Skill: Raise Shield" or "Grants Skill: Spear Throw") continue;
            mod.Lines.Add(found);
        }
    }

    /// The item's modifiers, with the same ones added up.
    public List<StatTotal> Totals()
    {
        var totals = new List<StatTotal>();
        foreach (var mod in Mods)
            foreach (var line in mod.Lines)
            {
                bool Same(StatLine other) => other.Stat.Ref == line.Stat.Ref && (line.Stat.Ref is not ("Allocates #" or "Legacy of #") || other.Text.Text == line.Text.Text);
                if (totals.Any(t => ItemMod.GoTogether(t.Kind, mod.Kind) && t.Sources.Any(s => Same(s.Line)))) continue;
                var sources = Mods.Where(m => ItemMod.GoTogether(m.Kind, mod.Kind)).Select(m => (Mod: m, Line: m.Lines.FirstOrDefault(Same)))
                    .Where(x => x.Line is not null).Select(x => new StatSource(x.Mod, x.Line!, WithIncrease(x.Mod, x.Line!))).ToList();
                totals.Add(new(line.Stat, sources.Any(s => s.Mod.Kind == "fractured") ? "fractured" : mod.Kind, sources));
            }
        return totals;
    }

    private static Roll? WithIncrease(ItemMod mod, StatLine line)
    {
        if (mod.Increase == 0 || line.Roll is not { } roll || line.Unscalable) return line.Roll;
        double by = line.Dp ? 100 : 1;
        double More(double v) => Math.Truncate((v + v * mod.Increase / 100 + 2.220446049250313E-16) * by) / by;
        return new(More(roll.Value), More(roll.Min), More(roll.Max));
    }
}
