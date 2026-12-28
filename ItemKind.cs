namespace PoETool;

/// Works out which list of modifiers an item rolls from, using what its tooltip says.
static class ItemKind
{
    /// The type before "Item Level" on the tooltip, letters only, and its page of weights.
    /// Several spellings are listed because the text is compared loosely.
    private static readonly (string Type, string Page)[] Types =
    [
        ("RING", "Rings"), ("AMULET", "Amulets"), ("BELT", "Belts"), ("QUIVER", "Quivers"),
        ("FOCUS", "Foci"), ("FOCI", "Foci"), ("SCEPTRE", "Sceptres"), ("BOW", "Bows"), ("CROSSBOW", "Crossbows"),
        ("QUARTERSTAFF", "Quarterstaves"), ("WARSTAFF", "Quarterstaves"), ("STAFF", "Staves"), ("WAND", "Wands"),
        ("SPEAR", "Spears"), ("DAGGER", "Daggers"), ("CLAW", "Claws"), ("FLAIL", "Flails"), ("TALISMAN", "Talismans"), ("TRAP", "Traps"),
        ("ONEHANDMACE", "One_Hand_Maces"), ("ONEHANDEDMACE", "One_Hand_Maces"), ("TWOHANDMACE", "Two_Hand_Maces"), ("TWOHANDEDMACE", "Two_Hand_Maces"),
        ("ONEHANDSWORD", "One_Hand_Swords"), ("ONEHANDEDSWORD", "One_Hand_Swords"), ("TWOHANDSWORD", "Two_Hand_Swords"), ("TWOHANDEDSWORD", "Two_Hand_Swords"),
        ("ONEHANDAXE", "One_Hand_Axes"), ("ONEHANDEDAXE", "One_Hand_Axes"), ("TWOHANDAXE", "Two_Hand_Axes"), ("TWOHANDEDAXE", "Two_Hand_Axes"),
        ("BUCKLER", "Bucklers"), ("TOWERSHIELD", "Tower_Shields"), ("TARGE", "Targes"), ("CRESTSHIELD", "Crest_Shields"), ("SHIELD", "Shield"),
        ("LIFEFLASK", "Life_Flasks"), ("MANAFLASK", "Mana_Flasks"), ("CHARM", "Charms"), ("JEWEL", "Jewel"),
        ("BOOTS", "Boots"), ("GLOVES", "Gloves"), ("HELMET", "Helmets"), ("BODYARMOUR", "Body_Armours"),
    ];

    private static readonly string[] Jewels = ["Ruby", "Emerald", "Sapphire", "Diamond"];

    /// `header` is the item level line, `name` the lines above it, `rows` the lines below.
    /// Null when the item is not supported or can't be made out.
    public static string? Page(Weights weights, string header, string name, IReadOnlyCollection<Row> rows)
    {
        var page = Type(header);
        switch (page)
        {
            case null: return null;
            case "Jewel":
                var letters = Letters(name);
                // Nobody publishes weights for Time-Lost jewels.
                return Contains(letters, "TIMELOST") ? null : Jewels.FirstOrDefault(j => Contains(letters, Letters(j)));
            case "Shield":
                return Defences(rows) switch { "str" => "Tower_Shields", "dex" => "Bucklers", "str_dex" => "Targes", "str_int" => "Crest_Shields", _ => null };
            case "Boots" or "Gloves" or "Helmets" or "Body_Armours":
                page = $"{page}_{Defences(rows)}";
                return weights.Page(page).Count > 0 ? page : null;
            default:
                // A few wands and staves have a pool of their own.
                return weights.BasePages.Where(b => b.Value.StartsWith(page + ":") && Contains(Letters(name), Letters(b.Key)))
                    .Select(b => b.Value).FirstOrDefault(page);
        }
    }

    private static string? Type(string header)
    {
        int end = header.IndexOf(':');
        if (end < 0) return null;
        var type = Letters(header[..end]);
        // Some items have a word in front, as in "Kalguuran Amulet". The longest type wins, so a
        // crossbow is no bow.
        var ending = Types.Where(t => type.EndsWith(t.Type) || type.EndsWith(t.Type + "S")).OrderByDescending(t => t.Type.Length).FirstOrDefault();
        if (ending.Page is not null) return ending.Page;
        var close = Types.MaxBy(t => LineText.Similarity(t.Type, type));
        return type.Length >= 4 && LineText.Similarity(close.Type, type) >= 0.7 ? close.Page : null;
    }

    /// "str", "str_dex" and so on. There are two signs for each, in case one is misread: the defence
    /// the item has and the attribute it requires.
    private static string Defences(IReadOnlyCollection<Row> rows)
    {
        bool Has(string defence, string attribute) => rows.Any(r =>
        {
            var line = LineText.Parse(r.Text);
            if (line.Letters.StartsWith("REQ") || line.Letters.Contains("LEVEL"))
                return r.Words.Any(w => w.Text.Trim(',', '.').Equals(attribute, StringComparison.OrdinalIgnoreCase));
            // "+12 to Evasion Rating" is a modifier, not the item's own defence.
            return line.Numbers is [{ IsRange: false }] && !line.Letters.StartsWith("TO")
                && LineText.Similarity(line.Letters, defence) >= 0.75;
        });
        return string.Join("_", new[] { Has("ARMOUR", "STR") ? "str" : "", Has("EVASIONRATING", "DEX") ? "dex" : "", Has("ENERGYSHIELD", "INT") ? "int" : "" }
            .Where(x => x != ""));
    }

    private static string Letters(string text) => new(text.ToUpperInvariant().Where(c => c is >= 'A' and <= 'Z').ToArray());

    /// Whether `part` is in `text`, allowing about one misread letter in eight.
    private static bool Contains(string text, string part)
    {
        if (text.Contains(part)) return true;
        for (int i = 0; i + part.Length <= text.Length; i++)
            if (LineText.Distance(text.Substring(i, part.Length), part) <= part.Length / 8) return true;
        return false;
    }
}
