using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;

namespace PoETool;

/// The price check as a picture: the item's own tooltip with something to click on its lines, and a strip in the
/// same style underneath. It knows what is where, but has no window; that is PricePanel.
/// Sizes are for a Game 1440 pixels high.
partial class PriceView : PanelView
{
    private const float Narrowest = 600, RowHeight = 31, ListRow = 42;
    private const int MostRows = 8, FewListed = 10;
    /// How far the diamonds and the boxes are from the sides of the tooltip.
    private const float TickIn = 91, ChipIn = 45;

    private static readonly Color Tick = Rgb(0x75603a), On = Rgb(0x8f8fff), Off = Rgb(0x5d5d99), Unique = Rgb(0xe0813f), Better = Rgb(0x7fe07f), Worse = Rgb(0xff8a70);

    private enum Stage { Ready, Busy, Done, Changed, Failed }

    private readonly TradeData data;
    private TradeItem item;
    private List<TradePreset> presets;
    /// What an unidentified unique can turn out to be, with its price in exalted; empty when that is known.
    private readonly List<(UniqueKind Kind, double? Price)> choices = [];
    private UniqueKind? chosen;
    private readonly Rates rates;
    private readonly Point mouse;
    private readonly TooltipSpot? spot;
    private readonly Bitmap? tooltip;
    private readonly TradeSite site;
    private readonly string league;
    private readonly Prices prices;
    /// What a unique or a tablet usually goes for: today's price list at first, then poe.ninja's price of now.
    private GoodsPrice? usual;
    private bool usualAsked;
    private Economy? economy;
    private readonly float width, tooltipLeft, tooltipHeight;

    private TradePreset tab;
    private bool showHidden;
    private Stage stage;
    private SearchResult? result;
    private string message = "";
    private int waiting, first, shownRows;
    private CancellationTokenSource? search;
    /// Mostly one place each. Two when a modifier is on the item twice with others in between: the site only knows their sum.
    private readonly Dictionary<TradeFilter, List<(float Top, float Bottom, bool Joined)>> placed = [];

    /// The pictures of the items and currencies, which come after the results.
    public Task Pictures { get; private set; } = Task.CompletedTask;

    public override bool IsMoving => stage == Stage.Busy;

    /// `screen` is the game's picture with the item on it, `spot` where; without one there is only the strip.
    public PriceView(TradeItem item, TradeData data, Bitmap screen, TooltipSpot? spot, Point mouse, TradeSite site, CurrencyPictures logos, Prices prices, string fontPath) : base(screen.Size, logos, fontPath)
    {
        (this.item, this.data, this.spot, this.mouse, this.site, league, rates) = (item, data, spot, mouse, site, prices.League, Rates.From(prices));
        this.prices = prices;
        presets = TradePreset.For(item, data);
        tab = presets[0];
        FindUsual();
        if (spot is not null)
        {
            tooltip = screen.Clone(spot.Area, PixelFormat.Format32bppPArgb);
            width = Math.Max(Narrowest, spot.Area.Width / Scale);
            tooltipLeft = (width - spot.Area.Width / Scale) / 2;
            tooltipHeight = spot.Area.Height / Scale;
        }
        else (width, tooltipHeight) = (700, 0);
        PanelWidth = width;
        if (item is { IsUnique: true, Unidentified: true }) FindChoices(prices);
        Place();
    }

    // ---- What a unique or a tablet usually goes for.

    private void FindUsual()
    {
        (usual, usualAsked) = (null, false);
        if ((prices.Uniques.GetValueOrDefault(item.WrittenBase) ?? []).FirstOrDefault(u => u[0].GetString() == item.Name) is { } known)
            usual = new(known[1].GetDouble(), rates.Chaos, rates.Divine, null, 0, prices.Date.UtcDateTime);
    }

    /// These are all that poe.ninja has besides what is traded by the stack.
    private bool HasUsual => item.IsUnique ? !item.Unidentified || chosen is not null : item.IsTablet;

    /// Asks poe.ninja, not the trade site, so it needs no click.
    public async Task Follow(Economy economy)
    {
        this.economy = economy;
        var mine = item;
        if (!HasUsual) return;
        await Logos.Load(Rates.Names);
        Change();
        var now = await economy.Now(mine, league);
        if (item != mine) return;
        (usual, usualAsked) = (now ?? usual, true);
        Change();
    }

    private float DrawUsual(Graphics g, float y)
    {
        if (!HasUsual) return y;
        // The line is there from the start, so that nothing moves down under the mouse.
        var words = new List<object> { (usual is null ? usualAsked ? "No price from poe.ninja" : "poe.ninja ..." : item.IsUnique ? "poe.ninja " : $"poe.ninja, any {item.Rarity.ToLowerInvariant()} one ", Hint, 19f) };
        if (usual is { } u) words.Add((Worth(u.Exalted, rates with { Chaos = u.Chaos > 0 ? u.Chaos : rates.Chaos, Divine = u.Divine }), Pale, 19f));
        if (usual?.Week is { } week) words.Add((" · " + week, usual.Change > 0 ? Rising : Pale, 19f));
        float x = (width - words.Sum(w => Measure(g, w))) / 2;
        foreach (var w in words) x = Piece(g, w, x, y + 14, c => c, 255);
        return y + 33;
    }

    // ---- Which unique an unidentified one is.

    private void FindChoices(Prices prices)
    {
        var worth = (prices.Uniques.GetValueOrDefault(item.Base) ?? []).GroupBy(u => u[0].GetString()!).ToDictionary(g => g.Key, g => g.Max(u => u[1].GetDouble()));
        // The newest ones can be on sale before the trade data has them.
        choices.AddRange((data.Uniques.GetValueOrDefault(item.Base) ?? []).Concat(worth.Keys.Select(n => new UniqueKind(n))).DistinctBy(k => k.Name)
            .Select(k => (k, worth.TryGetValue(k.Name, out double price) ? price : (double?)null)).OrderByDescending(c => c.Item2 ?? -1));
        if (choices.Count == 1) Choose(choices[0].Kind);
        Pictures = LoadChoices();
    }

    private async Task LoadChoices()
    {
        await Task.WhenAll(Logos.Load(Rates.Names), ItemPictures.Load(choices.Select(c => c.Kind.Icon)));
        Change();
    }

    private void Choose(UniqueKind? kind)
    {
        search?.Cancel();
        (chosen, stage, result, first, Offer) = (kind, Stage.Ready, null, 0, -1);
        if (kind is null) return;
        item = item.As(kind);
        presets = TradePreset.For(item, data);
        tab = presets[0];
        FindUsual();
        if (economy is not null) _ = Follow(economy);
        Place();
    }

    private bool IsChoosing => choices.Count > 1 && chosen is null;

    private float DrawChoices(Graphics g, float y)
    {
        const float High = 62;
        Centred(g, "Which one is it? Click to look it up", 19, Hint, y + 16);
        y += 34;
        int columns = choices.Count > 12 ? 3 : 2;
        float wide = (width - 24) / columns;
        for (int i = 0; i < choices.Count; i++)
        {
            var (kind, price) = choices[i];
            // The last one of an odd number is in the middle.
            float x = 12 + (i % columns) * wide + (i == choices.Count - 1 && columns == 2 && i % 2 == 0 ? wide / 2 : 0), top = y + i / columns * High;
            var id = "u" + kind.Name;
            if (Hover == id) Glow(g, x, top, wide, High, 76);
            if (ItemPictures.Get(kind.Icon) is { } picture) DrawPicture(g, picture, x + 34, top + High / 2, 52, High - 8, 255);
            float size = 21;
            while (size > 14 && Width(g, kind.Name, size) > wide - 72) size--;
            Text(g, kind.Name, size, Hover == id ? Rgb(0xffa35c) : Unique, x + 68, top + 21);
            if (price is { } p) Piece(g, (Worth(p, rates), Pale, 19f), x + 68, top + 44, c => c, 255);
            else Text(g, "no price known", 16, Quiet, x + 68, top + 44);
            Spots.Add(new(new(x, top, wide, High), () => { Choose(kind); _ = Search(); }, Id: id));
        }
        return y + (choices.Count + columns - 1) / columns * High + 6;
    }

    /// The one that was chosen; a click goes back to the others.
    private float DrawChosen(Graphics g, float y)
    {
        var picture = ItemPictures.Get(chosen!.Icon);
        float w = Width(g, chosen.Name, 25), x = (width - w - 62) / 2;
        if (picture is not null) DrawPicture(g, picture, x + 26, y + 30, 52, 54, 255);
        Text(g, chosen.Name, 25, Hover == "chosen" ? Rgb(0xffa35c) : Unique, x + 62, y + 30);
        if (choices.Count > 1) Spots.Add(new(new(x, y, w + 62, 60), () => Choose(null), Id: "chosen"));
        return y + 62;
    }

    // ---- What happens.

    private void Show(TradePreset other)
    {
        if (other == tab) return;
        search?.Cancel();
        (tab, stage, result, first, Offer) = (other, Stage.Ready, null, 0, -1);
        Place();
    }

    /// The results are for something else now. It never searches by itself.
    private void Touch()
    {
        search?.Cancel();
        stage = result is null ? Stage.Ready : Stage.Changed;
        Offer = -1;
    }

    public override async Task Search()
    {
        if (stage is Stage.Busy or Stage.Done || IsChoosing) return;
        search?.Cancel();
        var mine = search = new CancellationTokenSource();
        (stage, waiting, Offer) = (Stage.Busy, 0, -1);
        Change();
        try
        {
            var found = await site.Search(tab, league, left => { if (search == mine) { waiting = left; Change(); } }, Take, mine.Token);
            if (result != found) Take(found);
        }
        catch (OperationCanceledException) { return; }
        catch (Exception e)
        {
            if (search != mine || mine.IsCancellationRequested) return;
            (stage, message, result) = (Stage.Failed, e is TradeSiteException ? e.Message : "The trade site gave an answer PoETool does not understand.", null);
        }
        Change();

        // More offers go behind the ones that are shown already.
        void Take(SearchResult found)
        {
            if (search != mine || mine.IsCancellationRequested) return;
            if (stage != Stage.Done) first = 0;
            (result, stage) = (found, Stage.Done);
            Pictures = LoadPictures(found);
            Change();
        }
    }

    private async Task LoadPictures(SearchResult found)
    {
        await Task.WhenAll(Logos.Load(found.Offers.Select(o => o.Currency)), ItemPictures.Load(found.Offers.Select(o => o.Icon)));
        if (result == found) Change();
    }

    private void OpenSite() => Open(TradeSite.Page(league, tab.Request(), stage == Stage.Done ? result?.Id : null));

    // ---- Which filters go on the item's own lines.

    private static readonly Dictionary<string, string> PropertyOf = new()
    {
        ["item.armour"] = "Armour", ["item.evasion"] = "Evasion Rating", ["item.shield"] = "Energy Shield", ["item.ward"] = "Runic Ward", ["item.block"] = "Block chance",
        ["item.crit"] = "Critical Hit Chance", ["item.aps"] = "Attacks per Second", ["item.reload"] = "Reload Time", ["item.spirit"] = "Spirit",
        ["item.map_bonus"] = "Waystone Drop Chance", ["item.map_iir"] = "Item Rarity", ["item.map_packsize"] = "Pack Size", ["item.map_rare_monsters"] = "Monster Rarity",
        ["item.map_magic_monsters"] = "Monster Effectiveness", ["item.map_revives"] = "Revives Available",
    };

    /// A filter goes on the item when no other filter is on its lines, once for lines next to each other. The rest get
    /// a line of their own underneath, and so do totals of several modifiers, which would be in the way of those.
    private void Place()
    {
        placed.Clear();
        if (spot is null) return;
        var lines = spot.Lines.Select(l => (l.Key, Top: (l.Value.Top - spot.Area.Y) / Scale, Bottom: (l.Value.Bottom - spot.Area.Y) / Scale)).OrderBy(l => l.Top).ToList();
        foreach (var f in tab.Filters.OrderBy(f => !f.Hidden ? 0 : f.Extra ? 1 : 2).ThenByDescending(f => f.On))
        {
            var keys = PropertyOf.TryGetValue(f.Ids[0], out var name) ? [name] : f.Kind is "property" or "empty" or "not" ? [] : f.Sources.Select(s => (object)s.Line).ToList();
            if (keys.Count == 0 || (f.Kind == "pseudo" && keys.Count > 1)) continue;
            bool Is(object key) => keys.Any(k => k is string a ? key is string b && a == b : ReferenceEquals(k, key));
            var mine = lines.Where(l => Is(l.Key)).ToList();
            if (mine.Count != keys.Count) continue;
            bool together = !lines.Any(l => !Is(l.Key) && l.Top > mine[0].Top && l.Bottom < mine[^1].Bottom) && !mine.Zip(mine.Skip(1)).Any(p => p.Second.Top - p.First.Bottom > 36);
            var places = (together ? [(mine[0].Top, mine[^1].Bottom)] : mine.Select(l => (l.Top, l.Bottom)).ToList()).Select(l =>
            {
                float middle = (l.Top + l.Bottom) / 2, half = Math.Max((l.Bottom - l.Top) / 2, 11);
                return (Top: middle - half, Bottom: middle + half, Joined: mine.Count > 1);
            }).ToList();
            if (placed.Values.SelectMany(p => p).Any(p => places.Any(q => p.Top < q.Bottom - 4 && p.Bottom > q.Top + 4))) continue;
            placed[f] = places;
        }
    }

    /// For tests: the modifiers without a diamond of their own.
    public IEnumerable<string> BareLines => spot is null ? [] : item.Mods.SelectMany(m => m.Lines).Where(l => spot.Lines.ContainsKey(l) && !placed.Keys.Any(f => f.Sources.Any(s => ReferenceEquals(s.Line, l))))
        .Select(l => l.Line).Concat(item.Unknown.Select(u => "not known: " + u));

    // ---- The picture.

    /// Draws everything as it is now. `corner` is where it goes in the Game.
    public override Bitmap Draw(double time, out Point corner)
    {
        int rows = Math.Min(MostRows, result?.Offers.Count ?? 0);
        float height;
        using (var none = new Bitmap(1, 1))
        using (var g = Graphics.FromImage(none))
            while (true)
            {
                height = Compose(g, time, rows);
                if (height * Scale <= Game.Height || rows <= 3) break;
                rows--;
            }
        var picture = new Bitmap((int)MathF.Ceiling(width * Scale), (int)MathF.Ceiling(height * Scale), PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(picture))
        {
            if (tooltip is not null) g.DrawImage(tooltip, new Rectangle((int)(tooltipLeft * Scale), 0, tooltip.Width, tooltip.Height));
            Compose(g, time, rows);
        }
        var start = spot is not null ? new PointF(spot.Area.X - tooltipLeft * Scale, spot.Area.Y) : new(mouse.X - picture.Width / 2f, Game.Height * 0.25f);
        corner = new((int)Math.Clamp(start.X, 0, Math.Max(0, Game.Width - picture.Width)), (int)Math.Clamp(start.Y, 0, Math.Max(0, Game.Height - picture.Height)));
        shownRows = rows;
        return WithCard(picture, ref corner);
    }

    private float Compose(Graphics g, double time, int rows)
    {
        Prepare(g, Scale);
        Spots.Clear();
        // The strip is behind everything, so its height has to be known: the first round only measures.
        if (g.VisibleClipBounds.Width * Scale > 2)
            using (var back = new SolidBrush(Color.FromArgb(232, 0, 0, 0))) g.FillRectangle(back, 0, tooltipHeight, width, 5000);

        // Everything on the item is behind the strip's own Spots, so a click on nothing does nothing.
        float y = tooltipHeight;
        if (spot is not null)
        {
            float edge = tooltipLeft + spot.Area.Width / Scale;
            Spots.Add(new(new(edge - 34, 0, 34, 34), () => Close()));
            if (!IsChoosing) foreach (var (f, places) in placed) foreach (var p in places) DrawOnItem(g, f, p.Top, p.Bottom, p.Joined, places.Count == 1 && p.Joined, tooltipLeft, edge);
        }
        else
        {
            y += 14;
            foreach (var line in new[] { chosen is null ? item.Name : "", item.Base }.Where(t => t != "").Distinct()) { Centred(g, line, 27, item.IsUnique ? Unique : Gold, y + 15); y += 31; }
        }

        if (IsChoosing) return DrawBottom(g, DrawChoices(g, y));
        if (chosen is not null) y = DrawChosen(g, y);

        var here = tab.Filters.Where(f => !f.Hidden && !placed.ContainsKey(f)).ToList();
        var hidden = tab.Filters.Where(f => f.Hidden && f.Kind != "not" && !placed.ContainsKey(f)).ToList();
        if (here.Count > 0 || hidden.Count > 0) y += 4;
        foreach (var f in here) { DrawRow(g, f, y); y += RowHeight; }
        if (hidden.Count > 0)
        {
            if (showHidden) foreach (var f in hidden) { DrawRow(g, f, y); y += RowHeight; }
            Centred(g, showHidden ? "Show less" : $"{hidden.Count} more to search for", 18, Hover == "more" ? Rgb(0xcfc4ab) : Hint, y + 12);
            Spots.Add(new(new(width / 2 - 120, y, 240, 25), () => showHidden = !showHidden, Id: "more"));
            y += 25;
        }

        y = Rule(g, y);
        y = DrawTabs(g, y);
        y = DrawTerms(g, y + 7);
        y = Rule(g, y);
        y = DrawUsual(g, y);
        y = DrawResults(g, y, time, rows);
        return DrawEnd(g, y, OpenSite);
    }

    private void DrawOnItem(Graphics g, TradeFilter f, float top, float bottom, bool joined, bool bracket, float left, float right)
    {
        float middle = (top + bottom) / 2;
        var id = "f" + tab.Filters.IndexOf(f);
        if (Hover == id) Glow(g, left + TickIn - 14, top - 4, right - left - TickIn - ChipIn + 18, bottom - top + 8, 56);
        DrawTick(g, left + TickIn, middle, 17, f.On);
        if (bracket)
        {
            using var pen = new Pen(f.On ? LineBright : Tick, 2);
            float x = left + TickIn + 19;
            g.DrawLines(pen, (PointF[])[new(x + 8, top + 2), new(x, top + 2), new(x, bottom - 2), new(x + 8, bottom - 2)]);
        }
        DrawChip(g, f, joined, right - ChipIn, middle);
        Spots.Add(Own(f, new(left + TickIn - 14, top - 4, right - left - TickIn - ChipIn + 18, bottom - top + 8), id));
        if (f.Either is null) return;
        float text = f.Sources.Select(s => spot!.Lines.TryGetValue(s.Line, out var box) ? (box.Left - spot.Area.X) / Scale + tooltipLeft : left).Min();
        DrawFractured(g, f, left, left + TickIn + (bracket ? 30 : 18), text, middle);
    }

    private void DrawRow(Graphics g, TradeFilter f, float y)
    {
        var id = "f" + tab.Filters.IndexOf(f);
        if (Hover == id) Glow(g, 0, y, width, RowHeight, 56);
        DrawTick(g, tooltipLeft + TickIn, y + RowHeight / 2, 17, f.On);
        // Long ones are made to fit between the diamond and the box.
        float size = 23, room = width - 2 * tooltipLeft - 2 * 112;
        while (size > 15 && Width(g, f.Text, size) > room) size--;
        Centred(g, f.Text, size, f.On ? On : Off, y + RowHeight / 2);
        DrawChip(g, f, false, width - tooltipLeft - ChipIn, y + RowHeight / 2);
        Spots.Add(Own(f, new(0, y, width, RowHeight), id));
        DrawFractured(g, f, tooltipLeft, tooltipLeft + TickIn + 18, (width - Width(g, f.Text, size)) / 2, y + RowHeight / 2);
    }

    /// The switch on a fractured modifier: lit when it has to be fractured on the others too. It goes between the diamond
    /// and the text, or before the diamond when the text is too long for that.
    private void DrawFractured(Graphics g, TradeFilter f, float edge, float left, float textLeft, float middle)
    {
        if (f.Either is null) return;
        const string Label = "Fractured";
        const float High = 23;
        float size = 17, room = textLeft - left - 8;
        while (size > 14 && Width(g, Label, size) + 12 > room) size--;
        if (Width(g, Label, size) + 12 > room) size = 13;
        float w = Width(g, Label, size) + 12;
        if (w > room) left = Math.Max(edge + 2, edge + TickIn - 19 - w);
        var box = new RectangleF(left, middle - High / 2, w, High);
        var id = "fractured" + tab.Filters.IndexOf(f);
        bool lit = f.On && f.MustBeFractured;
        using (var back = new SolidBrush(lit ? Rgb(0x33270f) : Color.FromArgb(242, 20, 17, 13))) g.FillRectangle(back, box);
        using (var pen = new Pen(lit ? LineBright : Hover == id ? Rgb(0x8f7341) : Rgb(0x463a25))) g.DrawRectangle(pen, box);
        Text(g, Label, size, lit ? Gold : Hover == id ? Rgb(0xcfc4ab) : Rgb(0x8a8272), box.X + 6, middle);
        Spots.Add(new(box, () =>
        {
            // Who asks for it wants the modifier too.
            if (lit) f.MustBeFractured = false; else f.On = f.MustBeFractured = true;
            Touch();
        }, Own(f, box, id).Wheel, Id: id));
    }

    private Spot Own(TradeFilter f, RectangleF area, string id) => new(area, () => { f.On = !f.On; Touch(); }, steps =>
    {
        if (!f.HasLimit) return;
        f.Change(steps);
        Touch();
    }, Id: id);

    /// The limit, or what the offer under the mouse has instead.
    private void DrawChip(Graphics g, TradeFilter f, bool joined, float right, float middle)
    {
        string unit = f.Text.Contains('%') ? "%" : "";
        string Number(double v) => v.ToString(f.Places == Decimals.None ? "0" : "0.##", CultureInfo.InvariantCulture) + unit;
        string text;
        Color ink = f.On ? Rgb(0xf3ead6) : Rgb(0x8a8272), border = f.On ? Rgb(0x8f7341) : Rgb(0x463a25), back = Color.FromArgb(242, 20, 17, 13);
        if (Pointed is { } o)
        {
            var value = o.ValueFor(f);
            text = value is not { } v ? "–" : f.HasLimit ? Number(v) : "yes";
            if (value is null) (ink, border) = (Rgb(0x8a8272), Rgb(0x463a25));
            else if (f.HasLimit && Math.Abs(value.Value - f.Value) >= (f.Places == Decimals.None ? 0.5 : 0.005))
                (ink, border, back) = value.Value > f.Value != f.LowerIsBetter ? (Better, Rgb(0x4c8f4c), Rgb(0x0c1a0c)) : (Worse, Rgb(0x96503f), Rgb(0x1f0e0a));
            else (ink, border) = (Color.White, Rgb(0x8a8a8a));
        }
        else if (!f.HasLimit) return;
        else text = f.Min is { } min ? f.Max is { } max ? min == max ? "= " + Number(min) : $"{Number(min)} to {Number(max)}" : (joined ? "Σ " : "≥ ") + Number(min) : "≤ " + Number(f.Max!.Value);

        float w = Math.Max(58, Width(g, text, 18) + 12), h = 25;
        var box = new RectangleF(right - w, middle - h / 2, w, h);
        using (var brush = new SolidBrush(back)) g.FillRectangle(brush, box);
        using (var pen = new Pen(border)) g.DrawRectangle(pen, box);
        Text(g, text, 18, ink, box.X + (w - Width(g, text, 18)) / 2, middle);
    }

    private Listing? Pointed => stage == Stage.Done && Offer >= 0 && Offer < result!.Offers.Count ? result.Offers[Offer] : null;

    private float DrawTabs(Graphics g, float y)
    {
        const float Between = 64;
        float x = (width - presets.Sum(p => Width(g, p.Name, 23)) - Between * (presets.Count - 1)) / 2;
        foreach (var p in presets)
        {
            float w = Width(g, p.Name, 23);
            var area = new RectangleF(x - 10, y, w + 20, 32);
            Text(g, p.Name, 23, p == tab ? Gold : Hover == p.Name ? Rgb(0xcfc4ab) : Quiet, x, y + 15);
            if (p == tab) using (var under = new SolidBrush(Rgb(0xb48a42))) g.FillRectangle(under, area.X, y + 31, area.Width, 2);
            if (presets.Count > 1) Spots.Add(new(area, () => Show(p), Id: p.Name));
            x += w + Between;
        }
        return y + 33;
    }

    private float DrawTerms(Graphics g, float y)
    {
        const float Size = 20, Before = 24, Between = 24, High = 30;
        var lines = new List<List<TradeTerm>> { new() };
        float used = 0;
        foreach (var t in tab.Terms)
        {
            float w = Before + Width(g, t.Shown, Size) + Between;
            if (used + w - Between > width - 40 && lines[^1].Count > 0) { lines.Add([]); used = 0; }
            lines[^1].Add(t);
            used += w;
        }
        foreach (var line in lines)
        {
            float x = (width - line.Sum(t => Before + Width(g, t.Shown, Size) + Between) + Between) / 2;
            foreach (var t in line)
            {
                float w = Before + Width(g, t.Shown, Size);
                // One with two answers is always asking for one of them.
                bool on = t.IsOn || t.HasOff;
                var id = "t" + t.Shown;
                DrawTick(g, x + 7, y + High / 2, 11, on);
                Text(g, t.Shown, Size, on ? Color.White : Hover == id ? Rgb(0xcfc4ab) : Rgb(0x8a857b), x + Before, y + High / 2);
                Spots.Add(new(new(x - 6, y, w + 12, High), () => { t.IsOn = !t.IsOn; Touch(); }, steps =>
                {
                    if (t.Wording is null) return;
                    (t.Number, t.IsOn) = (Math.Clamp(t.Number + steps, 1, 100), true);
                    Touch();
                }, Id: id));
                x += w + Between;
            }
            y += High;
        }
        return y;
    }

    // ---- The results.

    private float DrawResults(Graphics g, float y, double time, int rows)
    {
        if (stage == Stage.Busy)
        {
            DrawDots(g, y, time);
            y += 38;
            if (waiting > 0) { Centred(g, $"The trade site asks to wait {waiting} s", 17, Hint, y + 10); y += 24; }
            return y;
        }
        if (stage == Stage.Failed)
        {
            foreach (var line in Wrap(g, message, 18, width - 60)) { Centred(g, line, 18, Problem, y + 12); y += 24; }
            y += 6;
        }
        if (stage is not Stage.Done)
        {
            y = DrawButton(g, y, stage == Stage.Changed ? "Search again" : stage == Stage.Failed ? "Try again" : "Search");
            if (stage is not Stage.Changed) return y;
            y += 6;
        }
        var before = g.Save();
        int opacity = stage == Stage.Changed ? 90 : 255;
        Color Dim(Color c) => Color.FromArgb(c.A * opacity / 255, c);
        var offers = result!.Offers;
        if (offers.Count == 0)
        {
            Centred(g, "Nobody sells one like it", 22, Dim(Gold), y + 17);
            Centred(g, "Untick something, or lower a number with the mouse wheel", 17, Dim(Hint), y + 42);
            return y + 56;
        }

        // The summary: only the cheapest offers were looked at, so it does not claim to know the rest.
        var words = new List<object> { ("Cheapest ", Pale, 20f), (offers[0].Price, Gold, 25f) };
        if (result.Total < FewListed) words.Add(($" · few listed, so a rough guide · {result.Total} listed", Pale, 20f));
        else
        {
            var last = offers[Math.Min(9, offers.Count - 1)];
            if (offers.Count > 2)
            {
                bool same = offers[1].Currency == last.Currency;
                if (same && offers[1].Amount == last.Amount) words.AddRange([(" · next ones ", Pale, 20f), (last.Price, Pale, 20f)]);
                else words.AddRange([(" · next ones ", Pale, 20f), same ? (offers[1].Price.Shown, Pale, 20f) : (offers[1].Price, Pale, 20f), (" to ", Pale, 20f), (last.Price, Pale, 20f)]);
            }
            words.Add(($" · {(result.Total >= 10000 ? "over 10,000" : result.Total.ToString("N0", CultureInfo.InvariantCulture))} listed", Pale, 20f));
        }
        float at0 = (width - words.Sum(w => Measure(g, w))) / 2;
        foreach (var w in words) at0 = Piece(g, w, at0, y + 17, Dim, opacity);
        y += 37;

        first = Math.Clamp(first, 0, Math.Max(0, offers.Count - rows));
        for (int i = first; i < Math.Min(offers.Count, first + rows); i++, y += ListRow)
        {
            var o = offers[i];
            if (i % 2 == 0) using (var stripe = new SolidBrush(Color.FromArgb(8, 255, 255, 255))) g.FillRectangle(stripe, 0, y, width, ListRow);
            bool pointed = Pointed == o;
            if (pointed) Glow(g, 0, y, width, ListRow, 76);
            var ink = Dim(pointed ? Rgb(0xe8dfcc) : Pale);
            float middle = y + ListRow / 2, priceEnd = width * 0.27f;
            if (ItemPictures.Get(o.Icon) is { } icon) DrawItem(g, icon, 52, middle, 72, ListRow - 4, opacity);
            Piece(g, (o.Price, o.Currency == "divine" ? Rgb(0x9fd4ff) : Rgb(0xecd096), 22f), priceEnd - Width(g, o.Price.Shown, 22), middle, Dim, opacity);
            if (o.Times > 1) Text(g, "× " + o.Times, 20, ink, priceEnd + 46, middle);
            float level = Text(g, "Level ", 20, Dim(Quiet), width * 0.49f, middle);
            Text(g, o.Item.ItemLevel.ToString(), 20, ink, level, middle);
            var (age, ago) = (Age(DateTimeOffset.UtcNow - o.Since), " ago");
            float x = width - 24 - Width(g, age + ago, 20);
            Text(g, ago, 20, Dim(Quiet), Text(g, age, 20, ink, x, middle), middle);
            Spots.Add(new(new(0, y, width, ListRow), null, Scroll, stage == Stage.Done ? i : -1));
        }
        if (offers.Count > rows)
        {
            float all = rows * ListRow, top = y - all, bar = all * rows / offers.Count;
            using var brush = new SolidBrush(Dim(Tick));
            g.FillRectangle(brush, width - 8, top + (all - bar) * first / (offers.Count - rows), 4, bar);
        }

        if (stage == Stage.Done)
        {
            Centred(g, "Point at one to see all of it, and its rolls on your item", 18, Hint, y + 14);
            y += 26;
        }
        g.Restore(before);
        return y;
    }

    /// The mouse stays where it is, so it is on another offer afterwards.
    private void Scroll(int steps)
    {
        int before = first;
        first = Math.Clamp(first - steps, 0, Math.Max(0, result!.Offers.Count - shownRows));
        if (Offer >= 0) Offer += first - before;
    }

    private static string Age(TimeSpan age) => age.TotalMinutes < 60 ? $"{Math.Max(1, (int)age.TotalMinutes)} min" : age.TotalHours < 24 ? $"{(int)age.TotalHours} h" : $"{(int)age.TotalDays} d";

    private static void DrawTick(Graphics g, float x, float y, float size, bool on)
    {
        float r = size * 0.7f;
        PointF[] Diamond(float r) => [new(x, y - r), new(x + r, y), new(x, y + r), new(x - r, y)];
        if (on)
            for (int i = 3; i > 0; i--)
                using (var glow = new SolidBrush(Color.FromArgb(28, 255, 190, 80))) g.FillPolygon(glow, Diamond(r + i * size * 0.16f));
        using (var rim = new SolidBrush(Color.FromArgb(200, 0, 0, 0))) g.FillPolygon(rim, Diamond(r + 1.6f));
        if (on)
        {
            using var shape = new GraphicsPath();
            shape.AddPolygon(Diamond(r));
            using var fill = new PathGradientBrush(shape) { CenterColor = Rgb(0xffe9a6), SurroundColors = [Rgb(0xc98f2b)] };
            g.FillPath(fill, shape);
        }
        else using (var fill = new SolidBrush(Rgb(0x0b0907))) g.FillPolygon(fill, Diamond(r));
        using var border = new Pen(on ? LineBright : Tick, size > 14 ? 2 : 1.5f);
        g.DrawPolygon(border, Diamond(r - 1));
    }

    public override void Dispose()
    {
        search?.Cancel();
        tooltip?.Dispose();
        base.Dispose();
    }
}
