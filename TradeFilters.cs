using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace PoETool;

/// One thing a search can ask for, with its limits.
partial class TradeFilter
{
    /// The trade site's ids for it; any one of them will do. Or one of our own, "item.dps", for what is no modifier.
    public required string[] Ids;
    public required string Text;
    /// What else is counted in it, to show after its text.
    public string With = "";
    public string Shown => Text + With;
    public string Kind = "";
    /// Of a fractured modifier: the ids for having it at all, fractured or not. The site keeps the two apart.
    public string[]? Either;
    /// Whether it has to be fractured on the others as well. To craft on it does, to use it hardly matters.
    public bool MustBeFractured;
    public bool On, Hidden, Not;
    /// The filters for the lines of one modifier that are switched together, this one included.
    public List<TradeFilter>? Together;
    /// The filters for the same thing on several modifiers, this one included. The site only knows what they add up to.
    public List<TradeFilter>? Parts;
    /// What the item has of it in all.
    public double Whole => Parts?.Sum(p => p.Value) ?? Value;
    /// A modifier Exiled Exchange 2 only offers as part of a total or a property.
    public bool Extra;
    public double Value;
    public double? Min, Max;
    /// Whole numbers, or up to two places for small ones.
    public Decimals Places;
    /// The site stores it with the opposite sign.
    public bool Inverted;
    /// Shown with the opposite sign: "20% reduced".
    public bool Negated;
    /// The number that stands for a word, as in "Allocates Void".
    public double? Option;
    public List<StatSource> Sources = [];
    /// How much of this filter one line of any item gives, to compare listings: the modifier and what to count it for.
    public Dictionary<string, double> Counts = [];

    /// A total that the site adds up for the search: the ids of what counts, and for how much.
    public Dictionary<string, double>? Sum;
    /// Those of them a search that is too big can do without: implicits that this item does not have.
    public HashSet<string> Spare = [];
    /// Modifiers with the number each has to have exactly; any one of them will do.
    public List<(string Id, int Number)>? OneOf;
    /// It gets a line of its own under the item, also when it is about one line of it.
    public bool Below;

    /// For what is the lowest of several totals.
    public Dictionary<string, double>[]? EachOf;

    public bool HasLimit => Min is not null || Max is not null;
    /// Whether a lower number is the better one here.
    public bool LowerIsBetter => Min is null && Max is not null;

    /// The player took its limit away; any value will do, until they type one again.
    public bool AnyValue;

    [GeneratedRegex(@"^(?<low>-?\d+(\.\d+)?)-(?<high>-?\d+(\.\d+)?)$")] private static partial Regex Between();

    /// Takes what the player typed: "150", "150-170", "<170", ">150", or nothing for any value. False when it is no number.
    public bool Type(string typed)
    {
        var text = typed.Replace(" ", "").Replace(',', '.').TrimEnd('+', '%');
        double Number(string t) => Math.Round(double.Parse(t, CultureInfo.InvariantCulture), 2);
        bool Is(string t) => double.TryParse(t, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out _);
        if (text == "") (Min, Max, AnyValue) = (null, null, true);
        else if (Between().Match(text) is { Success: true } both)
        {
            double a = Number(both.Groups["low"].Value), b = Number(both.Groups["high"].Value);
            (Min, Max, AnyValue) = (Math.Min(a, b), Math.Max(a, b), false);
        }
        else if (text[0] is '<' or '>' && Is(text[1..])) (Min, Max, AnyValue) = text[0] == '<' ? ((double?)null, (double?)Number(text[1..]), false) : (Number(text[1..]), null, false);
        // A number alone changes the limit that is there.
        else if (Is(text)) (Min, Max, AnyValue) = LowerIsBetter ? ((double?)null, (double?)Number(text), false) : (Number(text), null, false);
        else return false;
        return true;
    }

    /// How far one turn of the mouse wheel goes.
    public void Change(int steps)
    {
        double step = Places == Decimals.None || Math.Abs(Value) >= 10 ? 1 : Math.Abs(Value) < 2.3 ? 0.05 : 0.1;
        double Moved(double v) => Math.Round(v + steps * step, 2);
        if (Min is { } min) Min = Moved(min);
        if (Max is { } max) Max = Moved(max);
        On = true;
    }
}

enum Decimals { None, Some, Two }

/// A yes or no beside the modifiers: the base, the item level, whether it is corrupted.
class TradeTerm(string on, string? off = null)
{
    /// Off is a different wording when both answers mean something.
    public string Text => IsOn ? on : off ?? on;
    public bool IsOn = true;
    public bool HasOff => off is not null;
    /// The number in it, which the mouse wheel changes.
    public int Number;
    public Func<int, string>? Wording;
    public string Shown => Wording is { } w ? w(Number) : Text;
    public virtual void Click() => IsOn = !IsOn;
}

/// One with three answers, where a click goes to the next. Any is like being off.
class TradeChoice : TradeTerm
{
    private readonly string what;
    /// Null for any.
    public bool? Answer { get; private set; }

    public TradeChoice(string what, bool? answer) : base(what)
    {
        this.what = what;
        Wording = _ => $"{this.what}: {(Answer is { } yes ? yes ? "yes" : "no" : "any")}";
        Choose(answer);
    }

    public override void Click() => Choose(Answer switch { null => true, true => false, false => null });
    private void Choose(bool? answer) => (Answer, IsOn) = (answer, answer is not null);
}

/// What the sellers ask, if the player wants to limit that. It is off until they do.
class PriceLimit
{
    /// The trade site's own list, in its order; null is everything, counted in exalted.
    public static readonly (string? Id, string Name)[] Currencies =
    [
        (null, "Exalted Orb Equivalent"), ("exalted_chaos_divine", "Exalted, Chaos, or Divine Orbs"), ("exalted_divine", "Exalted or Divine Orbs"),
        ("aug", "Orb of Augmentation"), ("transmute", "Orb of Transmutation"), ("exalted", "Exalted Orb"), ("regal", "Regal Orb"), ("chaos", "Chaos Orb"),
        ("vaal", "Vaal Orb"), ("alch", "Orb of Alchemy"), ("divine", "Divine Orb"), ("annul", "Orb of Annulment"), ("mirror", "Mirror of Kalandra"),
    ];

    public bool On;
    /// Which of those.
    public int Currency { get; private set; }
    public double? Min { get; private set; }
    public double? Max { get; private set; }
    public string Name => Currencies[Currency].Name;
    /// Whether it asks for anything.
    public bool Asks => On && (Currency > 0 || Min is not null || Max is not null);

    public void Pick(int currency) => (Currency, On) = (currency, true);

    /// "50" for this end, "10-50" for both, nothing for any. False when it is no price.
    public bool Type(string typed, bool most)
    {
        var text = typed.Replace(" ", "").Replace(',', '.');
        static double? Number(string t) => double.TryParse(t, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n) ? Math.Round(n, 2) : null;
        if (text == "") { if (most) Max = null; else Min = null; }
        else if (text.Split('-') is [var a, var b] && Number(a) is { } low && Number(b) is { } high) (Min, Max) = (Math.Min(low, high), Math.Max(low, high));
        else if (Number(text) is { } n) Set(n, most);
        else return false;
        On = true;
        return true;
    }

    /// One turn of the mouse wheel.
    public void Change(int steps, bool most)
    {
        if ((most ? Max : Min) is not { } now) return;
        Set(Math.Max(0, Math.Round(now + steps, 2)), most);
        On = true;
    }

    /// The other end gives way when it would leave nothing.
    private void Set(double to, bool most)
    {
        if (most) (Min, Max) = (Min > to ? null : Min, to); else (Min, Max) = (to, Max < to ? null : Max);
    }
}

/// One tab: a set of filters to choose from.
partial class TradePreset
{
    public required string Name;
    public required TradeItem Item;
    public List<TradeFilter> Filters = [];
    /// The same one for all tabs.
    public PriceLimit Price = new();
    private TradeTerm? kindOnly, gemLevel, level, quality, sockets, rarity, tier, area;
    private TradeChoice? corrupted;
    /// Whether this looks for the very base, to craft on.
    private bool exact;

    public IEnumerable<TradeTerm> Terms => new[] { kindOnly, rarity, area, gemLevel, level, quality, sockets, tier, corrupted }.OfType<TradeTerm>();

    private static readonly Dictionary<string, (string Id, string Name)> Kinds = new()
    {
        ["Amulet"] = ("accessory.amulet", "amulet"), ["Belt"] = ("accessory.belt", "belt"), ["Ring"] = ("accessory.ring", "ring"),
        ["Body Armour"] = ("armour.chest", "body armour"), ["Boots"] = ("armour.boots", "boots"), ["Gloves"] = ("armour.gloves", "gloves"), ["Helmet"] = ("armour.helmet", "helmet"),
        ["Quiver"] = ("armour.quiver", "quiver"), ["Focus"] = ("armour.focus", "focus"), ["Buckler"] = ("armour.buckler", "buckler"), ["Shield"] = ("armour.towershield", "tower shield"),
        ["Targe"] = ("armour.targe", "targe"), ["CrestShield"] = ("armour.crestshield", "crest shield"), ["Jewel"] = ("jewel", "jewel"),
        ["Bow"] = ("weapon.bow", "bow"), ["Crossbow"] = ("weapon.crossbow", "crossbow"), ["Claw"] = ("weapon.claw", "claw"), ["Dagger"] = ("weapon.dagger", "dagger"),
        ["One Hand Axe"] = ("weapon.oneaxe", "one hand axe"), ["One Hand Mace"] = ("weapon.onemace", "one hand mace"), ["One Hand Sword"] = ("weapon.onesword", "one hand sword"),
        ["Two Hand Axe"] = ("weapon.twoaxe", "two hand axe"), ["Two Hand Mace"] = ("weapon.twomace", "two hand mace"), ["Two Hand Sword"] = ("weapon.twosword", "two hand sword"),
        ["Sceptre"] = ("weapon.sceptre", "sceptre"), ["Staff"] = ("weapon.staff", "staff"), ["Wand"] = ("weapon.wand", "wand"), ["Warstaff"] = ("weapon.warstaff", "quarterstaff"),
        ["TrapTool"] = ("weapon.trap", "trap"), ["Spear"] = ("weapon.spear", "spear"), ["Flail"] = ("weapon.flail", "flail"), ["Talisman"] = ("weapon.talisman", "talisman"),
    };

    /// The tabs for an item. Which filters there are and which start ticked follows Exiled Exchange 2.
    public static List<TradePreset> For(TradeItem item, TradeData data)
    {
        var exactly = new TradePreset { Name = "This base", Item = item, exact = true };
        exactly.AddTerms();
        exactly.Filters = new FilterMaker(item, data, item.IsTablet || item.IsWaystone ? 10 : 2).Exact();
        if (item.IsUnique) exactly.Name = SameUnique;
        if (item.IsGem) exactly.Name = "This gem";
        if (item.Unidentified || item.Rarity == "Normal" || !item.IsUnique && ByName(item)) return [exactly];

        var similar = new TradePreset { Name = item.IsUnique ? SameUnique : "Similar items", Item = item };
        similar.AddTerms();
        similar.Filters = new FilterMaker(item, data, 10).Similar();
        bool finished = item.IsUnique || item.Quality == 20 || !item.IsModifiable;
        bool worthCrafting = item.IsFractured || (item.Category == "Jewel" && item.Rarity == "Magic") || item.ItemLevel >= item.BestLevel - 15
            || item.Sockets > item.UsualSockets && item.UsualSockets > 0 || item.Quality > 20;
        return finished || !worthCrafting ? [similar] : [similar, exactly];
    }

    /// These are not compared with others of their kind.
    private static bool ByName(TradeItem item) => item.IsWombgift || item.IsTrialKey || item.IsTablet || item.IsWaystone || item.IsGem;

    public const string SameUnique = "This unique";

    private void AddTerms()
    {
        if (!Item.IsUnique && !ByName(Item)) kindOnly = new($"Any {Kinds[Item.Category].Name}", Item.Base) { IsOn = !exact && Item.Base != TradeItem.Cannon };
        if (!Item.IsUnique && Item.BestLevel > 1 && Item.ItemLevel > 0)
            level = new("") { Number = Math.Min(Item.ItemLevel, Item.BestLevel), Wording = n => $"Item level {n}+", IsOn = exact };
        if (Item.IsTrialKey)
        {
            if (Item.AreaLevel > 0) area = new("") { Number = Item.AreaLevel, Wording = n => $"Area level {n}+" };
            return;
        }
        if (Item.IsGem)
        {
            // Which of them start ticked is Exiled Exchange 2's rule: what few gems have.
            if (Item.GemLevel > 0) gemLevel = new("") { Number = Item.GemLevel, Wording = n => $"Level {n}+", IsOn = Item.GemLevel >= 19 };
            if (Item.Quality > 0) quality = new("") { Number = Item.Quality, Wording = n => $"Quality {n}%+", IsOn = Item.Quality >= 16 };
            if (Item.Sockets > 0) sockets = new("") { Number = Item.Sockets, Wording = n => $"{n}+ sockets", IsOn = Item.Sockets >= 3 };
            corrupted = new("Corrupted", Item.Corrupted ? null : false);
            return;
        }
        if (Item.Quality > 20) quality = new("") { Number = Item.Quality, Wording = n => $"Quality {n}%+", IsOn = Item.Rarity != "Rare" };
        if (Item.UsualSockets > 0 && Item.Sockets > 0)
            sockets = new("") { Number = Item.Sockets, Wording = n => $"{n}+ sockets", IsOn = Item.Sockets > Item.UsualSockets || Item.Corrupted };
        if (Item.Unidentified) tier = Item.UnidentifiedTier > 0
            ? new("") { Number = Item.UnidentifiedTier, Wording = n => $"Unidentified tier {n}+", IsOn = Item.UnidentifiedTier >= 5 } : new("Unidentified") { IsOn = Item.IsUnique };
        // Many waystones are corrupted for more on them, and they are used up all the same.
        // Of others a clean one sells for at least as much as a corrupted one, so for those any will do; but magic jewels are bought to work on.
        if (!Item.Sanctified) corrupted = new("Corrupted", Item.Corrupted ? MagicJewel ? true : null : Item.IsWaystone ? null : false);
        if (MagicJewel || (exact && !Item.IsWombgift && (Item.Rarity == "Normal" || Item.Rarity == "Magic" && !ByName(Item)))) rarity = new(Item.Rarity);
    }

    private bool MagicJewel => Item.Rarity == "Magic" && Item.Category == "Jewel";

    /// The search as the trade site wants it.
    /// With `cheap`, a total of a single modifier is asked for as any one modifier that has as much. That finds less, but adding up is
    /// more than the site does for those without a login.
    public JsonObject Request(bool cheap = false)
    {
        var all = Build(cheap, spare: !cheap);
        return Size(all) <= Most ? all : Build(cheap, spare: false);
    }

    /// The biggest search the site takes with a login, and how it counts that, as Path of Building found out.
    public const int Most = 250;
    public static int Size(JsonObject request)
    {
        var query = request["query"]!.AsObject();
        int size = 20 + 5 * new[] { "name", "type" }.Count(query.ContainsKey);
        foreach (var group in query["stats"]!.AsArray()) size += (group!["type"]!.GetValue<string>() == "weight" ? 40 : 5) + 5 * group["filters"]!.AsArray().Count;
        foreach (var (_, group) in query["filters"]!.AsObject())
            size += 5 + group!["filters"]!.AsObject().Sum(f => f.Key switch { "account" => 150, "price" => 0, _ => 5 });
        return size;
    }

    private JsonObject Build(bool cheap, bool spare)
    {
        var filters = new JsonObject();
        void Set(string group, string name, string part, JsonNode value)
        {
            if (filters[group] is not JsonObject g) filters[group] = g = new JsonObject { ["filters"] = new JsonObject() };
            var inner = g["filters"]!.AsObject();
            if (inner[name] is not JsonObject f) inner[name] = f = [];
            f[part] = value;
        }
        var query = new JsonObject { ["status"] = new JsonObject { ["option"] = "securable" } };
        Set("trade_filters", "collapse", "option", "true"); // One listing for each seller.
        if (Price.Asks)
        {
            if (PriceLimit.Currencies[Price.Currency].Id is { } currency) Set("trade_filters", "price", "option", currency);
            if (Price.Min is { } least) Set("trade_filters", "price", "min", least);
            if (Price.Max is { } most) Set("trade_filters", "price", "max", most);
        }
        if (Item.IsUnique && Item.Name != Item.Base) query["name"] = Item.Name;
        if (kindOnly is { IsOn: true }) Set("type_filters", "category", "option", Kinds[Item.Category].Id); else query["type"] = Item.Base;
        if (Item.IsUnique && Item.Name == Item.Base) Set("type_filters", "rarity", "option", "unique");
        if (Item.GemSort is { } sort) Set("type_filters", "category", "option", "gem." + sort);
        if (!Item.IsUnique && !Item.IsWombgift && !Item.IsTrialKey && !Item.IsGem) Set("type_filters", "rarity", "option", rarity is { IsOn: true } ? Item.Rarity.ToLowerInvariant() : "nonunique");
        if (level is { IsOn: true }) Set("type_filters", "ilvl", "min", level.Number);
        if (quality is { IsOn: true }) Set("type_filters", "quality", "min", quality.Number);
        if (gemLevel is { IsOn: true }) Set("misc_filters", "gem_level", "min", gemLevel.Number);
        if (sockets is { IsOn: true })
            if (Item.IsGem) Set("misc_filters", "gem_sockets", "min", sockets.Number); else Set("equipment_filters", "rune_sockets", "min", sockets.Number);
        if (tier is { IsOn: true })
            if (Item.UnidentifiedTier > 0) Set("misc_filters", "unidentified_tier", "min", tier.Number); else Set("misc_filters", "identified", "option", "false");
        if (area is { IsOn: true }) Set("misc_filters", "area_level", "min", area.Number);
        if (Item.IsGem)
        {
            if (corrupted?.Answer is { } clean) Set("misc_filters", "corrupted", "option", clean ? "true" : "false");
        }
        else if (!Item.Sanctified && !Item.IsTrialKey)
        {
            if (corrupted?.Answer is { } yes) Set("misc_filters", "corrupted", "option", yes ? "true" : "false");
            if (Item.Corrupted && !Item.TwiceCorrupted && !Item.IsWaystone) Set("misc_filters", "twice_corrupted", "option", "false");
            if (!Item.IsUnique && (!Item.Corrupted || MagicJewel)) Set("misc_filters", "sanctified", "option", "false");
        }
        if (exact && !Item.IsFractured && !Item.IsTrialKey && !Item.IsGem) Set("misc_filters", "fractured_item", "option", "false");
        if (!Item.Mirrored && !Item.IsUnique && !Item.IsTrialKey && !Item.IsGem) Set("misc_filters", "mirrored", "option", "false");

        JsonArray all = [], groups = [new JsonObject { ["type"] = "and", ["filters"] = all }], none = [];
        foreach (var one in Filters)
        {
            // Left out rather than sent switched off: the site refuses searches that are too big.
            if (!one.On) continue;
            var f = one;
            if (one.Parts?.Where(p => p.On).ToList() is { Count: > 1 } picked)
            {
                if (one != picked[0]) continue;
                f = Added(picked);
            }
            if (f.OneOf is { } some)
                groups.Add(new JsonObject { ["type"] = "count", ["value"] = new JsonObject { ["min"] = 1 }, ["filters"] = new JsonArray([.. some.Select(s => new JsonObject
                    { ["id"] = s.Id, ["value"] = new JsonObject { ["min"] = s.Number, ["max"] = s.Number } })]) });
            else if (f.Sum is { } every)
            {
                var sum = spare || every.Keys.All(f.Spare.Contains) ? every : every.Where(s => !f.Spare.Contains(s.Key)).ToDictionary();
                // At least one of it is the same as having any, and adding up costs the site a lot.
                bool any = !f.HasLimit || f is { Places: Decimals.None, Min: <= 1, Max: null } && sum.Values.All(v => v == 1) || cheap && f.Sources.Count == 1 && sum.Values.All(v => v == 1);
                var limits = new JsonObject();
                if (f.Min is { } low) limits["min"] = low;
                if (f.Max is { } high) limits["max"] = high;
                groups.Add(any ? new JsonObject { ["type"] = "count", ["value"] = new JsonObject { ["min"] = 1 }, ["filters"] = new JsonArray([.. sum.Keys.Select(id => One(f, id))]) }
                    : new JsonObject { ["type"] = "weight", ["value"] = limits, ["filters"] = new JsonArray([.. sum.Select(s => new JsonObject { ["id"] = s.Key, ["value"] = new JsonObject { ["weight"] = s.Value } })]) });
            }
            else if (Own.TryGetValue(f.Ids[0], out var name))
            {
                var group = name.StartsWith("map_") ? "map_filters" : "equipment_filters";
                if (f.Min is { } min) Set(group, name, "min", min);
                if (f.Max is { } max) Set(group, name, "max", max);
            }
            else if (f.Not) none.Add(One(f, f.Ids[0]));
            else if (f.Kind == "empty") groups.Add(new JsonObject { ["type"] = "count", ["value"] = new JsonObject { ["min"] = 1, ["max"] = 1 }, ["filters"] = new JsonArray(One(f, f.Ids[0])) });
            else if ((f.MustBeFractured ? null : f.Either) is var either && (either ?? f.Ids) is [var only]) all.Add(One(f, only));
            else groups.Add(new JsonObject { ["type"] = "count", ["value"] = new JsonObject { ["min"] = 1 }, ["filters"] = new JsonArray([.. (either ?? f.Ids).Select(id => One(f, id))]) });
        }
        if (none.Count > 0) groups.Add(new JsonObject { ["type"] = "not", ["filters"] = none });
        query["stats"] = groups;
        query["filters"] = filters;
        return new JsonObject { ["query"] = query, ["sort"] = new JsonObject { ["price"] = "asc" } };
    }

    /// One filter for all that is picked of the same. Whatever has no lower limit adds nothing to it; an upper one needs all of theirs.
    private static TradeFilter Added(List<TradeFilter> picked) => new()
    {
        Ids = picked[0].Ids, Text = picked[0].Text, Kind = picked[0].Kind, Inverted = picked[0].Inverted,
        Min = picked.Any(p => p.Min is not null) ? Math.Round(picked.Sum(p => p.Min ?? 0), 2) : null,
        Max = picked.All(p => p.Max is not null) ? Math.Round(picked.Sum(p => p.Max!.Value), 2) : null,
    };

    private static JsonObject One(TradeFilter f, string id)
    {
        double? min = f.Min, max = f.Max;
        if (f.Inverted) (min, max) = (-max, -min);
        var limits = new JsonObject();
        if (min is { } a) limits["min"] = a;
        if (max is { } b) limits["max"] = b;
        var one = new JsonObject { ["id"] = f.Option is { } option ? $"{id}|{option}" : id };
        if (limits.Count > 0) one["value"] = limits;
        return one;
    }

    /// Our ids for what the site keeps with the equipment or the map filters.
    public static readonly Dictionary<string, string> Own = new()
    {
        ["item.armour"] = "ar", ["item.evasion"] = "ev", ["item.shield"] = "es", ["item.ward"] = "ward", ["item.block"] = "block", ["item.dps"] = "dps", ["item.pdps"] = "pdps",
        ["item.edps"] = "edps", ["item.crit"] = "crit", ["item.aps"] = "aps", ["item.spirit"] = "spirit", ["item.reload"] = "reload_time",
        ["item.map_bonus"] = "map_bonus", ["item.map_iir"] = "map_iir", ["item.map_packsize"] = "map_packsize", ["item.map_rare_monsters"] = "map_rare_monsters",
        ["item.map_magic_monsters"] = "map_magic_monsters", ["item.map_revives"] = "map_revives",
    };
}
