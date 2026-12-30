using System.Drawing.Imaging;
using System.Text.Json;

namespace PoETool;

/// Something the player put off at a ritual. Names as in RitualItem.
class Deferred
{
    public string[] Names { get; set; } = [];
    public bool Unique { get; set; }
    public string League { get; set; } = "";
    public DateTimeOffset Since { get; set; }

    /// Where it is in the ritual that is open, if it is there.
    internal Rectangle? Here;
    /// It was here and is gone: only the player knows whether it was bought or put off.
    internal DateTimeOffset? Asked;
    /// The player took it off while it was here, so it stays off until the window is closed.
    internal bool IsOff;
}

/// What the player deferred, kept in deferred.json next to the program and nowhere else.
class DeferredList(string? path)
{
    /// How long to ask about an item that left.
    private static readonly TimeSpan Ask = TimeSpan.FromMinutes(2);

    private List<Deferred> all = [];

    public static DeferredList Load()
    {
        var path = Path.Combine(Installation.Home, "deferred.json");
        var list = new DeferredList(path);
        try { if (File.Exists(path)) list.all = JsonSerializer.Deserialize<List<Deferred>>(File.ReadAllText(path)) ?? []; }
        catch (Exception e) when (e is JsonException or IOException) { }
        return list;
    }

    public List<Deferred> Of(string league) => [.. all.Where(d => d.League == league && !d.IsOff)];

    /// Looks for the deferred ones in the ritual that is open. True when the list looks different now.
    public bool Update(IEnumerable<RitualItem> items, string league)
    {
        bool changed = all.RemoveAll(d => d.Asked is { } at && DateTimeOffset.UtcNow - at > Ask) > 0, kept = changed;
        var marked = items.Where(i => i.IsDeferred).ToList();
        foreach (var d in all.Where(d => d.Here is { } cells && !marked.Any(m => m.Cells == cells && IsSame(d, m)))) (d.Here, changed) = (null, true);
        foreach (var item in marked)
        {
            if (all.Any(d => d.Here == item.Cells)) continue;
            // Something that just left can be back in another place.
            var match = all.Where(d => d.Here is null && d.League == league && IsSame(d, item)).OrderBy(d => d.Names.Length).FirstOrDefault();
            if (match is null) all.Add(match = new() { Names = item.Names, Unique = item.Unique, League = league, Since = DateTimeOffset.UtcNow });
            // In grey it can be several, but not one that it was not before.
            match.Names = [.. match.Names.Intersect(item.Names)];
            (match.Here, match.Asked, changed, kept) = (item.Cells, null, true, true);
        }
        if (kept) Save();
        return changed;
    }

    private static bool IsSame(Deferred d, RitualItem item) => d.Unique == item.Unique && d.Names.Intersect(item.Names).Any();

    /// Something worth a price left the ritual.
    public bool Left(RitualItem item, string league)
    {
        var known = all.FirstOrDefault(d => d.League == league && d.Asked is null && item.IsDeferred && (d.Here == item.Cells || d.Here is null) && IsSame(d, item));
        if (known is null) all.Add(known = new() { Names = item.Names, Unique = item.Unique, League = league, Since = DateTimeOffset.UtcNow });
        (known.Here, known.Asked) = (null, DateTimeOffset.UtcNow);
        Save();
        return true;
    }

    public void Keep(Deferred d) { d.Asked = null; Save(); }
    public void Remove(Deferred d) { if (d.Here is null) all.Remove(d); else d.IsOff = true; Save(); }

    /// The window was closed.
    public void Close() { all.RemoveAll(d => d.IsOff); foreach (var d in all) d.Here = null; }

    /// What it still asks about is not kept.
    private void Save()
    {
        if (path is null) return;
        try { File.WriteAllText(path, JsonSerializer.Serialize(all.Where(d => d.Asked is null && !d.IsOff), new JsonSerializerOptions { WriteIndented = true })); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}

/// The list of what was deferred, beside the ritual. A click takes one off, or keeps one that left.
class DeferredView : PanelView
{
    private const float Side = 12, Row = 27, Head = 42, Bottom = 1190, Inventory = 885, Letters = 17;
    private const int Most = 9;
    private static readonly Color Ink = Rgb(0xf3e6c4), Faint = Rgb(0x8f897c), Amber = Rgb(0xffb23e);

    private readonly Prices prices;
    private readonly Rates rates;
    private readonly DeferredList list;
    private readonly float left;

    /// `corner`: where the ritual's grid starts in the game, in pixels.
    public DeferredView(Size game, CurrencyPictures logos, string font, Prices prices, DeferredList list, PointF corner) : base(game, logos, font)
    {
        (this.prices, this.list, rates) = (prices, list, Rates.From(prices));
        left = corner.X / Scale + RitualSpot.Across * RitualSpot.Cell + 58;
        // Beside the inventory when that is open, else as wide as it likes.
        float room = game.Width / Scale - Inventory - left;
        PanelWidth = Math.Clamp((room < 220 ? game.Width / Scale - left : room) - 10, 220, 340);
    }

    public bool IsEmpty => list.Of(prices.League).Count == 0;
    public override bool IsMoving => false;
    public override Task Search() => Task.CompletedTask;

    private RitualPrice? PriceOf(Deferred d) => RitualPrice.Of(new(d.Names, d.Unique, default, 1), prices);
    /// When it can be several, the least of them is certain.
    private double Certain(Deferred d) => PriceOf(d)?.Least ?? 0;

    public override Bitmap Draw(double time, out Point corner)
    {
        var all = list.Of(prices.League);
        var kept = all.Where(d => d.Asked is null).OrderByDescending(d => d.Here is not null).ThenByDescending(d => PriceOf(d)?.Most ?? 0).ToList();
        var asked = all.Where(d => d.Asked is not null).ToList();
        int rows = Math.Min(kept.Count, Most);
        float high = Head + rows * Row + (kept.Count > rows ? Row : 0) + (asked.Count > 0 ? 34 + asked.Count * Row : 0) + 12;
        corner = new((int)(left * Scale), (int)((Bottom - high) * Scale));
        Spots.Clear();
        var picture = new Bitmap((int)MathF.Ceiling(PanelWidth * Scale), (int)MathF.Ceiling(high * Scale), PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(picture);
        Prepare(g, Scale);
        using (var back = new SolidBrush(Color.FromArgb(225, 0, 0, 0))) g.FillRectangle(back, 0, 2, PanelWidth, high - 4);
        Rule(g, -6);
        Rule(g, high - 10);
        Text(g, "Deferred", 21, Gold, Side, 24);
        if (kept.Sum(Certain) is > 0 and var sum)
        {
            object[] total = [(PriceTagsView.Short(PriceView.Worth(sum, rates)), Pale, 18f), .. kept.Any(d => PriceOf(d)?.Varies == true) ? new object[] { ("+", Pale, 18f) } : []];
            Right(g, total, PanelWidth - Side, 24);
        }
        float y = Head;
        foreach (var d in kept.Take(rows)) { Line(g, d, y, "x", () => list.Remove(d)); y += Row; }
        if (kept.Count > rows) { Text(g, $"and {kept.Count - rows} more", 16, Faint, Side, y + Row / 2); y += Row; }
        if (asked.Count == 0) return picture;
        using (var line = new Pen(Color.FromArgb(120, PanelView.Line))) g.DrawLine(line, Side, y + 5, PanelWidth - Side, y + 5);
        Text(g, "Did you defer this?", 16, Amber, Side, y + 20);
        y += 34;
        foreach (var d in asked) { Line(g, d, y, "yes", () => list.Keep(d)); y += Row; }
        return picture;
    }

    private void Line(Graphics g, Deferred d, float y, string button, Action click)
    {
        var id = "row" + (int)y;
        bool over = Hover == id, asking = d.Asked is not null;
        float middle = y + Row / 2, end = PanelWidth - Side;
        if (over) Glow(g, 0, y, PanelWidth, Row, 70);
        // For the ones that are in this ritual, the game's own gold.
        if (d.Here is not null) using (var gold = new SolidBrush(Gold)) g.FillPolygon(gold, new PointF[] { new(Side + 5, middle - 5), new(Side + 10, middle), new(Side + 5, middle + 5), new(Side, middle) });
        if (over || asking)
        {
            float wide = Width(g, button, Letters);
            Text(g, button, Letters, over ? Gold : Amber, end - wide, middle);
            end -= wide + 10;
        }
        if (PriceOf(d) is { } price)
        {
            bool unsure = price.Varies;
            end = Right(g, [.. unsure ? new object[] { ("to ", Amber, 14f) } : [], (PriceTagsView.Short(PriceView.Worth(price.Most, rates)), d.Here is null ? Pale : Ink, Letters)], end, middle) - 8;
        }
        string name = d.Names[0].Replace("Omen of the ", "").Replace("Omen of ", "") + (d.Names.Length > 1 ? " ?" : ""), whole = name;
        float start = Side + 16;
        while (name.Length > 4 && Width(g, name == whole ? name : name + "..", Letters) > end - start) name = name[..^1];
        Text(g, name == whole ? name : name.TrimEnd() + "..", Letters, d.Here is not null ? Gold : asking ? Faint : Ink, start, middle);
        Spots.Add(new(new(0, y, PanelWidth, Row), click, Id: id));
    }

    /// Gives back where it starts.
    private float Right(Graphics g, object[] pieces, float end, float middle)
    {
        float start = end - pieces.Sum(p => Measure(g, p)), x = start;
        foreach (var piece in pieces) x = Piece(g, piece, x, middle, c => c, 255);
        return start;
    }
}
