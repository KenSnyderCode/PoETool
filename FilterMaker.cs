namespace PoETool;

/// Turns an item into filters, by the rules of Exiled Exchange 2 (MIT licence, see data/trade-LICENSE.txt):
/// limits start `range` percent below the item's own rolls.
class FilterMaker(TradeItem item, TradeData data, double range)
{
    private readonly List<TradeFilter> filters = [];
    private List<StatTotal> stats = item.Totals();

    // ---- The tab for the very base: each modifier as it is.

    public List<TradeFilter> Exact()
    {
        if (item.IsGem) return [];
        if (item.IsUnique) return stats.Where(s => s.Kind == "implicit" && s.Stat.Ids.ContainsKey(s.Kind)).Select(s => { var f = Make(s); f.On = true; return f; }).ToList();
        if (item.IsTablet) stats.RemoveAll(HasUses);
        var kinds = new HashSet<string> { "pseudo", "fractured", "desecrated", "crafted", "enchant", "skill" };
        if (!item.IsFractured) kinds.Add("implicit");
        if (item.Rarity is "Magic" or "Rare") kinds.Add("explicit");
        foreach (var stat in stats.Where(s => kinds.Contains(s.Kind) && s.Stat.Ids.ContainsKey(s.Kind)))
        {
            var f = Make(stat);
            filters.Add(f);
            // On a fractured item only the fractured modifier is there to stay.
            if (item.IsFractured && f.Kind == "explicit") continue;
            f.On = f.Kind switch
            {
                "explicit" => f.Sources.Any(s => s.Mod.Tier is 1 or 2),
                "desecrated" or "crafted" => false,
                _ => true,
            };
        }
        if (item.IsTablet || item.IsWaystone)
        {
            // Bought to be used, so everything on a tablet counts. Of a waystone it is mostly the numbers at the top.
            foreach (var f in filters) (f.On, f.Hidden) = (item.IsTablet, item.IsWaystone && f.Kind is not ("enchant" or "desecrated"));
            if (item.IsTablet) AddUses(); else AddMapNumbers();
        }
        if (item.IsTrialKey) foreach (var f in filters) f.On = false;
        AddEmpty(on: !item.IsTablet);
        AddNoCannon();
        AddRest(s => s);
        AddEither(mustBeFractured: true);
        AddUnrevealed();
        Split();
        return filters;
    }

    // ---- The tab for similar items: what counts on it, added up.

    public List<TradeFilter> Similar()
    {
        // Fractured, desecrated and crafted modifiers count as any other here, and are offered again as what they are, further down.
        stats = stats.Select(AsExplicit).ToList();
        // Of a unique everyone knows what it is, so its rolls say more than what they add up to.
        if (!item.IsUnique && TradeItem.Armours.Contains(item.Category)) AddDefences();
        if (!item.IsUnique && TradeItem.Weapons.Contains(item.Category)) AddWeapon();
        // On a unique with sockets the runes would count in the totals.
        if (!item.IsUnique || item.UsualSockets == 0) AddTotals();
        if (item.IsModifiable)
        {
            stats.RemoveAll(s => s.Kind is "fractured" or "desecrated" or "crafted");
            stats.AddRange(item.Totals().Where(s => s.Kind is "fractured" or "desecrated" or "crafted")
                .Select(s => s with { Sources = s.Sources.Where(x => x.Mod.Kind == s.Kind).ToList() }));
        }
        if (item.IsTablet)
        {
            stats.RemoveAll(HasUses);
            AddUses();
        }
        filters.AddRange(stats.Where(s => s.Stat.Ids.ContainsKey(s.Kind)).Select(s => Make(s)));
        // The runes in a unique say little about its price, except where it is about them.
        if (item.IsUnique && item.Name is not ("Morior Invictus" or "Darkness Enthroned"))
            foreach (var f in filters.Where(f => f.Kind == "rune"))
                (f.On, f.Hidden) = (false, f.Sources[0].Line.Stat.Ref != "Destroys all Augment Sockets on the item to create a Jewel Socket");

        AddEmpty(on: false);
        if (item.Category is "Amulet" or "Ring" && item.IsModifiable && filters.FirstOrDefault(f => f.Sources is [{ Line.Text.Oils: > 0 } , ..] && f.Kind == "enchant") is { } oiled
            && oiled.Sources[0].Line.Text.Oils == 1) (oiled.On, oiled.Hidden) = (false, true);
        foreach (var f in filters)
        {
            // A fractured one is why someone would look for it, so it stays in sight.
            if (f.Kind is "desecrated" or "crafted" && f.Sources[0].Line.Stat.Ids.ContainsKey("explicit")) f.Hidden = true;
            else if (f.Kind == "skill" && f.HasLimit) f.Hidden = !(f.On = f.Value >= 19);
        }
        if (item.IsUnique && filters.Count(f => !f.Hidden) <= 3) foreach (var f in filters.Where(f => !f.Hidden)) f.On = true;
        AddNoCannon();
        AddRest(AsExplicit);
        AddEither(mustBeFractured: false);
        AddUnrevealed();
        Split();
        AddSums();
        return filters;
    }

    private void AddEither(bool mustBeFractured)
    {
        foreach (var f in filters.Where(f => f.Kind == "fractured"))
            if (f.Sources[0].Line.Stat.Ids.GetValueOrDefault("explicit") is { } plain) (f.Either, f.MustBeFractured) = ([.. plain, .. f.Ids], mustBeFractured);
        // With its switch it stands for the plain one too, so that would be there twice.
        foreach (var f in filters.Where(f => f.Either is not null).ToList())
        {
            var lines = f.Sources.Select(s => s.Line).ToHashSet();
            filters.RemoveAll(o => o.Kind == "explicit" && lines.SetEquals(o.Sources.Select(s => s.Line)));
            AddHybrids(f);
        }
    }

    /// A hybrid modifier that has the same as a fractured one next to something else. Its half of the sum has no filter
    /// yet, which would leave a line without one and make the hybrid look like its other half only.
    private void AddHybrids(TradeFilter fractured)
    {
        var stat = fractured.Sources[0].Line.Stat;
        foreach (var mod in item.Mods.Where(m => m.IsRolled && m.Kind != "fractured" && m.Lines.Count > 1 && m.Lines.Any(l => l.Stat.Ref == stat.Ref)))
        {
            var kind = filters.Any(f => f.Kind == mod.Kind && f.Sources is [var s] && s.Mod == mod) ? mod.Kind : "explicit";
            var group = new List<TradeFilter>();
            foreach (var line in mod.Lines)
            {
                var own = filters.FirstOrDefault(f => f.Kind == kind && f.Sources is [var s] && ReferenceEquals(s.Line, line));
                if (own is null && line.Stat.Ref == stat.Ref && line.Stat.Ids.ContainsKey(kind))
                {
                    var source = item.Totals().SelectMany(t => t.Sources).First(s => ReferenceEquals(s.Line, line));
                    own = Make(new(line.Stat, kind, [source]));
                    (own.On, own.Hidden, own.Extra) = (false, true, true);
                    filters.Add(own);
                }
                if (own is not null) group.Add(own);
            }
            if (group.Count == mod.Lines.Count) foreach (var f in group) f.Together = group;
        }
    }

    /// The same on two modifiers is one sum to the trade site. Each is offered by itself all the same, and a hybrid as a
    /// whole; what is picked of them is added up again for the search.
    private void Split()
    {
        var split = new List<TradeFilter>();
        foreach (var f in filters.Where(f => f.Kind is not ("pseudo" or "property") && f.Sources.Count > 1 && f.HasLimit && f.Option is null).ToList())
        {
            if (!f.Sources.All(s => s.Mod.IsRolled && s.Mod.Kind != "fractured" && (f.Kind == "explicit" || s.Mod.Kind == f.Kind))) continue;
            var stat = f.Sources[0].Line.Stat;
            var parts = f.Sources.Select(s => Make(new(stat, f.Kind, [s]))).ToList();
            if (parts.Any(p => !p.HasLimit || p.Negated != f.Negated || p.Inverted != f.Inverted)) continue;
            foreach (var p in parts) (p.On, p.Hidden, p.Extra, p.Parts) = (f.On, f.Hidden, f.Extra, parts);
            int at = filters.IndexOf(f);
            filters.RemoveAt(at);
            filters.InsertRange(at, parts);
            split.AddRange(parts);
        }
        foreach (var mod in split.Select(p => p.Sources[0].Mod).Distinct().Where(m => m.Lines.Count > 1))
        {
            var group = mod.Lines.Select(l => filters.FirstOrDefault(f => f.Kind == "explicit" && f.Sources is [var s] && ReferenceEquals(s.Line, l))).OfType<TradeFilter>().ToList();
            if (group.Count == mod.Lines.Count && group.All(f => f.Together is null)) foreach (var f in group) f.Together = group;
        }
    }

    private static StatTotal AsExplicit(StatTotal s) =>
        s.Kind is "fractured" or "desecrated" or "crafted" && s.Stat.Ids.ContainsKey("explicit") ? s with { Kind = "explicit" } : s;

    /// Every modifier can be searched for by itself, also those that only count in a total or a property so far.
    private void AddRest(Func<StatTotal, StatTotal> asWhat)
    {
        foreach (var s in item.Totals().Select(asWhat).Where(s => s.Stat.Ids.ContainsKey(s.Kind)))
        {
            var lines = s.Sources.Select(x => x.Line).ToHashSet();
            if (filters.Any(f => f.Kind != "property" && (f.Ids.SequenceEqual(s.Stat.Ids[s.Kind]) || (!f.Hidden || f.Kind == "pseudo") && lines.SetEquals(f.Sources.Select(x => x.Line))))) continue;
            var f = Make(s);
            (f.On, f.Hidden, f.Extra) = (false, true, true);
            filters.Add(f);
        }
    }

    // ---- One filter.

    private TradeFilter Make(StatTotal total, bool on = false, double? percent = null)
    {
        var (stat, kind, sources) = total;
        var roll = total.Total;
        var text = Wording(stat, roll);
        var f = new TradeFilter { Ids = stat.Ids.GetValueOrDefault(kind, []), Text = text.Text, Kind = kind, On = on, Sources = sources };
        foreach (var s in sources) f.Counts[s.Line.Stat.Ref] = 1;
        if (stat.Option)
        {
            (f.Option, f.On) = (sources[0].Line.Text.Value, true);
            return f;
        }
        // What is the same on each of these uniques is only offered with the rest.
        bool same = item.IsUnique && kind is "implicit" or "explicit" or "pseudo" && !(kind == "implicit" && item.Category == "Jewel")
            && !(kind == "pseudo" && sources.Any(s => s.Mod.Kind == "enchant")) && (kind == "pseudo" || kind == "implicit" && !item.Base.StartsWith("Runemastered") || item.Fixed is null || item.Fixed.Contains(stat.Ref));
        if (roll is not { } r) { f.Hidden = same; return f; }

        double below = percent ?? range;
        if (item.Rarity == "Magic" && !item.IsModifiable || stat.Ref == "Has # Charm Slot") below = 0;
        else if ((item.IsUnique || item.Rarity == "Magic" && (item.Category == "Jewel" || item.IsTablet) || sources.Any(s => s.Mod.Tier == 1 && s.Mod.Kind == "fractured"))
            && (stat.Better == 1 && r.Value >= r.Max || stat.Better == -1 && r.Value <= r.Min)) below = 0;
        // Lower is better for the trade site's own reload time.
        Limit(f, r, stat.Better, below, stat.Exact ? Decimals.Two : total.Dp ? Decimals.Some : Decimals.None, stat.Inverted);
        if (text.Negate)
        {
            (f.Min, f.Max, f.Value) = (-f.Max, -f.Min, -f.Value);
            f.Inverted = !f.Inverted;
            f.Negated = true;
        }
        f.Text = Fill(text.Text, f.Value, f.Places);
        if (same && (r.Min == r.Max || stat.Better == 0)) (f.Min, f.Max, f.Hidden) = (null, null, true);
        return f;
    }

    private void Limit(TradeFilter f, Roll r, int better, double below, Decimals places, bool inverted = false)
    {
        double low, high;
        if (better == 0) low = high = r.Value;
        else if (places == Decimals.Two || item.IsUnique) // A share of what it could roll, as with critical hit chance.
            (low, high) = (Round(r.Value - (r.Max - r.Min) * below / 100, r.Value, places, Math.Floor), Round(r.Value + (r.Max - r.Min) * below / 100, r.Value, places, Math.Ceiling));
        else (low, high) = (Round(r.Value - Math.Abs(r.Value) * below / 100, r.Value, places, Math.Floor), Round(r.Value + Math.Abs(r.Value) * below / 100, r.Value, places, Math.Ceiling));
        low = Math.Max(low, Round(r.Min, r.Min, places, Math.Floor));
        high = Math.Min(high, Round(r.Max, r.Max, places, Math.Ceiling));
        f.Value = Math.Truncate(r.Value * Power(r.Value, places)) / Power(r.Value, places);
        f.Places = places;
        f.Inverted = inverted;
        if (better >= 0) f.Min = low;
        if (better <= 0) f.Max = high;
    }

    private static double Power(double value, Decimals places) =>
        places == Decimals.Two ? 100 : places == Decimals.None || Math.Abs(value) >= 10 ? 1 : Math.Abs(value) < 2.3 ? 100 : 10;

    private static double Round(double value, double of, Decimals places, Func<double, double> how) =>
        how((value + 2.220446049250313E-16) * Power(of, places)) / Power(of, places);

    private static StatText Wording(Stat stat, Roll? roll)
    {
        if (roll is not { } r) return stat.Matchers.FirstOrDefault(m => m.Value is null) ?? stat.Matchers[0];
        if (stat.Matchers.FirstOrDefault(m => m.Value == r.Value) is { } exactly) return exactly;
        bool negative = Math.Sign(r.Min) == Math.Sign(r.Max) && r.Value < 0;
        return stat.Matchers.FirstOrDefault(m => m.Value is null && m.Negate == negative) ?? stat.Matchers.FirstOrDefault(m => m.Value is null) ?? stat.Matchers[0];
    }

    public static string Fill(string text, double value, Decimals places)
    {
        var number = value.ToString(places == Decimals.None ? "0" : "0.##", System.Globalization.CultureInfo.InvariantCulture);
        // "+# total maximum Life", "# to maximum Life" and "#% to Fire Resistance" all read better with their plus.
        if (text.StartsWith("+#")) text = text[1..];
        bool plus = value > 0 && (text.StartsWith("# to") || text.StartsWith("#% to") || text.StartsWith("# total"));
        if (text.StartsWith("Adds # to #")) return text.Replace("# to #", number + " on average,").Replace("average, ", "average ");
        return (plus ? "+" : "") + text.Replace("#", number);
    }

    // ---- Totals.

    private record Total(string Name, (string Ref, double Times, bool Needed)[] Parts, bool On = false, string Group = "");

    private static readonly (string Ref, string Elements, bool Chaos)[] Resistances =
    [
        ("#% to All Resistances", "FCL", true), ("#% to all Elemental Resistances", "FCL", false), ("#% to Fire Resistance", "F", false), ("#% to Cold Resistance", "C", false),
        ("#% to Lightning Resistance", "L", false), ("#% to Fire and Lightning Resistances", "FL", false), ("#% to Fire and Cold Resistances", "FC", false),
        ("#% to Cold and Lightning Resistances", "CL", false), ("#% to Chaos Resistance", "", true), ("#% to Fire and Chaos Resistances", "F", true),
        ("#% to Cold and Chaos Resistances", "C", true), ("#% to Lightning and Chaos Resistances", "L", true),
    ];
    private static readonly (string Ref, string Which)[] Attributes =
    [
        ("# to all Attributes", "SDI"), ("# to Strength", "S"), ("# to Dexterity", "D"), ("# to Intelligence", "I"),
        ("# to Strength and Intelligence", "SI"), ("# to Strength and Dexterity", "SD"), ("# to Dexterity and Intelligence", "DI"),
    ];

    private static (string, double, bool)[] Resisting(Func<(string Ref, string Elements, bool Chaos), double> times) =>
        Resistances.Where(r => times(r) > 0).Select(r => (r.Ref, times(r), false)).ToArray();
    private static (string, double, bool)[] With(char attribute, double times = 1) => Attributes.Where(a => a.Which.Contains(attribute)).Select(a => (a.Ref, times, false)).ToArray();

    private static readonly Total[] AllTotals =
    [
        new("#% total to all Elemental Resistances", Resisting(r => r.Elements.Length > 0 ? 1 : 0), Group: "all res"),
        new("#% total Elemental Resistance", Resisting(r => r.Elements.Length), On: true),
        new("#% total to Fire Resistance", Resisting(r => r.Elements.Contains('F') ? 1 : 0), Group: "res"),
        new("#% total to Cold Resistance", Resisting(r => r.Elements.Contains('C') ? 1 : 0), Group: "res"),
        new("#% total to Lightning Resistance", Resisting(r => r.Elements.Contains('L') ? 1 : 0), Group: "res"),
        new("#% total to Chaos Resistance", Resisting(r => r.Chaos ? 1 : 0)),
        new("+# total to all Attributes", [("# to all Attributes", 1, false)], Group: "all attributes"),
        new("+# total to Strength", With('S'), Group: "attribute"),
        new("+# total to Dexterity", With('D'), Group: "attribute"),
        new("+# total to Intelligence", With('I'), Group: "attribute"),
        // Each point of strength is 2 life, and each of intelligence 2 mana.
        new("+# total maximum Life", [("# to maximum Life", 1, true), .. With('S', 2)], On: true),
        new("+# total maximum Mana", [("# to maximum Mana", 1, true), .. With('I', 2)]),
        new("#% total increased maximum Energy Shield", [("#% increased maximum Energy Shield", 1, false)]),
        new("+# total maximum Energy Shield", [("# to maximum Energy Shield", 1, false)]),
        new("#% increased Movement Speed", [("#% increased Movement Speed", 1, false)]),
    ];

    private void AddTotals()
    {
        var groups = new Dictionary<string, List<TradeFilter>>();
        List<TradeFilter> In(string group) => groups.GetValueOrDefault(group, []);
        foreach (var total in AllTotals)
        {
            var sources = stats.SelectMany(s => s.Sources).Select(s => (Source: s, Part: total.Parts.FirstOrDefault(p => p.Ref == s.Line.Stat.Ref)))
                .Where(x => x.Part.Ref is not null).Select(x => x.Source with { Part = (x.Source.Part ?? default) * x.Part.Times }).ToList();
            if (sources.Count == 0 || total.Parts.Any(p => p.Needed && !sources.Any(s => s.Line.Stat.Ref == p.Ref))) continue;
            var f = Make(new(data.Pseudo(total.Name), "pseudo", sources), total.On);
            f.Counts = total.Parts.ToDictionary(p => p.Ref, p => p.Times);
            // Else nobody knows where the number comes from.
            if (total.Parts.Any(p => p.Needed) && sources.Any(x => !total.Parts.First(p => p.Ref == x.Line.Stat.Ref).Needed)) f.With = total.Name.EndsWith("Life") ? ", with Strength" : ", with Intelligence";
            if (total.Name == "#% total to Chaos Resistance") f.Hidden |= !(f.On = !(sources is [{ Mod.Kind: "rune" }]));
            if (total.Name == "#% increased Movement Speed") f.On = sources is not [{ Mod.Kind: "implicit" }];
            filters.Add(f);
            if (total.Group != "") groups[total.Group] = [.. In(total.Group), f];
        }
        stats.RemoveAll(s => AllTotals.Any(t => t.Parts.Any(p => p.Ref == s.Stat.Ref)));

        // Of the single resistances only the highest is offered, if it stands out.
        var single = In("res").OrderByDescending(f => f.Value).ToList();
        if (single.Count > 0)
        {
            var best = single.Count > 1 && single[0].Value == single[1].Value ? null : single[0];
            if (best is not null) best.Hidden = true;
            filters.RemoveAll(f => single.Contains(f) && f != best);
        }
        var three = In("attribute").OrderByDescending(f => f.Value).ToList();
        if (three.Count == 3)
        {
            var toAll = In("all attributes");
            if (toAll.Count > 0 && three.All(f => f.Value == three[0].Value)) filters.RemoveAll(three.Contains);
            else
            {
                filters.RemoveAll(toAll.Contains);
                if (three[2].Value / three[0].Value < 0.3) three[2].Hidden = three[1].Hidden = three[1].Value == three[2].Value;
                if (three[2].Value / three[0].Value < 0.3) three[2].Hidden = true;
            }
        }
        // What it gives to each of the three elements: the lowest of them.
        if (In("all res") is [var every])
        {
            every.Hidden = true;
            var each = "FCL".Select(e => every.Sources.Select(s => (s.Part, Resistances.First(r => r.Ref == s.Line.Stat.Ref).Elements)).Where(x => x.Elements.Contains(e))
                .Aggregate(default(Roll), (sum, x) => sum + (x.Part ?? default))).ToList();
            // The first of equals, in the order fire, cold, lightning.
            var least = each.MinBy(r => r.Value);
            if (least.Value == 0) filters.Remove(every);
            else
            {
                Limit(every, least, 1, range, Decimals.None);
                every.EachOf = "FCL".Select(e => Resistances.Where(r => r.Elements.Contains(e)).ToDictionary(r => r.Ref, _ => 1.0)).ToArray();
                every.Text = Fill("#% total to all Elemental Resistances", every.Value, Decimals.None);
            }
        }
    }

    /// Totals over what most players would take instead just as well: see FilterSums.
    private void AddSums()
    {
        if (item.IsUnique) return;
        var all = item.Totals().SelectMany(t => t.Sources).ToList();
        var sums = new List<TradeFilter>();
        void Add(FilterSums.Sum sum)
        {
            if (sum.NotOnWeapons && TradeItem.Weapons.Contains(item.Category)) return;
            var has = all.Where(s => s.Part is not null && sum.Parts.Any(p => p.Ref == s.Line.Stat.Ref)).ToList();
            if (sum.All ? !sum.Of.All(r => has.Any(s => s.Line.Stat.Ref == r)) : !has.Any(s => sum.Of.Contains(s.Line.Stat.Ref))) return;
            var times = sum.Parts.ToDictionary(p => p.Ref, p => p.Times);
            var total = has.Select(s => s.Part!.Value * times[s.Line.Stat.Ref]).Aggregate((a, b) => a + b);
            if (total.Value <= 0) return;
            var f = new TradeFilter { Ids = [], Text = "", Kind = "pseudo", Sources = has, Counts = times, Extra = true, Below = true, Hidden = !sum.Alike && has.Count == 1 };
            if (sum.Site is { } site) f.Ids = data.Pseudo(site).Ids["pseudo"];
            else
            {
                // To the site an explicit modifier can be a fractured, crafted or desecrated one too; asked for as well, those would count twice.
                // Implicits are apart, and the rest only matters when this item has it that way.
                f.Sum = [];
                foreach (var (name, count) in sum.Parts)
                {
                    var kinds = new[] { "explicit", "implicit" }.Concat(has.Where(s => s.Line.Stat.Ref == name && s.Mod.Kind is "rune" or "enchant").Select(s => s.Mod.Kind)).Distinct();
                    foreach (var kind in kinds)
                        foreach (var id in data.ByRef(name, kind, item.Category)?.Ids[kind] ?? [])
                        {
                            f.Sum[id] = count;
                            if (kind == "implicit" && !has.Any(s => s.Line.Stat.Ref == name && s.Mod.Kind == kind)) f.Spare.Add(id);
                        }
                }
                if (f.Sum.Count < 2) return;
                f.Ids = [.. f.Sum.Keys];
            }
            Limit(f, total, 1, range, Decimals.None);
            f.Text = sum.Text.Replace("#", f.Value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));
            sums.Add(f);
        }
        Add(new("+# total to Attributes, any", [.. Attributes.Select(a => (a.Ref, (double)a.Which.Length))], [.. Attributes.Select(a => a.Ref)], Alike: true) { Site = "+# total to Attributes" });
        // With chaos resistance; without it, it would be the total of the elements again.
        if (all.Any(s => Resistances.Any(r => r.Ref == s.Line.Stat.Ref && r.Elements != "")))
            Add(new("+#% total Resistance, with Chaos", [.. Resistances.Select(r => (r.Ref, r.Elements.Length + (r.Chaos ? 1.0 : 0)))], [.. Resistances.Where(r => r.Chaos).Select(r => r.Ref)], Alike: true) { Site = "#% total Resistance" });
        foreach (var sum in FilterSums.Ours) Add(sum);

        // With the other totals, before what is only there on request.
        int at = filters.FindLastIndex(f => f.Kind == "pseudo" && !f.Hidden) + 1;
        filters.InsertRange(at, sums);
    }

    // ---- Armour and weapons: as they would be with 20% quality.

    private static readonly string[] FireColdLightning = ["Adds # to # Lightning Damage", "Adds # to # Cold Damage", "Adds # to # Fire Damage"];

    private (Roll Flat, Roll Percent, List<StatSource> Sources) Local(string[] flat, string[] percent)
    {
        Roll a = default, b = default;
        var sources = new List<StatSource>();
        foreach (var s in item.Totals())
        {
            bool isFlat = flat.Contains(s.Stat.Ref);
            if (!isFlat && !percent.Contains(s.Stat.Ref)) continue;
            if (isFlat) a += s.Total ?? default; else b += s.Total ?? default;
            sources.AddRange(s.Sources);
        }
        return (a, b, sources);
    }

    /// What a property could have been. With quality, what it would be at 20%, unless that can't be changed any more.
    private (Roll Roll, List<StatSource> Sources) Property(double total, string[] flat, string[] percent, bool quality = false, bool inverted = false)
    {
        var (add, more, sources) = Local(flat, percent);
        double now = quality ? item.Quality : 0, then = !quality ? 0 : item.IsModifiable ? Math.Max(20, now) : now;
        double Up(double v, double pct, double q) => v * (1 + pct / 100) * (1 + q / 100);
        double Down(double v, double pct, double q) => v / (1 + q / 100) / (1 + pct / 100);
        double start = (inverted ? Up(total, more.Value, now) : Down(total, more.Value, now)) - add.Value;
        double At(double f, double p) => inverted ? Down(start + f, p, then) : Up(start + f, p, then);
        return (new(At(add.Value, more.Value), At(add.Min, more.Min), At(add.Max, more.Max)), sources);
    }

    private void AddProperty(string id, string text, (Roll Roll, List<StatSource> Sources) of, bool on, bool hidden = false, Decimals places = Decimals.None, int better = 1)
    {
        var f = new TradeFilter { Ids = [id], Text = text, Kind = "property", On = on, Hidden = hidden, Sources = of.Sources };
        Limit(f, of.Roll, better, item.Rarity == "Magic" && !item.IsModifiable ? 0 : range, places);
        f.Text = Fill(text, f.Value, places);
        filters.Add(f);
    }

    private void AddDefences()
    {
        string[] armour = ["#% increased Armour", "#% increased Armour and Energy Shield", "#% increased Armour and Evasion", "#% increased Armour, Evasion and Energy Shield"],
            evasion = ["#% increased Evasion Rating", "#% increased Armour and Evasion", "#% increased Evasion and Energy Shield", "#% increased Armour, Evasion and Energy Shield"],
            shield = ["#% increased Energy Shield", "#% increased Armour and Energy Shield", "#% increased Evasion and Energy Shield", "#% increased Armour, Evasion and Energy Shield"];
        if (item.Armour > 0) AddProperty("item.armour", "Armour #", Property(item.Armour, ["# to Armour"], armour, true), true);
        if (item.Evasion > 0) AddProperty("item.evasion", "Evasion Rating #", Property(item.Evasion, ["# to Evasion Rating"], evasion, true), true);
        if (item.EnergyShield > 0) AddProperty("item.shield", "Energy Shield #", Property(item.EnergyShield, ["# to maximum Energy Shield"], shield, true), true);
        if (item.Block > 0) AddProperty("item.block", "Block chance #%", Property(item.Block, [], ["#% increased Block chance"]), false);
        if (item.Ward > 0) AddProperty("item.ward", "Runic Ward #", Property(item.Ward, ["# to maximum Runic Ward"], ["#% increased Runic Ward"]), false);
        if (item.Armour + item.Evasion + item.EnergyShield + item.Block + item.Ward > 0)
            Used([.. armour, .. evasion, .. shield, "# to Armour", "# to Evasion Rating", "# to maximum Energy Shield", "# to maximum Runic Ward", "#% increased Runic Ward", "#% increased Block chance"]);
    }

    private void AddWeapon()
    {
        var speed = Property(item.AttacksPerSecond, [], ["#% increased Attack Speed"]);
        var physical = Property(item.Physical, ["Adds # to # Physical Damage"], ["#% increased Physical Damage"], true);
        var elemental = Property(item.Elemental, FireColdLightning, []);
        static Roll Per(Roll a, Roll b) => new(a.Value * b.Value, a.Min * b.Min, a.Max * b.Max);
        Roll pdps = Per(physical.Roll, speed.Roll), edps = Per(elemental.Roll, speed.Roll), dps = pdps + edps;
        if (item.Elemental > 0)
        {
            AddProperty("item.dps", "Total DPS #", (dps, [.. elemental.Sources, .. physical.Sources]), true);
            bool small = edps.Value / dps.Value < 0.15;
            AddProperty("item.edps", "Elemental DPS #", (edps, elemental.Sources), !small, small);
        }
        if (item.Physical > 0)
        {
            bool small = pdps.Value / dps.Value < 0.67;
            AddProperty("item.pdps", "Physical DPS #", (pdps, physical.Sources), !small && item.Category is not ("Sceptre" or "Wand" or "Staff" or "Claw" or "Dagger" or "Talisman"), small);
        }
        if (item.AttacksPerSecond > 0) AddProperty("item.aps", "Attacks per Second #", speed, false, places: Decimals.Some);
        if (item.Crit > 0) AddProperty("item.crit", "Critical Hit Chance #%", Property(item.Crit, ["#% to Critical Hit Chance"], ["#% increased Critical Hit Chance"]), false, places: Decimals.Two);
        if (item.Reload > 0) AddProperty("item.reload", "Reload Time #", Property(item.Reload, [], ["#% increased Attack Speed"], inverted: true), false, places: Decimals.Some, better: -1);
        if (item.Spirit > 0) AddProperty("item.spirit", "Spirit #", Property(item.Spirit, [], ["#% increased Spirit"]), true);
        if (item.AttacksPerSecond + item.Crit + item.Elemental + item.Physical + item.Spirit > 0)
            Used([.. FireColdLightning, "Adds # to # Physical Damage", "#% increased Physical Damage", "#% increased Attack Speed", "#% to Critical Hit Chance", "#% increased Spirit"]);
    }

    /// These are in a property already.
    private void Used(HashSet<string> refs) => stats.RemoveAll(s => refs.Contains(s.Stat.Ref));

    // ---- Tablets and waystones.

    /// "Adds Irradiated to a Map, 10 uses remaining" is one modifier.
    private static bool HasUses(StatTotal s) => s.Kind == "implicit" && s.Stat.Ref.EndsWith("use remaining");

    /// How often a tablet can still be used. What it adds follows from which tablet it is.
    private void AddUses()
    {
        if (item.Totals().FirstOrDefault(HasUses) is not { Total: { } uses } total) return;
        filters.Add(new()
        {
            Ids = data.Pseudo("# uses remaining").Ids["pseudo"], Text = $"{uses.Value} {(uses.Value == 1 ? "use" : "uses")} remaining", Kind = "pseudo", On = true,
            Value = uses.Value, Min = uses.Value, Sources = total.Sources, Counts = new() { [total.Stat.Ref] = 1 },
        });
    }

    private void AddMapNumbers()
    {
        foreach (var (id, text) in new[] { ("item.map_bonus", "Waystone Drop Chance #%"), ("item.map_iir", "Item Rarity #%"), ("item.map_packsize", "Pack Size #%"),
            ("item.map_rare_monsters", "Monster Rarity #%"), ("item.map_magic_monsters", "Monster Effectiveness #%"), ("item.map_revives", "Revives Available #") })
            if (item.MapBonuses.GetValueOrDefault(id) is > 0 and var value) AddProperty(id, text, (new(value, 0, value), []), false, hidden: id == "item.map_revives");
        // Six is usual; eight are wanted for themselves.
        int count = item.Mods.Count(m => m.IsRolled);
        if (count >= 8) filters.Add(new() { Ids = data.Pseudo("# Modifiers").Ids["pseudo"], Text = $"{count} modifiers", Kind = "count", On = true, Value = count, Min = count });
    }

    // ---- Room for more modifiers.

    private void AddEmpty(bool on)
    {
        if (!item.IsModifiable || item.IsWaystone || item.IsTrialKey || item.Rarity is not ("Magic" or "Rare")) return;
        var rolled = item.Mods.Where(m => m.IsRolled).ToList();
        int each = item.Rarity == "Magic" ? 1 : item.Category == "Jewel" || item.IsTablet ? 2 : 3;
        int Allowed(string side) => Math.Max(0, each + (int)filters.Where(f => f.Sources.Any(s => s.Line.Stat.Ref == $"# {side} Modifier allowed")).Sum(f => f.Negated ? -f.Value : f.Value));
        int before = Allowed("Prefix"), after = Allowed("Suffix"), prefixes = rolled.Count(m => m.Side == "prefix"), suffixes = rolled.Count(m => m.Side == "suffix");
        if (prefixes + suffixes == 0 || prefixes + suffixes == before + after) return;
        var (which, count) = suffixes == after ? ("Prefix ", before - prefixes) : prefixes == before ? ("Suffix ", after - suffixes) : ("", before + after - prefixes - suffixes);
        filters.Add(new()
        {
            Ids = data.Pseudo($"# Empty {which}Modifiers").Ids["pseudo"], Text = $"{count} empty {which.ToLowerInvariant().Trim()} {(count == 1 ? "modifier" : "modifiers")}".Replace("  ", " "),
            Kind = "empty", On = on, Hidden = !on, Value = count, Min = count,
        });
    }

    /// How many desecrated modifiers are still to be revealed. A unique with some is another thing than one without; on
    /// others it is there to pick. With both sides, each can be picked too.
    private void AddUnrevealed()
    {
        int before = item.UnrevealedPrefixes, after = item.UnrevealedSuffixes;
        if (before > 0 && after > 0) Add("", before + after, item.IsUnique, false);
        if (before > 0) Add("Prefix ", before, item.IsUnique && after == 0, after > 0);
        if (after > 0) Add("Suffix ", after, item.IsUnique && before == 0, before > 0);

        void Add(string side, int count, bool on, bool hidden) => filters.Add(new()
        {
            Ids = data.Pseudo($"# Unrevealed {side}Modifiers").Ids["pseudo"], Text = $"{count} unrevealed {side.ToLowerInvariant()}{(count == 1 ? "modifier" : "modifiers")}",
            Kind = "unrevealed", On = on, Hidden = hidden, Value = count, Min = count,
        });
    }

    /// Cannons are listed with the crossbows but are something else.
    private void AddNoCannon()
    {
        if (item.Category != "Crossbow" || item.Base == TradeItem.Cannon || data.ByRef("Cannot load or fire Ammunition", "implicit", item.Category) is not { } stat) return;
        filters.Add(new() { Ids = stat.Ids["implicit"], Text = "Not a cannon", Kind = "not", On = true, Hidden = true, Not = true });
    }
}
