using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace PoETool;

/// The price check as a picture: the item's own tooltip with something to click on its lines, and a strip in the
/// same style underneath. It knows what is where, but has no window; that is PricePanel.
/// Sizes are for a Game 1440 pixels high.
partial class PriceView : PanelView
{
    private const float Narrowest = 600, RowHeight = 31, ListRow = 42;
    private const int MostHidden = 6;
    private const int MostRows = 8, FewListed = 10;
    /// How far the diamonds and the boxes are from the sides of the tooltip.
    private const float TickIn = 91, ChipIn = 45;
    /// How much of the frame with the name its ends take, with the pin.
    private const float FrameEnd = 32;
    /// Where its ends are cut off on this tooltip, left and right.
    private (int, int)? ends;

    private static readonly Color Tick = Rgb(0x75603a), On = Rgb(0x8f8fff), Off = Rgb(0x5d5d99), Unique = Rgb(0xe0813f), Gem = Rgb(0x1ba29b), Better = Rgb(0x7fe07f), Worse = Rgb(0xff8a70);

    private enum Stage { Ready, Busy, Done, Changed, Failed }

    private readonly TradeData data;
    private TradeItem item;
    private List<TradePreset> presets
    {
        get;
        [MemberNotNull(nameof(presets))]
        set { field = value; foreach (var p in value) p.Price = price; }
    }
    /// The same for every tab, and it stays when those are made anew.
    private readonly PriceLimit price = new();
    private bool pricesOpen;
    /// What an unidentified unique can turn out to be, with its price in exalted; empty when that is known.
    private readonly List<(UniqueKind Kind, double? Price)> choices = [];
    private UniqueKind? chosen;
    private readonly Rates rates;
    private readonly Point mouse;
    private readonly TooltipSpot? spot;
    private Bitmap? tooltip;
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
    /// The search was too big without a login.
    private bool needsLogin;
    private CancellationTokenSource? search;
    /// Mostly one place each. Two when a modifier is on the item twice with others in between: the site only knows their sum.
    private readonly Dictionary<TradeFilter, List<(float Top, float Bottom, bool Joined)>> placed = [];

    /// Whether an offer's button goes to the hideout by itself, or to the offer in the browser.
    public bool Travels { get; init; }

    /// The pictures of the items and currencies, which come after the results.
    public Task Pictures { get; private set; } = Task.CompletedTask;

    /// Whether this is a timeless jewel that PoETool can tell more about.
    public bool IsTimeless { get; init; }
    /// For a search for the best numbers of one, instead of an item.
    private readonly JewelSearch? jewels;

    public override bool IsMoving => stage == Stage.Busy;

    /// `screen` is the game's picture with the item on it, `spot` where; without one there is only the strip.
    public PriceView(TradeItem item, TradeData data, Bitmap screen, TooltipSpot? spot, Point mouse, TradeSite site, CurrencyPictures logos, Prices prices, string fontPath, JewelSearch? jewels = null) : base(screen.Size, logos, fontPath)
    {
        (this.item, this.data, this.spot, this.mouse, this.site, league, rates) = (item, data, spot, mouse, site, prices.League, Rates.From(prices));
        this.prices = prices;
        this.jewels = jewels;
        if (jewels is not null) (tab, presets) = (jewels.Start(site.Login is { IsOn: true }), jewels.Presets);
        else
        {
            presets = TradePreset.For(item, data);
            tab = presets[0];
        }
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

    /// The underlined words on the tooltip, in its own pixels.
    private List<(RectangleF Area, string Id)> keywords = [];

    public void Explain(Keywords known)
    {
        if (tooltip is null) return;
        using var none = new Bitmap(1, 1);
        using var g = Graphics.FromImage(none);
        Prepare(g, 1);
        keywords = known.Find(tooltip, spot!, item, text => Width(g, text, 24));
    }

    /// For tests.
    public IEnumerable<string> Explained => keywords.Select(k => $"{k.Area} {k.Id}");

    public RectangleF AreaOf(string id) => keywords.First(k => k.Id == id).Area is var a ? new(a.X + Corner.X + (int)(tooltipLeft * Scale), a.Y + Corner.Y, a.Width, a.Height) : default;

    public override (string Id, RectangleF Area)? KeywordAt(Point inGame)
    {
        float left = Corner.X + (int)(tooltipLeft * Scale);
        foreach (var (area, id) in keywords)
            if (new RectangleF(area.X + left, area.Y + Corner.Y, area.Width, area.Height) is var there && there.Contains(inGame)) return (id, there);
        return null;
    }

    /// Where the tooltip was in the game, for `Uncover`; null when that is not needed.
    public Rectangle? Covered => spot is not null && !uncovered ? spot.Area : null;
    private bool uncovered;

    public bool IsTooltipIn(Bitmap now) => TooltipCleaner.IsStillThere(tooltip!, now, spot!.Head);

    /// `now` is that part of the game without us. When the game's own tooltip is gone there, what shone through it goes from
    /// our picture of it, so that the panel is see-through wherever it is dragged. False when it is still there.
    public bool Uncover(Bitmap now)
    {
        if (tooltip is not { } old || uncovered) return true;
        if (TooltipCleaner.IsStillThere(old, now, spot!.Head)) return false;
        tooltip = TooltipCleaner.Clean(old, now, spot.Head);
        old.Dispose();
        uncovered = true;
        Change();
        return true;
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
            if (e is TooComplexException && jewels?.Smaller(tab) is { } less)
            {
                Use(less);
                (stage, message, result) = (Stage.Failed, "The trade site takes fewer numbers at once right now. Try again with these.", null);
                needsLogin = e is TooComplexException { SignedIn: false } && site.Login is { IsOn: false };
                Change();
                return;
            }
            needsLogin = e is TooComplexException { SignedIn: false } && site.Login is not null;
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

    /// Other numbers of jewels to search for.
    private void Use(TradePreset other) => (presets, tab, stage, result, first, Offer) = (jewels!.Presets, other, Stage.Ready, null, 0, -1);

    private async Task LoadPictures(SearchResult found)
    {
        await Task.WhenAll(Logos.Load(found.Offers.Select(o => o.Currency)), ItemPictures.Load(found.Offers.Select(o => o.Icon)));
        if (result == found) Change();
    }

    private void OpenSite() => Open(TradeSite.Page(league, TradeSite.Fitted(tab).Request, stage == Stage.Done ? result?.Id : null));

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
            var keys = PropertyOf.TryGetValue(f.Ids[0], out var name) ? [name] : f.Kind is "property" or "empty" or "unrevealed" or "not" ? [] : f.Sources.Select(s => (object)s.Line).ToList();
            if (keys.Count == 0 || f.Below || (f.Kind == "pseudo" && keys.Count > 1)) continue;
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

    /// The filters under the item. Those of less interest come last, and only very many of them wait for a click.
    private (List<TradeFilter> Here, List<TradeFilter> Hidden) Rows()
    {
        var here = tab.Filters.Where(f => !f.Hidden && !placed.ContainsKey(f)).ToList();
        var hidden = tab.Filters.Where(f => f.Hidden && f.Kind != "not" && !placed.ContainsKey(f)).ToList();
        return hidden.Count <= MostHidden ? ([.. here, .. hidden], []) : (here, hidden);
    }

    /// For tests: what a search would ask for.
    public System.Text.Json.Nodes.JsonObject Asked => tab.Request();

    /// For tests: what those say.
    public IEnumerable<string> RowTexts => Rows() is var (here, hidden) ? here.Select(f => f.Shown).Concat(hidden.Select(f => "(more) " + f.Shown)) : [];

    // ---- The picture.

    /// Draws everything as it is now. `corner` is where it goes in the Game.
    public override Bitmap Draw(double time, out Point corner)
    {
        // The list of currencies takes the place of some, so that the panel does not move under the mouse.
        int rows = Math.Min(pricesOpen ? MostRows - 5 : MostRows, result?.Offers.Count ?? 0);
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
            DrawTooltip(g, picture.Width);
            Compose(g, time, rows);
        }
        var start = spot is not null ? new PointF(spot.Area.X - tooltipLeft * Scale, spot.Area.Y) : new(mouse.X - picture.Width / 2f, Game.Height * 0.25f);
        corner = Placed(start, picture.Size);
        shownRows = rows;
        return Framed(WithCard(picture, ref corner), ref corner);
    }

    /// A small one is made as wide as the strip: the ends of the frame with the name go outwards, and what is between is drawn out.
    private void DrawTooltip(Graphics g, int wide)
    {
        if (tooltip is null) return;
        int left = (int)(tooltipLeft * Scale), right = left + tooltip.Width, head = Math.Min(spot!.Head, tooltip.Height);
        if (left <= 0) { g.DrawImage(tooltip, new Rectangle(0, 0, tooltip.Width, tooltip.Height)); return; }
        ends ??= (FrameEndOf(tooltip, head, false), FrameEndOf(tooltip, head, true));
        var (first, second) = ends.Value;
        var before = g.Save();
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        void Part(int from, int count, int to, int until, int top, int bottom) => g.DrawImage(tooltip, new Rectangle(to, top, until - to, bottom - top), new Rectangle(from, top, count, bottom - top), GraphicsUnit.Pixel);
        Part(0, tooltip.Width, left, right, head, tooltip.Height);
        Part(first, tooltip.Width - first - second, left + first, right - second, 0, head);
        Part(0, first, 0, first, 0, head);
        Part(tooltip.Width - second, second, wide - second, wide, 0, head);
        Part(first, 1, first, left + first, 0, head);
        Part(tooltip.Width - second - 1, 1, right - second, wide - second, 0, head);
        using (var back = new SolidBrush(Color.FromArgb(TooltipCleaner.Dark, 0, 0, 0)))
        {
            g.FillRectangle(back, 0, head, left, tooltip.Height - head);
            g.FillRectangle(back, right, head, wide - right, tooltip.Height - head);
        }
        g.Restore(before);
    }

    /// How wide the end of the frame on one side is: up to the gap before the name, which can start right after it. Cut there, no letter is drawn out.
    private int FrameEndOf(Bitmap picture, int head, bool right)
    {
        int usual = (int)(FrameEnd * Scale), reach = (int)(14 * Scale), around = Math.Max(1, (int)(3 * Scale)), best = usual;
        if (picture.Width < 4 * (usual + reach)) return Math.Min(usual, picture.Width / 3);
        // Between the lines above and below the name, which go all the way.
        int Brightest(int x)
        {
            int most = 0;
            for (int y = head * 3 / 10; y < head * 7 / 10; y++)
                if (picture.GetPixel(right ? picture.Width - 1 - x : x, y) is var c) most = Math.Max(most, Math.Max(c.R, Math.Max(c.G, c.B)));
            return most;
        }
        var seen = Enumerable.Range(0, usual + reach + around + 1).Select(Brightest).ToArray();
        float least = float.MaxValue;
        for (int x = usual - reach; x <= usual + reach; x++)
        {
            float score = seen[(x - around)..(x + around + 1)].Max() + Math.Abs(x - usual) / Scale;
            if (score < least) (least, best) = (score, x);
        }
        return best;
    }

    private float Compose(Graphics g, double time, int rows)
    {
        Prepare(g, Scale);
        Spots.Clear();
        limits.Clear();
        // The strip is behind everything, so its height has to be known: the first round only measures.
        if (g.VisibleClipBounds.Width * Scale > 2)
            using (var back = new SolidBrush(Color.FromArgb(232, 0, 0, 0))) g.FillRectangle(back, 0, tooltipHeight, width, 5000);

        // Everything on the item is behind the strip's own Spots, so a click on nothing does nothing.
        float y = tooltipHeight;
        if (spot is not null)
        {
            float edge = tooltipLeft + spot.Area.Width / Scale;
            DrawPin(g, width, 0, drawn: true);
            if (!IsChoosing) foreach (var (f, places) in placed)
            {
                if (IsTogether(f)) { if (f == f.Together![0]) DrawTogether(g, f.Together, tooltipLeft, edge); }
                else foreach (var p in places) DrawOnItem(g, f, p.Top, p.Bottom, p.Joined, tooltipLeft, edge);
            }
        }
        else
        {
            DrawPin(g, width, 6, drawn: false);
            y += 14;
            foreach (var line in new[] { chosen is null ? item.Name : "", item.Base }.Where(t => t != "").Distinct()) { Centred(g, line, 27, item.IsUnique ? Unique : item.IsGem ? Gem : Gold, y + 15); y += 31; }
            if (jewels is not null)
            {
                y += 4;
                foreach (var line in Wrap(g, jewels.Where, 19, width - 60).Concat(Wrap(g, jewels.Shown(tab), 19, width - 60))) { Centred(g, line, 19, Pale, y + 12); y += 24; }
                y += 4;
            }
        }

        if (IsChoosing) return DrawBottom(g, DrawChoices(g, y));
        if (chosen is not null) y = DrawChosen(g, y);

        var (here, hidden) = Rows();
        if (here.Count > 0 || hidden.Count > 0) y += 4;
        foreach (var f in here) { DrawRow(g, f, y); y += RowHeight; }
        if (hidden.Count > 0)
        {
            if (showHidden) foreach (var f in hidden) { DrawRow(g, f, y); y += RowHeight; }
            Centred(g, showHidden ? "Show less" : $"{hidden.Count} more to search for", 18, Hover == "more" ? Rgb(0xcfc4ab) : Hint, y + 12);
            Spots.Add(new(new(width / 2 - 120, y, 240, 25), () => showHidden = !showHidden, Id: "more"));
            y += 25;
        }

        Spots.AddRange(limits);

        y = Rule(g, y);
        y = DrawTabs(g, y);
        y = DrawPrice(g, DrawTerms(g, y + 7));
        y = Rule(g, y);
        if (IsTimeless) y = DrawButton(g, y, "What it changes on your tree", ShowJewels, "jewels") + 4;
        y = DrawUsual(g, y);
        y = DrawResults(g, y, time, rows);
        if (jewels is not null)
        {
            if (stage == Stage.Done && jewels.HasNext(tab)) y = DrawButton(g, y, jewels.NextText(tab), () => { Use(jewels.Next(tab)); _ = Search(); }, "next") + 4;
            Centred(g, "Back to the jewels", 18, Hover == "jewels" ? Gold : Hint, y + 14);
            Spots.Add(new(new(width / 2 - 90, y, 180, 28), ShowJewels, Id: "jewels"));
            y += 30;
        }
        return DrawEnd(g, y, OpenSite);
    }

    private void DrawOnItem(Graphics g, TradeFilter f, float top, float bottom, bool joined, float left, float right)
    {
        float middle = (top + bottom) / 2;
        var id = "f" + tab.Filters.IndexOf(f);
        if (Hover == id) Glow(g, left + TickIn - 14, top - 4, right - left - TickIn - ChipIn + 18, bottom - top + 8, 56);
        DrawTick(g, left + TickIn, middle, 17, f.On);
        DrawChip(g, f, joined, right - ChipIn, middle);
        Spots.Add(Own(f, new(left + TickIn - 14, top - 4, right - left - TickIn - ChipIn + 18, bottom - top + 8), id));
        if (f.Either is null) return;
        float text = f.Sources.Select(s => spot!.Lines.TryGetValue(s.Line, out var box) ? (box.Left - spot.Area.X) / Scale + tooltipLeft : left).Min();
        DrawFractured(g, f, left, left + TickIn + 18, text, middle);
    }

    /// Whether the lines of its modifier are all there, one under the other.
    private bool IsTogether(TradeFilter f)
    {
        if (f.Together is not { } all || !all.All(o => placed.TryGetValue(o, out var p) && p.Count == 1)) return false;
        return all.Zip(all.Skip(1)).All(p => placed[p.Second][0].Top - placed[p.First][0].Bottom is > -8 and < 20);
    }

    /// One diamond for all lines of a modifier, each with its own limit.
    private void DrawTogether(Graphics g, List<TradeFilter> all, float left, float right)
    {
        float top = placed[all[0]][0].Top, bottom = placed[all[^1]][0].Bottom;
        var id = "f" + tab.Filters.IndexOf(all[0]);
        bool on = all.All(f => f.On);
        float from = left + TickIn - 14, wide = right - left - TickIn - ChipIn + 18;
        if (Hover == id) Glow(g, from, top - 4, wide, bottom - top + 8, 56);
        DrawTick(g, left + TickIn, (top + bottom) / 2, 17, on);
        for (int i = 0; i < all.Count; i++)
        {
            var (f, at) = (all[i], placed[all[i]][0]);
            DrawChip(g, f, false, right - ChipIn, (at.Top + at.Bottom) / 2);
            float start = i == 0 ? top - 4 : (placed[all[i - 1]][0].Bottom + at.Top) / 2, end = i == all.Count - 1 ? bottom + 4 : (at.Bottom + placed[all[i + 1]][0].Top) / 2;
            Spots.Add(new(new(from, start, wide, end - start), () => { foreach (var o in all) o.On = !on; Touch(); }, steps =>
            {
                if (!f.HasLimit) return;
                f.Change(steps);
                foreach (var o in all) o.On = true;
                Touch();
            }, Id: id));
        }
    }

    private void DrawRow(Graphics g, TradeFilter f, float y)
    {
        var id = "f" + tab.Filters.IndexOf(f);
        if (Hover == id || Hover == "limit" + tab.Filters.IndexOf(f)) Glow(g, 0, y, width, RowHeight, 56);
        DrawTick(g, tooltipLeft + TickIn, y + RowHeight / 2, 17, f.On);
        // Long ones are made to fit between the diamond and the box.
        float size = 23, room = width - 2 * tooltipLeft - 2 * 112;
        while (size > 15 && Width(g, f.Shown, size) > room) size--;
        Centred(g, f.Shown, size, f.On ? On : Off, y + RowHeight / 2);
        DrawChip(g, f, false, width - tooltipLeft - ChipIn, y + RowHeight / 2);
        Spots.Add(Own(f, new(0, y, width, RowHeight), id));
        DrawFractured(g, f, tooltipLeft, tooltipLeft + TickIn + 18, (width - Width(g, f.Shown, size)) / 2, y + RowHeight / 2);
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
            text = value is not { } v ? "–" : f.HasLimit ? (f.Parts is null ? "" : "Σ ") + Number(v) : "yes";
            if (value is null) (ink, border) = (Rgb(0x8a8272), Rgb(0x463a25));
            else if (f.HasLimit && Math.Abs(value.Value - f.Whole) >= (f.Places == Decimals.None ? 0.5 : 0.005))
                (ink, border, back) = value.Value > f.Whole != f.LowerIsBetter ? (Better, Rgb(0x4c8f4c), Rgb(0x0c1a0c)) : (Worse, Rgb(0x96503f), Rgb(0x1f0e0a));
            else (ink, border) = (Color.White, Rgb(0x8a8a8a));
        }
        else if (typing?.What == (object)f) text = typing.Text;
        else if (!f.HasLimit && !f.AnyValue) return;
        else if (!f.HasLimit) text = "any";
        else text = f.Min is { } min ? f.Max is { } max ? min == max ? "= " + Number(min) : $"{Number(min)} to {Number(max)}" : (joined ? "Σ " : "≥ ") + Number(min) : "≤ " + Number(f.Max!.Value);

        float w = Math.Max(58, Width(g, text, 18) + 12), h = 25;
        var box = new RectangleF(right - w, middle - h / 2, w, h);
        bool typed = Pointed is null && typing?.What == (object)f;
        var id = "limit" + tab.Filters.IndexOf(f);
        if (typed) (ink, border, back) = (Color.White, Gold, Rgb(0x33270f));
        else if (Hover == id && Pointed is null) (ink, border) = (Gold, LineBright);
        using (var brush = new SolidBrush(back)) g.FillRectangle(brush, box);
        using (var pen = new Pen(border)) g.DrawRectangle(pen, box);
        float x = box.X + (w - Width(g, text, 18)) / 2, end = x + Width(g, text, 18);
        // All of it is replaced by the first key.
        if (typed && typing!.Fresh && text != "") using (var chosen = new SolidBrush(Rgb(0x7a5a20))) g.FillRectangle(chosen, x - 2, box.Y + 4, end - x + 4, h - 8);
        Text(g, text, 18, ink, x, middle);
        if (typed) using (var caret = new Pen(Color.White, 1.5f)) g.DrawLine(caret, end + 2, box.Y + 5, end + 2, box.Bottom - 5);
        if (Pointed is null) limits.Add(new(box, () => StartTyping(f), steps => { if (!f.HasLimit) return; f.Change(steps); TurnOn(f); Touch(); }, Id: id));
    }

    // ---- Typing a limit.

    /// `what` the number belongs to, and what takes it when it is done; false when it is no good.
    private class Entry(object what, string text, Func<string, bool> take)
    {
        public readonly object What = what;
        public readonly Func<string, bool> Take = take;
        public string Text = text;
        /// Nothing has been typed yet.
        public bool Fresh = true;
    }
    private Entry? typing;
    /// The boxes with the limits, which lie over the lines they belong to.
    private readonly List<Spot> limits = [];

    public override bool IsTyping => typing is not null;

    private void StartTyping(TradeFilter f)
    {
        string Shown(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
        typing = new(f, f.Min is { } min ? f.Max is { } max && max != min ? $"{Shown(min)}-{Shown(max)}" : Shown(min) : f.Max is { } most ? Shown(most) : "", typed =>
        {
            if (!f.Type(typed)) return false;
            TurnOn(f);
            return true;
        });
    }

    public override void Type(char typed)
    {
        if (typing is null) return;
        if (typed == '\b') typing.Text = typing.Fresh || typing.Text == "" ? "" : typing.Text[..^1];
        else if (char.IsAsciiDigit(typed) || ".,-<>+".Contains(typed)) typing.Text = typing.Fresh ? typed.ToString() : typing.Text.Length < 12 ? typing.Text + typed : typing.Text;
        else return;
        typing.Fresh = false;
        Change();
    }

    public override void FinishTyping(bool keep = true)
    {
        if (typing is not { } done) return;
        typing = null;
        if (keep && !done.Fresh && done.Take(done.Text)) Touch();
        Change();
    }

    /// Who sets a limit wants the modifier too, and all of it.
    private void TurnOn(TradeFilter f)
    {
        if (IsTogether(f)) foreach (var o in f.Together!) o.On = true;
        else f.On = true;
    }

    private Listing? Pointed => stage == Stage.Done && Offer >= 0 && Offer < result!.Offers.Count ? result.Offers[Offer] : null;

    private float DrawTabs(Graphics g, float y)
    {
        // Closer together when there are many.
        float names = presets.Sum(p => Width(g, p.Name, 23)), Between = presets.Count < 2 ? 64 : Math.Min(64, (width - 50 - names) / (presets.Count - 1));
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
                Spots.Add(new(new(x - 6, y, w + 12, High), () => { t.Click(); Touch(); }, steps =>
                {
                    if (t is TradeChoice) { t.Click(); Touch(); return; }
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

    // ---- What the sellers ask.

    private const string Least = "price min", Most = "price max";

    /// A line of its own: the switch, the currency with the trade site's list behind it, and from how much to how much.
    private float DrawPrice(Graphics g, float y)
    {
        const float Size = 20, High = 32, Before = 24, Gap = 8, Limit = 66, Arrow = 18;
        const string Label = "Buyout price";
        float name = Size - 2;
        float Wide() => Before + Width(g, Label, Size) + 12 + Width(g, price.Name, name) + 16 + Arrow + 2 * (Gap + Limit);
        while (name > 13 && Wide() > width - 30) name--;
        float x = (width - Wide()) / 2, middle = y + High / 2, label = Before + Width(g, Label, Size);
        const string Id = "price", ListId = "price list";

        DrawTick(g, x + 7, middle, 11, price.On);
        Text(g, Label, Size, price.On ? Color.White : Hover == Id ? Rgb(0xcfc4ab) : Rgb(0x8a857b), x + Before, middle);
        Spots.Add(new(new(x - 6, y, label + 12, High), () => { price.On = !price.On; Touch(); }, Id: Id));
        x += label + 12;

        var box = new RectangleF(x, middle - 13, Width(g, price.Name, name) + 16 + Arrow, 26);
        DrawBox(g, box, Hover == ListId || pricesOpen, false);
        Text(g, price.Name, name, Hover == ListId ? Gold : price.On ? Rgb(0xf3ead6) : Rgb(0x8a8272), x + 8, middle);
        float tip = box.Right - 13, way = pricesOpen ? -1 : 1;
        using (var arrow = new SolidBrush(Hover == ListId ? Gold : Tick)) g.FillPolygon(arrow, new PointF[] { new(tip - 5, middle - 3 * way), new(tip + 5, middle - 3 * way), new(tip, middle + 4 * way) });
        Spots.Add(new(box, () =>
        {
            pricesOpen = !pricesOpen;
            if (pricesOpen) _ = LoadCurrencies();
        }, Id: ListId));
        x = box.Right + Gap;
        foreach (bool most in new[] { false, true })
        {
            DrawPriceLimit(g, new(x, middle - 13, Limit, 26), most);
            x += Limit + Gap;
        }
        y += High;
        return pricesOpen ? DrawCurrencies(g, y + 2) : y;
    }

    private void DrawPriceLimit(Graphics g, RectangleF box, bool most)
    {
        var id = most ? Most : Least;
        bool typed = typing?.What is string now && now == id;
        var value = most ? price.Max : price.Min;
        var text = typed ? typing!.Text : value?.ToString("0.##", CultureInfo.InvariantCulture) ?? (most ? "max" : "min");
        float size = 18;
        while (size > 11 && Width(g, text, size) > box.Width - 8) size--;
        float x = box.X + (box.Width - Width(g, text, size)) / 2, end = x + Width(g, text, size), middle = box.Y + box.Height / 2;
        DrawBox(g, box, Hover == id, typed);
        if (typed && typing!.Fresh && text != "") using (var chosen = new SolidBrush(Rgb(0x7a5a20))) g.FillRectangle(chosen, x - 2, box.Y + 4, end - x + 4, box.Height - 8);
        Text(g, text, size, typed ? Color.White : Hover == id ? Gold : value is not null && price.On ? Rgb(0xf3ead6) : Rgb(0x8a8272), x, middle);
        if (typed) using (var caret = new Pen(Color.White, 1.5f)) g.DrawLine(caret, end + 2, box.Y + 5, end + 2, box.Bottom - 5);
        Spots.Add(new(box, () => TypePrice(most), steps => { if (value is null) return; price.Change(steps, most); Touch(); }, Id: id));
    }

    private static void DrawBox(Graphics g, RectangleF box, bool over, bool typed)
    {
        using (var back = new SolidBrush(typed ? Rgb(0x33270f) : Color.FromArgb(242, 20, 17, 13))) g.FillRectangle(back, box);
        using var pen = new Pen(typed ? Gold : over ? LineBright : Rgb(0x463a25));
        g.DrawRectangle(pen, box);
    }

    private void TypePrice(bool most) =>
        typing = new(most ? Most : Least, (most ? price.Max : price.Min)?.ToString("0.##", CultureInfo.InvariantCulture) ?? "", typed => price.Type(typed, most));

    public override void FinishAndNext()
    {
        bool first = typing?.What is Least;
        FinishTyping();
        if (!first) return;
        TypePrice(true);
        Change();
    }

    private void PickCurrency(int which)
    {
        price.Pick(which);
        pricesOpen = false;
        Touch();
    }

    private async Task LoadCurrencies()
    {
        await Logos.Load(PriceLimit.Currencies.Select(c => c.Id).OfType<string>().Where(id => !id.Contains('_')));
        Change();
    }

    private float DrawCurrencies(Graphics g, float y)
    {
        const float High = 29;
        var all = PriceLimit.Currencies;
        int rows = (all.Length + 1) / 2;
        float wide = (width - 48) / 2;
        for (int i = 0; i < all.Length; i++)
        {
            // Down the left side first, as on the trade site.
            float x = 24 + i / rows * wide, top = y + i % rows * High, middle = top + High / 2;
            var id = "currency " + all[i].Name;
            bool on = i == price.Currency;
            if (Hover == id || on) Glow(g, x, top, wide, High, Hover == id ? 76 : 40);
            if (all[i].Id is { } currency && Logos[currency] is { } logo) DrawPicture(g, logo, x + 18, middle, 24, 24, 255);
            float size = 18;
            while (size > 13 && Width(g, all[i].Name, size) > wide - 42) size--;
            Text(g, all[i].Name, size, on ? Gold : Hover == id ? Rgb(0xe8dfcc) : Pale, x + 36, middle);
            int which = i;
            Spots.Add(new(new(x, top, wide, High), () => PickCurrency(which), Id: id));
        }
        return y + rows * High + 4;
    }

    // ---- The results.

    /// Whoever signed in for the hideouts already only has to search again.
    private void UseLogin()
    {
        bool tryIt = site.Login is { IsOn: false, Exists: true };
        site.Login!.TurnOn();
        if (jewels is not null) Use(jewels.Bigger(tab));
        if (tryIt) _ = Search(); else SignIn();
    }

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
            if (needsLogin)
            {
                y = DrawButton(g, y, "Sign in for bigger searches", UseLogin);
                foreach (var line in Wrap(g, "Only used for searches the site refuses. The login stays on this PC and PoETool never reads it. GGG does not officially offer this to tools, so use it at your own risk.", 16, width - 60))
                { Centred(g, line, 16, Hint, y + 12); y += 20; }
                return y + 6;
            }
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
            Centred(g, result.Total > 0 ? "None of the cheapest offers fits" : jewels is not null ? "Nobody sells one of these" : "Nobody sells one like it", 22, Dim(Gold), y + 17);
            Centred(g, jewels is not null ? "Try the next numbers, or want something else" : price.Asks ? "Untick something, or change the buyout price" : "Untick something, or lower a number with the mouse wheel", 17, Dim(Hint), y + 42);
            return y + 56;
        }

        // The summary: only the cheapest offers were looked at, so it does not claim to know the rest.
        var words = new List<object> { ("Cheapest ", Pale, 20f), (offers[0].Price, Gold, 25f) };
        if (result.Total < FewListed) words.Add(($" · {result.Total} listed", Pale, 20f));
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
            float level = Text(g, jewels is not null ? "No. " : "Level ", 20, Dim(Quiet), width * (jewels is not null ? 0.42f : 0.49f), middle);
            if (jewels?.On(o.Item) is { } number)
            {
                level = Text(g, number.Number, 20, ink, level, middle);
                if (number.Hits != "") Text(g, " · " + number.Hits, 20, Dim(Rising), level, middle);
            }
            else level = Text(g, (item.IsGem ? o.Item.GemLevel : o.Item.ItemLevel).ToString(), 20, ink, level, middle);
            if (item.IsGem && o.Item.Quality > 0) Text(g, $" · {o.Item.Quality}%", 20, ink, level, middle);
            var (age, ago) = (Age(DateTimeOffset.UtcNow - o.Since), " ago");
            float x = width - 24 - Width(g, age + ago, 20);
            Text(g, ago, 20, Dim(Quiet), Text(g, age, 20, ink, x, middle), middle);
            Spots.Add(new(new(0, y, width, ListRow), null, Scroll, stage == Stage.Done ? i : -1));
            if (pointed && o.Seller != "") DrawVisit(g, o, i, middle);
        }
        if (offers.Count > rows)
        {
            float all = rows * ListRow, top = y - all, bar = all * rows / offers.Count;
            using var brush = new SolidBrush(Dim(Tick));
            g.FillRectangle(brush, width - 8, top + (all - bar) * first / (offers.Count - rows), 4, bar);
        }

        if (stage == Stage.Done)
        {
            Centred(g, item.IsGem || jewels is not null ? "Point at one to see all of it" : "Point at one to see all of it, and its rolls on your item", 18, Hint, y + 14);
            y += 26;
        }
        g.Restore(before);
        return y;
    }

    /// To the seller's hideout, or to the offer in the browser, where the site's button for that is.
    private void DrawVisit(Graphics g, Listing o, int index, float middle)
    {
        const string Id = "visit";
        bool travels = Travels && o.Id != "";
        var label = travels ? "Go to hideout" : "Go to seller";
        float w = Width(g, label, 18) + 24;
        var box = new RectangleF(width * 0.68f, middle - 14, w, 28);
        bool over = Hover == Id;
        using (var back = new SolidBrush(over ? Rgb(0x4a3818) : Rgb(0x2a2010))) g.FillRectangle(back, box);
        using (var pen = new Pen(over ? LineBright : Line)) g.DrawRectangle(pen, box);
        Text(g, label, 18, over ? Gold : Rgb(0xecd096), box.X + 12, middle);
        Spots.Add(new(box, () =>
        {
            var page = TradeSite.SellerPage(league, tab.Request(), o.Seller);
            if (travels) Travel(page, o.Id); else Open(page);
        }, Scroll, index, Id));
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
