using System.Text.RegularExpressions;

namespace PoETool;

enum StashGroup { Gear, Items, Waystones }

/// One thing to look for in the stash, mostly with the least it has to be. The game's search box understands regular expressions.
class StashTerm(string id, StashGroup group, string name, string unit, int usual, int most, Func<int, string> pattern)
{
    public readonly string Id = id, Name = name, Unit = unit;
    public readonly StashGroup Group = group;
    public readonly int Most = most;
    public int Least { get; private set; } = usual;
    public bool On;
    /// What it really finds, where the game can't search for just that.
    public Func<int, string> Note { get; init; } = _ => "";
    /// The one that can't be true at the same time.
    public string Opposite { get; init; } = "";

    /// One without a number.
    public StashTerm(string id, string name, string pattern) : this(id, StashGroup.Items, name, "", 0, 0, _ => pattern) { }

    public bool HasNumber => Most > 0;
    public string Shown => HasNumber ? $"{Least}{Unit}+" : "";
    public string Pattern => pattern(Least);
    public void Set(int least) { if (HasNumber) Least = Math.Clamp(least, 1, Most); }
}

/// Turns the terms into what the game's "Highlight Items" box takes. The game looks at each line of an item by itself,
/// ignoring case; what is in quotes has to be on one line, and an item has to match everything.
static class StashSearch
{
    /// The box cuts off what is longer.
    public const int Longest = 250;

    /// A waystone has one revive less for each modifier, and none from six on.
    private const int Revives = 6;

    public static List<StashTerm> Terms()
    {
        StashTerm Gear(string id, string name, string unit, int usual, string before, string after) => new(id, StashGroup.Gear, name, unit, usual, 999, n => before + AtLeast(n) + after);
        StashTerm Map(string id, string name, int usual, string before) => new(id, StashGroup.Waystones, name, "%", usual, 999, n => before + AtLeast(n));
        return
        [
            Gear("speed", "Movement speed", "%", 30, "", "% increased movement speed"),
            Gear("life", "Maximum life", "", 100, @"\+", " to maximum life"),
            Gear("shield", "Energy shield", "", 50, @"\+", " to maximum energy shield"),
            Gear("mana", "Maximum mana", "", 100, @"\+", " to maximum mana"),
            Gear("spirit", "Spirit", "", 30, @"\+", " to spirit"),
            // "to Fire and Cold Resistances" counts as well.
            Gear("elemental", "Any elemental res.", "%", 30, @"\+", "% to (fire|cold|lightning) (res|and)"),
            Gear("all", "All elemental res.", "%", 10, @"\+", "% to all elemental"),
            Gear("chaos", "Chaos resistance", "%", 15, @"\+", "% to .*chaos res"),
            Gear("found", "Rarity of items found", "%", 15, "", "% increased rarity of items"),
            Gear("levels", "Levels of all … skills", "", 3, @"\+", " to level of all"),
            Gear("attack", "Attack speed", "%", 10, "", "% increased attack speed"),
            Gear("cast", "Cast speed", "%", 15, "", "% increased cast speed"),
            Gear("spell", "Spell damage", "%", 80, "", "% increased spell damage"),
            Gear("critical", "Critical hit chance", "%", 20, "", "% increased critical hit"),

            // The tooltip says "Item Level 82", the copied text "Item Level: 82".
            new("level", StashGroup.Items, "Item level", "", 82, 100, n => "item level:? " + AtLeast(n)),
            new("quality", StashGroup.Items, "Quality", "%", 20, 999, n => @"quality: \+" + AtLeast(n)),
            new("rare", "Rare", "rarity: rare") { Opposite = "unique" },
            new("unique", "Unique", "rarity: unique") { Opposite = "rare" },
            new("corrupted", "Corrupted", "corrupted") { Opposite = "clean" },
            new("clean", "Not corrupted", "!corrupted") { Opposite = "corrupted" },
            new("unknown", "Unidentified", "unidentified"),

            Map("rarity", "Item rarity", 40, @"m rarity: \+"),
            Map("pack", "Pack size", 20, @"pack size: \+"),
            Map("monsters", "Monster rarity", 30, @"r rarity: \+"),
            Map("effect", "Effectiveness", 20, @"effectiveness: \+"),
            // The number of modifiers itself is nowhere in an item's text. More than six takes a corruption, and that is
            // as close as the game's search gets, because it can't count lines.
            new("mods", StashGroup.Waystones, "Modifiers", "", 6, 99, n => n > Revives ? "ves available: 0\" \"corrupted" : "ves available: " + (n == Revives ? "0" : $"[0-{Revives - n}]"))
                { Note = n => n > Revives ? "corrupted with 6+" : "" },
            new("tier", StashGroup.Waystones, "Tier", "", 15, 16, n => @"waystone \(tier " + AtLeast(n)),
        ];
    }

    /// The ones that have buttons under the tab for waystones.
    public static bool IsOnBar(StashTerm term) => term.Group == StashGroup.Waystones && term.Id != "tier" || term.Id == "corrupted";

    /// Turns off what can't be true together with the one that was just turned on.
    public static void MakeRoom(List<StashTerm> terms, StashTerm wanted)
    {
        foreach (var other in terms)
            if (other.Id == wanted.Opposite || IsCorruptedOnly(other) && wanted.Id == "clean" || IsCorruptedOnly(wanted) && other.Id == "clean") other.On = false;
    }

    private static bool IsCorruptedOnly(StashTerm term) => term.Id == "mods" && term.Least > Revives;

    /// An item has to match all of them. Empty when none is on.
    public static string Text(IEnumerable<StashTerm> terms)
    {
        var on = terms.Where(t => t.On).ToList();
        // Not twice, as there is little room.
        if (on.Any(IsCorruptedOnly)) on.RemoveAll(t => t.Id == "corrupted");
        return string.Join(' ', on.Select(t => $"\"{t.Pattern}\""));
    }

    /// Matches the start of every number that is `least` or more. A longer number is always enough, so what
    /// comes after does not matter.
    public static string AtLeast(int least)
    {
        var digits = least.ToString();
        var ways = SameLength(digits).Append(string.Concat(Enumerable.Repeat(@"\d", digits.Length + 1)));
        return $"({string.Join('|', ways)})";
    }

    private static IEnumerable<string> SameLength(string digits)
    {
        char first = digits[0];
        var rest = digits[1..];
        string any = string.Concat(Enumerable.Repeat(@"\d", rest.Length));
        if (rest.All(d => d == '0')) { yield return From(first) + any; yield break; }
        foreach (var way in SameLength(rest)) yield return first + way;
        if (first < '9') yield return From((char)(first + 1)) + any;
    }

    private static string From(char digit) => digit switch { '0' => @"\d", '9' => "9", _ => $"[{digit}-9]" };

    /// Whether the game would highlight an item with this text, as far as is known.
    public static bool Matches(string search, string item) => Regex.Matches(search, "\"([^\"]*)\"").All(m =>
    {
        var pattern = m.Groups[1].Value;
        bool not = pattern.StartsWith('!');
        return item.Split('\n').Any(line => Regex.IsMatch(line, not ? pattern[1..] : pattern, RegexOptions.IgnoreCase)) != not;
    });
}
