namespace PoETool;

/// What can stand in for each other, added up, so that a search does not ask for one kind of it only: damage to attacks is the same
/// to most, whether it is fire or cold. The trade site has such totals for resistances, attributes and little else, so for
/// the others PoETool asks it to add up the modifiers itself.
static class FilterSums
{
    /// `Parts` is each modifier and what one of it counts for. `Of` are those of which the item needs one (or, with `All`, each) for the total
    /// to be offered. `Alike` is when hardly anyone cares which it is: then it is worth showing for a single one as well.
    public record Sum(string Text, (string Ref, double Times)[] Parts, string[] Of, bool Alike = false, bool All = false, bool NotOnWeapons = false)
    {
        /// The site's own total, where it has one.
        public string? Site { get; init; }
    }

    private static readonly string[] Elements = ["Fire", "Cold", "Lightning"];

    private static Sum Any(string text, params string[] refs) => new(text, [.. refs.Select(r => (r, 1.0))], refs, Alike: true);

    /// A modifier for one sort, with those that are for more than that sort.
    private static Sum With(string text, string one, params string[] wider) => new(text, [(one, 1), .. wider.Select(w => (w, 1.0))], [one]);

    public static readonly Sum[] Ours =
    [
        Any("+# Damage to Attacks, any type", "Adds # to # Physical Damage to Attacks", "Adds # to # Fire damage to Attacks", "Adds # to # Cold damage to Attacks",
            "Adds # to # Lightning damage to Attacks", "Adds # to # Chaos Damage to Attacks"),
        Any("#% of Damage as Extra, any type", [.. Elements.Append("Chaos").Append("Physical").Select(e => $"Gain #% of Damage as Extra {e} Damage")]),
        Any("#% of Spell Damage as Extra, any type", [.. Elements.Select(e => $"Gain #% of Damage as Extra {e} Damage with Spells"), "Spells Gain #% of Damage as extra Chaos Damage"]),
        Any("Allies: +# Attack Damage, any type", [.. Elements.Append("Chaos").Append("Physical").Select(e => $"Allies in your Presence deal # to # added Attack {e} Damage")]),
        .. Elements.Append("Chaos").Append("Physical").Select(e => With($"+# total to Level of {e} Spell Skills", $"# to Level of all {e} Spell Skills", "# to Level of all Spell Skills", "# to Level of all Skills")),
        With("+# total to Level of Melee Skills", "# to Level of all Melee Skills", "# to Level of all Attack Skills", "# to Level of all Skills"),
        With("+# total to Level of Projectile Skills", "# to Level of all Projectile Skills", "# to Level of all Attack Skills", "# to Level of all Skills"),
        .. Elements.Select(e => new Sum($"#% total increased Spell and {e} Damage", [("#% increased Spell Damage", 1), ($"#% increased {e} Damage", 1), ("#% increased Elemental Damage", 1)],
            ["#% increased Spell Damage", $"#% increased {e} Damage"], All: true)),
        new("#% total increased Spell and Chaos Damage", [("#% increased Spell Damage", 1), ("#% increased Chaos Damage", 1)], ["#% increased Spell Damage", "#% increased Chaos Damage"], All: true),
        new("#% total increased Spell Physical Damage", [("#% increased Spell Damage", 1), ("#% increased Spell Physical Damage", 1)], ["#% increased Spell Damage", "#% increased Spell Physical Damage"], All: true),
        With("#% total Attack Speed", "#% increased Attack Speed", "#% increased Attack and Cast Speed", "#% increased Skill Speed") with { NotOnWeapons = true },
        With("#% total Cast Speed", "#% increased Cast Speed", "#% increased Attack and Cast Speed", "#% increased Skill Speed"),
        With("#% total Critical Hit Chance for Attacks", "#% increased Critical Hit Chance for Attacks", "#% increased Critical Hit Chance") with { NotOnWeapons = true },
        With("#% total Critical Hit Chance for Spells", "#% increased Critical Hit Chance for Spells", "#% increased Critical Hit Chance"),
        With("#% total Critical Damage Bonus for Attacks", "#% increased Critical Damage Bonus for Attack Damage", "#% increased Critical Damage Bonus") with { NotOnWeapons = true },
        With("#% total Critical Damage Bonus for Spells", "#% increased Critical Spell Damage Bonus", "#% increased Critical Damage Bonus"),
        new("+#% total maximum Elemental Resistance", [.. Elements.Select(e => ($"#% to Maximum {e} Resistance", 1.0)), ("#% to all Maximum Elemental Resistances", 3)],
            [.. Elements.Select(e => $"#% to Maximum {e} Resistance"), "#% to all Maximum Elemental Resistances"]),
    ];
}
