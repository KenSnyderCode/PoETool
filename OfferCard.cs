using System.Drawing.Imaging;
using System.Globalization;
using System.Text.Json.Nodes;

namespace PoETool;

/// An offer's whole item as the trade site shows it, read from the site's answer: parts with a line between them.
class OfferCard
{
    /// `Ink` is the site's number for a colour: 1 is better than the base has, 4 fire, 5 cold, 6 lightning, 7 chaos.
    public record Piece(string Text, int Ink = -1);
    /// A property has pieces, a modifier has a kind and its tier, such as "P3".
    public record Line(List<Piece> Pieces, string? Kind = null, string Tier = "")
    {
        public string Plain => string.Concat(Pieces.Select(p => p.Text));
    }

    public string Name = "", Base = "", Rarity = "";
    public List<List<Line>> Parts = [];
    /// "Physical DPS" and the like, with 20% quality.
    public List<(string Name, double Value)> AtMaxQuality = [];
    /// What the trade costs in gold.
    public int Fee;

    private static readonly (string Part, string Kind)[] Mods = [("enchantMods", "enchant"), ("runeMods", "rune"), ("implicitMods", "implicit"), ("fracturedMods", "fractured"),
        ("explicitMods", "explicit"), ("mutatedMods", "explicit"), ("desecratedMods", "desecrated"), ("craftedMods", "crafted")];
    private static readonly (string Part, string Name)[] Worked = [("dps", "DPS"), ("pdps", "Physical DPS"), ("edps", "Elemental DPS"), ("ar", "Armour"), ("ev", "Evasion"), ("es", "Energy Shield"), ("ward", "Runic Ward")];

    public static OfferCard Read(JsonObject item, JsonObject offer)
    {
        string Word(string name) => TradeItem.Plain(item[name]?.GetValue<string>() ?? "");
        bool Is(string name) => item[name] is JsonValue v && v.TryGetValue(out bool yes) && yes;
        var card = new OfferCard { Name = Word("name"), Base = Word("typeLine"), Rarity = Word("rarity"), Fee = offer["fee"] is JsonValue f && f.TryGetValue(out int fee) ? fee : 0 };
        void Add(IEnumerable<Line> lines) { if (lines.ToList() is { Count: > 0 } part) card.Parts.Add(part); }

        var extended = item["extended"] as JsonObject;
        foreach (var (part, name) in Worked)
            if (extended?[part] is JsonValue v && v.TryGetValue(out double value) && value > 0) card.AtMaxQuality.Add((name, value));

        var properties = Array(item, "properties").Select(Property).ToList();
        if (Array(item, "sockets").Count() is > 0 and var sockets) properties.Add(new([new("Sockets: "), new(sockets.ToString(), 0)]));
        if (Array(item, "gemSockets").Count() is > 0 and var holes) properties.Add(new([new("Sockets: "), new(holes.ToString(), 0)]));
        Add(properties.Concat(Array(item, "grantedSkills").Select(Property)));

        var level = new List<Line>();
        if (item["ilvl"] is JsonValue i && i.TryGetValue(out int itemLevel) && itemLevel > 0) level.Add(new([new("Item Level: "), new(itemLevel.ToString(), 0)]));
        var needs = Array(item, "requirements").Select(Property).ToList();
        if (needs.Count > 0) level.Add(new([new("Requires: "), .. needs.SelectMany((n, at) => at == 0 ? n.Pieces : [new(", "), .. n.Pieces])]));
        Add(level);

        foreach (var group in Mods.SelectMany(m => Modifiers(item, extended, m.Part, m.Kind)).GroupBy(l => l.Kind is "enchant" or "rune" or "implicit" ? l.Kind : "")) Add(group);
        Add(Array(item, "veiledMods").Select(m => new Line([new($"Unrevealed {(Description(m).StartsWith("Prefix") ? "Prefix" : "Suffix")}")], "desecrated"))
            .Concat(new[] { (item["identified"] is JsonValue known && known.TryGetValue(out bool yes) && !yes, "Unidentified"), (Is("corrupted") || Is("doubleCorrupted"), Is("doubleCorrupted") ? "Twice Corrupted" : "Corrupted"),
                (Is("duplicated"), "Mirrored"), (Is("sanctified"), "Sanctified") }.Where(t => t.Item1).Select(t => new Line([new(t.Item2, 2)]))));
        return card;
    }

    private static IEnumerable<JsonNode> Array(JsonNode? of, string name) => (of?[name] as JsonArray)?.OfType<JsonNode>() ?? [];

    private static string Description(JsonNode mod) => TradeItem.Plain((mod is JsonValue ? mod : mod["description"])?.GetValue<string>() ?? "");

    private static Line Property(JsonNode property)
    {
        var name = TradeItem.Plain(property["name"]?.GetValue<string>() ?? "");
        var values = Array(property, "values").Select(v => new Piece(TradeItem.Plain(v[0]?.GetValue<string>() ?? ""), v[1]?.GetValue<int>() ?? 0)).ToList();
        if (values.Count == 0) return new([new(name)]);
        int mode = property["displayMode"]?.GetValue<int>() ?? 0;
        // "Recovers {0} Life over {1} Seconds"
        if (mode == 3)
        {
            var pieces = new List<Piece>();
            for (int at = 0; at < name.Length;)
            {
                int open = name.IndexOf('{', at), close = open < 0 ? -1 : name.IndexOf('}', open);
                if (close < 0 || !int.TryParse(name[(open + 1)..close], out int which) || which >= values.Count) { pieces.Add(new(name[at..])); break; }
                if (open > at) pieces.Add(new(name[at..open]));
                pieces.Add(values[which]);
                at = close + 1;
            }
            return new(pieces);
        }
        var all = values.SelectMany((v, at) => at == 0 ? new[] { v } : [new(", "), v]);
        if (name == "") return new([.. all]);
        // Requirements are "Level 77" but "163 Dex".
        return mode == 1 ? new([.. all, new(" " + name)]) : new([new(name + (property["type"]?.GetValue<int>() is 62 ? " " : ": ")), .. all]);
    }

    private static IEnumerable<Line> Modifiers(JsonObject item, JsonObject? extended, string part, string kind)
    {
        // The older form has the tiers apart from the texts, in the same order.
        var tiers = Array(extended?["mods"], kind).Select(m => m["tier"]?.GetValue<string>() ?? "").ToList();
        var hashes = Array(extended?["hashes"], kind).ToList();
        int number = 0;
        foreach (var mod in Array(item, part))
        {
            var tier = mod is JsonObject
                ? Array(mod, "mods").Select(m => m["tier"]?.GetValue<string>() ?? "")
                : number < hashes.Count && hashes[number] is JsonArray { Count: > 1 } hash && hash[1] is JsonArray which
                    ? which.Select(w => w!.GetValue<int>()).Where(w => w < tiers.Count).Select(w => tiers[w]) : [];
            number++;
            var own = new[] { "fractured", "desecrated", "crafted" }.FirstOrDefault(k => mod is JsonObject && mod["flags"]?[k] is JsonValue v && v.TryGetValue(out bool yes) && yes) ?? kind;
            yield return new([new(Description(mod))], own, string.Join(" + ", tier.Where(t => t != "")));
        }
    }
}

/// Draws the card of the offer under the mouse, beside the price check.
partial class PriceView
{
    private const float CardWidth = 590, CardGap = 8;
    private static readonly Color Value = Rgb(0xf0ece2), Prefix = Rgb(0xff9c8c), Suffix = Rgb(0x8fd3ea);

    private static Color Ink(int number) => number switch
    {
        -1 => Pale, 1 => On, 2 => Rgb(0xff5a4a), 4 => Rgb(0xff7a55), 5 => Rgb(0x72b0ea), 6 => Rgb(0xffd84a), 7 => Rgb(0xe04aa8), _ => Value,
    };

    private static Color OfKind(string kind) => kind switch
    {
        "enchant" or "rune" or "crafted" => Rgb(0xb8b8ff), "fractured" => Rgb(0xd2b86e), "desecrated" => Rgb(0xa8d05c), "implicit" => On, _ => Value,
    };

    /// Gives back its height. Draws nothing on a picture of one pixel, which is for measuring.
    private float DrawCard(Graphics g, Listing o, OfferCard card, float height)
    {
        const float Pad = 16, Size = 19, High = 24, Left = 128, Right = CardWidth - Pad;
        Prepare(g, Scale);
        if (height > 0)
        {
            using var back = new SolidBrush(Color.FromArgb(246, 14, 12, 10));
            using var edge = new Pen(Rgb(0x6b5630), 2);
            g.FillRectangle(back, 0, 0, CardWidth, height);
            g.DrawRectangle(edge, 1, 1, CardWidth - 2, height - 2);
        }
        float RightText(string text, float size, Color ink, float middle) => Text(g, text, size, ink, Right - Width(g, text, size), middle);
        void Between(ref float y)
        {
            using var pen = new Pen(Rgb(0x51452f)) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dot };
            g.DrawLine(pen, Left, y + 5, Right, y + 5);
            y += 11;
        }

        float y = Pad;
        var age = $"listed {Age(DateTimeOffset.UtcNow - o.Since)} ago";
        float room = Right - Left - Width(g, age, 17) - 14;
        RightText(age, 17, Hint, y + 13);
        var title = card.Rarity switch { "Unique" => Unique, "Magic" => On, "Rare" => Gold, "Gem" => Gem, _ => Value };
        foreach (var line in new[] { card.Name, card.Base }.Where(t => t != ""))
        {
            float size = 23;
            while (size > 15 && Width(g, line, size) > room) size--;
            Text(g, line, size, title, Left, y + 13);
            y += 27;
        }

        // On the right of the properties. All damage is said only when it is of both sorts.
        var best = card.AtMaxQuality.Where(q => q.Name != "DPS" || card.AtMaxQuality.All(o => o.Name != "Physical DPS" || o.Value != q.Value)).ToList();
        float side = Pad + 32, sideWide = 0;
        if (best.Count > 0)
        {
            RightText("at max quality", 16, Quiet, side + 11);
            side += 21;
            foreach (var (name, value) in best)
            {
                var number = value.ToString("0.##", CultureInfo.InvariantCulture);
                float all = Width(g, name + "  ", 18) + Width(g, number, 18);
                Text(g, number, 18, On, Text(g, name + "  ", 18, Pale, Right - all, side + 12), side + 12);
                sideWide = Math.Max(sideWide, all + 16);
                side += 23;
            }
        }

        var asked = tab.Filters.Where(f => f.On).SelectMany(f => f.Counts.Keys).ToHashSet();
        var wanted = o.Item.Mods.SelectMany(m => m.Lines).Where(l => asked.Contains(l.Stat.Ref)).Select(l => l.Line).ToHashSet();
        for (int i = 0; i < card.Parts.Count; i++)
        {
            if (i > 0)
            {
                if (y < side) y = side;
                Between(ref y);
            }
            foreach (var line in card.Parts[i])
            {
                float wide = Right - Left - (line.Tier == "" ? 0 : Width(g, line.Tier, 17) + 12);
                if (line.Kind is null)
                {
                    float size = Size;
                    if (y < side) wide -= sideWide;
                    while (size > 14 && line.Pieces.Sum(p => Width(g, p.Text, size)) > wide) size--;
                    float x = Left;
                    foreach (var p in line.Pieces) x = Text(g, p.Text, size, Ink(p.Ink), x, y + High / 2);
                    y += High;
                    continue;
                }
                var lines = line.Plain.Split('\n').SelectMany(l => Wrap(g, l, Size, wide)).ToList();
                // What was searched for stands out.
                if (wanted.Contains(line.Plain) || line.Plain.Split('\n').Any(wanted.Contains))
                    using (var glow = new SolidBrush(Color.FromArgb(62, 180, 138, 66))) g.FillRectangle(glow, Left - 6, y, Right - Left + 12, lines.Count * High);
                if (line.Tier != "") RightText(line.Tier, 17, line.Tier[0] == 'P' ? Prefix : Suffix, y + High / 2);
                foreach (var text in lines) { Text(g, text, Size, OfKind(line.Kind), Left, y + High / 2); y += High; }
            }
        }
        if (y < side) y = side;

        Between(ref y);
        float end = Piece(g, (o.Price, Gold, 21f), Text(g, "Asking price ", 18, Pale, Left, y + 15), y + 15, c => c, 255);
        if (o.Times > 1) Text(g, $"  × {o.Times}", 18, Pale, end, y + 15);
        if (card.Fee > 0) RightText($"fee {card.Fee.ToString("N0", CultureInfo.InvariantCulture)} gold", 17, Hint, y + 15);
        y += 30;
        if (o.Seller != "") { Text(g, o.Seller, 17, Hint, Text(g, "Seller ", 17, Quiet, Left, y + 11), y + 11); y += 24; }

        if (height > 0 && ItemPictures.Get(o.Icon) is { } picture)
        {
            float tall = Math.Min(230, height - 2 * Pad), fit = Math.Min(96f / picture.Width, tall / picture.Height);
            DrawPicture(g, picture, Pad + 48, Pad + picture.Height * fit / 2, 96, tall, 255);
        }
        return Math.Max(y + Pad - 6, 130);
    }

    /// The price check with the card next to it, on the side that has room. `corner` is where the price check is in the game
    /// and becomes where the whole picture is. A card on the left keeps its room when there is none, so that nothing moves
    /// under the mouse.
    private Bitmap WithCard(Bitmap panel, ref Point corner)
    {
        int wide = (int)MathF.Ceiling(CardWidth * Scale), gap = (int)MathF.Ceiling(CardGap * Scale);
        int leftRoom = corner.X, rightRoom = Game.Width - corner.X - panel.Width;
        bool onLeft = rightRoom < wide + gap && leftRoom > rightRoom;
        var card = Pointed?.Card;
        Origin = Point.Empty;
        if (stage != Stage.Done || result!.Offers.Count == 0 || (card is null && !onLeft)) return panel;

        // Where there is not enough room it covers the edge of the price check.
        int start = onLeft ? Math.Min(wide + gap, leftRoom) : 0, at = onLeft ? 0 : Math.Min(panel.Width + gap, Game.Width - corner.X - wide), top = 0, high = 0;
        if (card is not null)
        {
            using (var none = new Bitmap(1, 1))
            using (var g = Graphics.FromImage(none)) high = (int)MathF.Ceiling(DrawCard(g, Pointed!, card, 0) * Scale);
            var row = Spots.First(s => s.Offer == Offer).Area;
            int lowest = Math.Max(panel.Height, Math.Min(Game.Height - corner.Y, high));
            top = Math.Clamp((int)((row.Y + row.Height / 2) * Scale) - high / 2, 0, lowest - high);
        }
        var whole = new Bitmap(Math.Max(start + panel.Width, at + wide), Math.Max(panel.Height, top + high), PixelFormat.Format32bppPArgb);
        using (panel)
        using (var g = Graphics.FromImage(whole))
        {
            g.DrawImage(panel, new Rectangle(start, 0, panel.Width, panel.Height));
            if (card is not null)
            {
                using var picture = new Bitmap(wide, high, PixelFormat.Format32bppPArgb);
                using (var own = Graphics.FromImage(picture)) DrawCard(own, Pointed!, card, high / Scale);
                g.DrawImage(picture, new Rectangle(at, top, wide, high));
            }
        }
        Origin = new(start, 0);
        corner.X -= start;
        return whole;
    }
}
