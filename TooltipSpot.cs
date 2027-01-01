using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace PoETool;

/// Where an item's tooltip is in a picture of the game, and the lines on it that were found.
/// A key is a StatLine, or the name of a property such as "Armour".
record TooltipSpot(Rectangle Area, Dictionary<object, RectangleF> Lines)
{
    /// How high the frame with the name is, in pixels.
    public int Head { get; init; }
    /// Above this, from its top, the lines are not in the middle, so words there can't be told by their place.
    public int TextFrom { get; init; }
    /// How large the game is, compared to 1440 pixels.
    public float Scaled { get; init; } = 1;

    /// Sizes in this file and in PricePanel are for a game 1440 pixels high.
    private const float Designed = 1440;
    /// The tooltip is this much wider than its longest modifier, for the labels at the sides.
    private const float Sides = 230;
    /// From the middle of the last line to the bottom, from the middle of the first to the top, and the most between two.
    private const float Under = 23, Above = 23, Gap = 72;
    /// Beside the longest line of one without modifiers.
    private const float Plain = 35;
    private const double Alike = 0.6;

    public static float Scale(int gameHeight) => gameHeight / Designed;

    /// What the game shows for an item whose text was copied. Null when it isn't in the picture.
    public static TooltipSpot? Find(Bitmap picture, TradeItem item, Point mouse, Action<string>? log = null)
    {
        if (item.IsGem) return Gem(picture, item, mouse, log);
        float scale = Scale(picture.Height);
        var wanted = item.Mods.SelectMany(m => m.Lines).Select(l => (Key: (object)l, Text: l.Line)).Concat(item.Properties.Select(p => (Key: (object)p.Key, Text: p.Value))).ToList();
        var places = Places(item, wanted);
        foreach (var (size, cleanup) in new[] { (1f, Cleanup.Normal), (1.5f, Cleanup.Soft) })
        {
            var look = TooltipReader.FirstLook(picture, size, cleanup);
            // With several on the screen, as when comparing, it is the one with this item's words.
            var anchors = TooltipReader.Anchors(look);
            // The line under the name of these says something else than an item level.
            var under = item.IsTablet ? "Tablet" : item.IsWaystone ? "Waystone" : item.IsTrialKey ? "Area Level" : null;
            if (under is not null) anchors.AddRange(look.Where(r => Likeness(r.Text, under) >= 0.85));
            var best = anchors.Select(a =>
            {
                var around = look.Where(r => Math.Abs(r.MiddleX - a.MiddleX) < 170 * scale && r.MiddleY > a.MiddleY - 110 * scale && r.MiddleY < a.MiddleY + 700 * scale).Select(r => r.Text).ToList();
                double words = new[] { item.Name, item.Base }.Concat(wanted.Select(w => w.Text)).Sum(t => around.Select(r => Likeness(r, t)).DefaultIfEmpty().Max() is >= Alike and var s ? s : 0);
                return (Anchor: a, Score: words - 0.0001 * Math.Abs(a.MiddleX - mouse.X) / scale);
            }).OrderByDescending(a => a.Score).FirstOrDefault();
            var hidden = Hidden(look, item, places, scale);
            if (hidden is not null && anchors.Any(a => Math.Abs(a.MiddleX - hidden.MiddleX) < 40 * scale && Math.Abs(a.MiddleY - hidden.MiddleY) < 250 * scale)) hidden = null;
            var anchor = hidden ?? (best.Score >= 0.8 ? best.Anchor : null);
            if (anchor is not null) return Around(picture, item, anchor, look, wanted, places, scale, log);
        }
        return null;
    }

    // ---- Gems. They have a tooltip of their own: wide, with a picture, and the lines at the left.

    /// How wide that is, how far its lines and the name are from the left, the name from the top, and the frame with the name.
    private const float GemWide = 900, GemLine = 29, GemName = 99, GemTop = 23, GemHead = 73;

    /// The top of a gem's tooltip, down to what the gem does. The long part below that says nothing about its price.
    private static TooltipSpot? Gem(Bitmap picture, TradeItem item, Point mouse, Action<string>? log)
    {
        float scale = Scale(picture.Height);
        foreach (var (size, cleanup) in new[] { (1f, Cleanup.Normal), (1.5f, Cleanup.Soft) })
        {
            var look = TooltipReader.FirstLook(picture, size, cleanup);
            // The name can be somewhere else as well, such as in the chat; only on the tooltip are the gem's lines below it.
            var names = look.Select(r => Named(r, item.Name)).OfType<Row>().ToList();
            // A long name can be cut where the parts that were read meet.
            if (names.Count == 0 && look.Where(r => item.GemLines.Any(l => Likeness(r.Text, Notes(l)) >= 0.9)).MinBy(r => r.MiddleY) is { } below)
                names = ScreenText.Read(picture, Rectangle.Round(new RectangleF(below.Box.Left - 10 * scale, below.Box.Top - 220 * scale, GemWide * scale, 220 * scale)), size, cleanup)[0]
                    .Select(r => Named(r, item.Name)).OfType<Row>().ToList();
            var found = names.Select(name =>
            {
                float left = name.Box.Left - GemName * scale;
                var lines = look.Where(r => Math.Abs(r.Box.Left - left - GemLine * scale) < 12 * scale && r.MiddleY > name.MiddleY + 40 * scale && r.MiddleY < name.MiddleY + 480 * scale
                    && item.GemLines.Any(l => Likeness(r.Text, Notes(l)) >= 0.7)).ToList();
                return (Name: name, Lines: lines);
            }).OrderByDescending(f => f.Lines.Count).ThenBy(f => Math.Abs(f.Name.MiddleX - mouse.X)).FirstOrDefault();
            if (found.Name is null || found.Lines.Count < 2) continue;

            float start = Middle(found.Lines.Select(l => l.Box.Left)) - GemLine * scale, top = found.Name.MiddleY - GemTop * scale;
            float last = found.Lines.Max(l => l.MiddleY), lines = last + 12 * scale;
            var words = item.Rest.SelectMany(l => l.Split(' ')).Select(Letters).Where(w => w.Length > 2).ToHashSet();
            // Its lines are closer together than what comes after them.
            float most = 60;
            foreach (var row in look.Where(r => r.MiddleY > last && r.Box.Left > start && r.Box.Right < start + GemWide * scale).OrderBy(r => r.MiddleY))
            {
                if (row.MiddleY - last > most * scale) break;
                var own = row.Words.Select(w => Letters(w.Text)).Where(w => w.Length > 2).ToList();
                if (own.Count > 0 && own.Count(words.Contains) >= 0.6 * own.Count) (last, most) = (row.MiddleY, 36);
            }
            var area = Rectangle.Round(new RectangleF(start, top, GemWide * scale, last + Under * scale - top));
            area.Intersect(new Rectangle(Point.Empty, picture.Size));
            log?.Invoke($"gem {area}, {found.Lines.Count} lines");
            return new(area, []) { Head = (int)(GemHead * scale), TextFrom = (int)(lines - top), Scaled = scale };
        }
        return null;
    }

    /// The words of a row that are this text. Two lines close to each other can be read as one. Null when it is not there.
    private static Row? Named(Row row, string text)
    {
        // In their order from the left, by lines of the tooltip.
        int count = text.Split(' ').Length;
        var runs = from some in row.Words.GroupBy(w => row.Words.First(o => Math.Abs(o.MiddleY - w.MiddleY) < w.Box.Height * 0.7f)).Select(g => g.OrderBy(w => w.Box.Left).ToList())
                   from start in Enumerable.Range(0, some.Count) from n in Enumerable.Range(Math.Max(1, count - 1), 3) where start + n <= some.Count
                   select new Row(some.GetRange(start, n));
        return runs.Select(r => (Row: r, Score: Likeness(r.Text, text))).Where(r => r.Score >= 0.8).OrderByDescending(r => r.Score).FirstOrDefault().Row;
    }

    private static string Notes(string line) => line.Replace(" (augmented)", "").Replace(" (unmet)", "");

    // ---- Where each line has to be. The game's own numbers (F1) and other windows can lie over a tooltip, and then
    // what is still readable tells where the rest is.

    /// Between two lines of one part of the tooltip, and between the last and the first of two parts.
    private const float Step = 29.4f, Part = 41.7f;

    /// One line of the tooltip and how far it is below the line with the item level.
    private record Place(string Text, float Below, object? Key);

    private static List<Place> Places(TradeItem item, List<(object Key, string Text)> wanted)
    {
        var places = new List<Place>();
        var left = wanted.ToList();
        float y = 0;
        bool first = true;
        foreach (var part in item.Shows)
        {
            for (int i = 0; i < part.Count; i++)
            {
                y += i > 0 || first ? Step : Part;
                first = false;
                // A modifier of two lines is one key, at the first of them.
                int at = left.FindIndex(w => w.Text.Split('\n')[0].Replace(" (augmented)", "") == part[i]);
                places.Add(new(part[i], y, at < 0 ? null : left[at].Key));
                if (at >= 0) left.RemoveAt(at);
            }
        }
        return places;
    }

    private static bool Reads(string text, string line) => text.Count(char.IsLetter) >= (Letters(text) == Letters(line) ? 5 : 8) && Likeness(text, line) >= 0.9 && (Digits(text) == Digits(line) || Same(Digits(text), Digits(line)) >= 0.6);

    /// The item level line of a tooltip where that line itself can't be read: three or more others agree on where it is.
    private static Row? Hidden(List<Row> look, TradeItem item, List<Place> places, float scale)
    {
        var all = places.Append(new(item.WrittenBase, -49, null));
        if (item.Rarity is "Rare" or "Unique" && !item.Unidentified) all = all.Append(new(item.Name, -80, null));
        var votes = (from r in look from p in all where Reads(r.Text, p.Text) select (Row: r, Place: p, Y: r.MiddleY - p.Below * scale)).ToList();
        var best = votes.Select(v => votes.Where(o => Math.Abs(o.Y - v.Y) < 14 * scale && Math.Abs(o.Row.MiddleX - v.Row.MiddleX) < 14 * scale).DistinctBy(o => o.Place).ToList()).MaxBy(g => g.Count);
        // The two lines of a name are enough when they are as far apart as on a tooltip; on the ground they are further.
        bool named = best is { Count: 2 } && best.All(b => b.Place.Below is -80 or -49) && Math.Abs(Math.Abs(best[0].Row.MiddleY - best[1].Row.MiddleY) - 31 * scale) < 3 * scale;
        if (best is null || best.Count < 3 && !named) return null;
        float x = Middle(best.Select(b => b.Row.MiddleX)), y = Middle(best.Select(b => b.Y));
        return new Row([new Word("", new(x - 100 * scale, y - 10 * scale, 200 * scale, 20 * scale))]);
    }

    private static float Middle(IEnumerable<float> numbers) => numbers.Order().ToList() is var all ? all[all.Count / 2] : 0;

    /// Checks the lines that were read against the order of the tooltip, and adds those that could not be read.
    private static void Complete(Dictionary<object, RectangleF> lines, HashSet<object> sure, List<Place> places, float centre, float scale, ref float last, Action<string>? log)
    {
        float Y(Place p) => lines[p.Key!].Top + lines[p.Key!].Height / 2;
        var known = places.Where(p => p.Key is not null && sure.Contains(p.Key)).ToList();
        // Those that agree with most others; a sure one elsewhere is some other text with the same words.
        if (known.Count == 0) return;
        float perLetter = Middle(known.Select(p => lines[p.Key!].Width / p.Text.Length));
        float? Expected(Place p)
        {
            var (above, below) = (known.LastOrDefault(k => k.Below < p.Below), known.FirstOrDefault(k => k.Below > p.Below));
            if (above is not null && below is not null)
            {
                float real = Y(below) - Y(above), planned = (below.Below - above.Below) * scale;
                // Something between them that is not in the plan, such as a line the game broke in two.
                return Math.Abs(real - planned) > 10 * scale ? null : Y(above) + (p.Below - above.Below) / (below.Below - above.Below) * real;
            }
            return above is not null ? Y(above) + (p.Below - above.Below) * scale : Y(below!) - (below!.Below - p.Below) * scale;
        }
        foreach (var p in places.Where(p => p.Key is not null && !sure.Contains(p.Key)))
        {
            if (Expected(p) is not { } y || lines.ContainsKey(p.Key!) && Math.Abs(Y(p) - y) < 12 * scale) continue;
            float half = p.Text.Length * perLetter / 2, high = 22 * scale;
            log?.Invoke($"  hidden y {y:0} {p.Text}");
            lines[p.Key!] = new(centre - half, y - high / 2, 2 * half, high);
        }
        if (places[^1] is var end && (end.Key is null || !sure.Contains(end.Key)) && Expected(end) is { } bottom) last = Math.Max(last, bottom);
    }

    private static TooltipSpot Around(Bitmap picture, TradeItem item, Row anchor, List<Row> look, List<(object Key, string Text)> wanted, List<Place> places, float scale, Action<string>? log)
    {
        float centre = anchor.MiddleX;
        var area = Rectangle.Round(RectangleF.FromLTRB(centre - 720 * scale, anchor.MiddleY - 130 * scale, centre + 720 * scale, anchor.MiddleY + 900 * scale));
        var reads = ScreenText.Read(picture, area, scale < 1.3f ? 2 : 1, Cleanup.Normal, Cleanup.Strict, Cleanup.Soft).Prepend(look).ToList();
        // Lines read completely tell where the middle is and how wide the tooltip has to be.
        bool Near(Row r) => Math.Abs(r.MiddleX - centre) < 60 * scale && r.MiddleY > anchor.MiddleY - 110 * scale;
        var whole = reads.SelectMany(r => r).Where(Near).Where(r => wanted.Any(w => w.Key is StatLine && w.Text.Contains('\n') is false && Likeness(r.Text, w.Text) > 0.95 && Digits(r.Text) == Digits(w.Text))).ToList();
        var middles = whole.Select(r => r.MiddleX).Concat(reads.SelectMany(r => r).Where(r => Near(r) && Math.Abs(r.MiddleY - anchor.MiddleY) < 8 * scale).OrderByDescending(r => r.Box.Width).Take(1).Select(r => r.MiddleX)).Order().ToList();
        if (middles.Count > 0) centre = middles[middles.Count / 2];
        // One end of a line is enough, as they are all centred.
        float widest = reads.SelectMany(r => r).Where(r => r.MiddleY > anchor.MiddleY + 12 * scale && r.Box.Left < centre && r.Box.Right > centre && wanted.Any(w => w.Key is StatLine && Likeness(r.Text, w.Text) >= 0.7))
            .Select(r => 2 * Math.Max(centre - r.Box.Left, r.Box.Right - centre)).DefaultIfEmpty(0).Max();

        // The name: one line, or two on a rare.
        var names = reads.SelectMany(r => r).Where(r => r.MiddleY < anchor.MiddleY - 20 * scale && r.MiddleY > anchor.MiddleY - 105 * scale
            && (Likeness(r.Text, item.Name) >= Alike || Likeness(r.Text, item.Base) >= Alike || r.Text.Contains(item.Base, StringComparison.OrdinalIgnoreCase))).ToList();
        float firstLine = names.Select(r => r.MiddleY).DefaultIfEmpty(anchor.MiddleY - (item.Rarity is "Rare" or "Unique" && !item.Unidentified ? 80 : 49) * scale).Min();
        // Only the second of the two could be read. A waystone has no item level, so there the first is closer than on others.
        if (names.Where(r => Likeness(r.Text, item.Name) >= 0.8).Select(r => (float?)r.MiddleY).Min() is { } named) firstLine = named;
        else if (item.Rarity is "Rare" or "Unique" && !item.Unidentified && anchor.MiddleY - firstLine < 62 * scale) firstLine = anchor.MiddleY - 80 * scale;
        var frame = Frame(picture, centre, firstLine, scale);
        // The longest line sets the width. When it can't be read, the frame knows, or how long it is next to the others.
        var longest = wanted.Where(w => w.Key is StatLine).SelectMany(w => w.Text.Split('\n')).MaxBy(t => t.Length);
        var letters = reads.SelectMany(r => r).Where(Near).SelectMany(r => places.Where(p => Reads(r.Text, p.Text) && Likeness(r.Text, p.Text) > 0.95).Select(p => r.Box.Width / p.Text.Length)).ToList();
        if (longest is not null && letters.Count > 0 && !reads.SelectMany(r => r).Any(r => Near(r) && Likeness(r.Text, longest) >= 0.7))
        {
            float likely = longest.Length * Middle(letters);
            if (likely > widest * 1.05f) widest = frame is { } f1 && Math.Abs(2 * f1.Half - Sides * scale - likely) < 0.15f * likely ? 2 * (f1.Half + 4 * scale) - Sides * scale : likely;
        }
        float guess = widest > 0 ? (widest + Sides * scale) / 2 : 0;
        // The frame is rounded at its ends, so the straight line stops short. It is for items without modifiers to go by.
        float half = guess > 0 ? guess : frame is { } f ? f.Half + 14 * scale : 230 * scale;
        if (item.Mods.Count == 0)
        {
            // Without modifiers the widest of the other lines says it better, unless the name is wider still.
            float text = reads.SelectMany(r => r).Where(r => Near(r) && Math.Abs(r.MiddleX - centre) < 12 * scale && (Math.Abs(r.MiddleY - anchor.MiddleY) < 8 * scale || places.Any(p => Reads(r.Text, p.Text))
                    || item.Rest.Any(l => Reads(r.Text, l) || Letters(r.Text) is { Length: > 8 } some && Letters(l).Contains(some))))
                .Select(r => r.Box.Width).DefaultIfEmpty(0).Max() / 2 + Plain * scale;
            float name = names.Select(r => r.Box.Width).DefaultIfEmpty(0).Max() / 2 + Plain * scale;
            half = name < text ? text : Math.Max(half, text);
        }
        float top = firstLine - Above * scale;
        log?.Invoke($"centre {centre:0} first line {firstLine:0} half {half:0} from lines {guess:0} from frame {frame?.Half:0} top {top:0}, frame {frame?.Top}");

        // The rows of the tooltip, each as every read has it, without the labels at the sides.
        float left = centre - half, right = centre + half;
        var rows = new List<(float Y, RectangleF Box, Dictionary<int, List<Word>> Texts)>();
        for (int i = 0; i < reads.Count; i++)
            foreach (var row in reads[i].Where(r => r.MiddleY > anchor.MiddleY + 12 * scale).OrderBy(r => r.MiddleY))
            {
                var words = row.Words.Where(w => w.Box.Left > left + (item.Mods.Count == 0 ? 20 : 82) * scale && w.Box.Right < right - (item.Mods.Count == 0 ? 20 : 50) * scale).ToList();
                if (words.Count == 0) continue;
                var box = words.Select(w => w.Box).Aggregate(RectangleF.Union);
                float y = box.Top + box.Height / 2;
                int at = rows.FindIndex(r => Math.Abs(r.Y - y) < 10 * scale);
                if (at < 0) { rows.Add((y, box, [])); at = rows.Count - 1; }
                if (!rows[at].Texts.TryGetValue(i, out var same)) rows[at].Texts[i] = same = [];
                same.AddRange(words.Where(w => !same.Any(s => Math.Abs(s.Box.Left - w.Box.Left) < 6 * scale)));
                rows[at] = rows[at] with { Box = RectangleF.Union(rows[at].Box, box) };
            }
        rows.Sort((a, b) => a.Y.CompareTo(b.Y));

        // Down to where the lines stop: what comes after is further away or not centred.
        float last = anchor.MiddleY;
        int count = 0;
        foreach (var row in rows)
        {
            // Lines in between may be covered by something, as long as one of this item's comes after them.
            if (row.Y - last > Gap * scale && !rows.Skip(count).Any(r => r.Y - last < 330 * scale && Math.Abs(r.Box.Left + r.Box.Width / 2 - centre) < 12 * scale
                && Covered(r, wanted.Select(w => w.Text).Concat(item.Rest).Where(t => !rows.Take(count).Any(b => Has(b, t)))))) break;
            count++;
            bool centred = Math.Abs(row.Box.Left + row.Box.Width / 2 - centre) < 9 * scale;
            var texts = Texts(rows, count - 1, 1).ToList();
            if (texts.Any(t => t.Count(char.IsLetterOrDigit) >= 3) && centred || texts.Any(t => wanted.Any(w => Likeness(t, w.Text) >= 0.75))) last = row.Y;
        }
        rows = rows.Take(count).Where(r => r.Y <= last + 1).ToList();

        // The best pairs of a line and one to three rows go together first. Of equals, the first line gets the first row.
        var pairs = from w in wanted.Select((w, i) => (w.Key, w.Text, Order: i))
                    from start in Enumerable.Range(0, rows.Count) from n in Enumerable.Range(1, Math.Min(3, rows.Count - start))
                    let score = Texts(rows, start, n).Select(t => Likeness(t, w.Text) + 0.05 * Same(Digits(t), Digits(w.Text))).DefaultIfEmpty().Max()
                    where score >= Alike
                    orderby Math.Round(score, 2) descending, n, w.Order, start
                    select (w.Key, w.Text, start, n, score);
        var lines = new Dictionary<object, RectangleF>(ReferenceOrText.Instance);
        var sure = new HashSet<object>(ReferenceOrText.Instance);
        var taken = new HashSet<int>();
        foreach (var (key, text, start, n, score) in pairs.ToList())
        {
            var these = Enumerable.Range(start, n).ToList();
            if (lines.ContainsKey(key) || these.Any(taken.Contains)) continue;
            taken.UnionWith(these);
            lines[key] = these.Select(i => rows[i].Box).Aggregate(RectangleF.Union);
            if (score > 1.04) sure.Add(key);
            log?.Invoke($"  {score:0.00} y {rows[start].Y:0} x{n} {text.Replace('\n', '/')}");
        }
        Complete(lines, sure, places, centre, scale, ref last, log);
        foreach (var w in wanted.Where(w => !lines.ContainsKey(w.Key))) log?.Invoke($"  NOT FOUND {w.Text}");

        var found = Rectangle.Round(RectangleF.FromLTRB(left, top, right, last + Under * scale));
        found.Intersect(new Rectangle(Point.Empty, picture.Size));
        log?.Invoke($"area {found}");
        return new(found, lines) { Head = (int)((item.Rarity is "Rare" or "Unique" && !item.Unidentified ? 76 : 45) * scale), Scaled = scale };
    }

    private static bool Has((float Y, RectangleF Box, Dictionary<int, List<Word>> Texts) row, string text) => Texts([row], 0, 1).Any(t => Reads(t, text));
    private static bool Covered((float Y, RectangleF Box, Dictionary<int, List<Word>> Texts) row, IEnumerable<string> open) => open.Any(t => Has(row, t));

    private static IEnumerable<string> Texts(List<(float Y, RectangleF Box, Dictionary<int, List<Word>> Texts)> rows, int start, int count) =>
        rows[start].Texts.Keys.Where(read => Enumerable.Range(start, count).All(i => rows[i].Texts.ContainsKey(read)))
            .Select(read => string.Join(" ", Enumerable.Range(start, count).SelectMany(i => rows[i].Texts[read].OrderBy(w => w.Box.Left)).Select(w => w.Text)));

    /// The top of the frame around the name: a straight line from one side of the tooltip to the other.
    private static (float Half, float Top)? Frame(Bitmap picture, float centre, float firstLine, float scale)
    {
        int from = Math.Max(3, (int)(firstLine - 34 * scale)), to = (int)(firstLine - 12 * scale);
        if (to - from < 4) return null;
        BitmapData data;
        byte[] pixels;
        lock (picture)
        {
            data = picture.LockBits(new Rectangle(0, from - 3, picture.Width, to - from + 6), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
            pixels = new byte[data.Stride * data.Height];
            Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
            picture.UnlockBits(data);
        }
        int Light(int x, int y) => (y - from + 3) * data.Stride + x * 4 is var i ? pixels[i] + pixels[i + 1] + pixels[i + 2] : 0;
        (float Half, float Top)? best = null;
        for (int y = from; y < to; y++)
        {
            // Along the line everything is brighter than just below it. Small breaks don't matter.
            int Reach(int step)
            {
                int end = (int)centre;
                for (int x = end, broken = 0; x > 0 && x < picture.Width - 1 && broken < 10 * scale; x += step)
                    if (Light(x, y) - Light(x, y + 3) > 45) (end, broken) = (x, 0); else broken++;
                return Math.Abs(end - (int)centre);
            }
            int left = Reach(-1), right = Reach(1);
            // It goes as far to the left as to the right, unless the edge of the screen is in between.
            float half = Math.Min(left, right);
            if (centre + left > picture.Width - 8 || Math.Abs(left - right) < 30 * scale) half = left;
            if (half > 150 * scale && half > (best?.Half ?? 0) + 2) best = (half, y);
        }
        return best;
    }

    private static string Digits(string text) => new(text.Where(char.IsAsciiDigit).ToArray());

    /// How much two texts have in common, from 0 to 1, by their pairs of letters.
    private static double Likeness(string a, string b) => Same(Letters(a), Letters(b));
    private static string Letters(string text) => new(text.Where(char.IsLetter).Select(char.ToUpperInvariant).ToArray());

    private static double Same(string a, string b)
    {
        if (a.Length < 2 || b.Length < 2) return a == b && a != "" ? 1 : 0;
        var pairs = Enumerable.Range(0, a.Length - 1).Select(i => a.Substring(i, 2)).ToList();
        int total = a.Length + b.Length - 2, common = 0;
        for (int i = 0; i < b.Length - 1; i++) if (pairs.Remove(b.Substring(i, 2))) common++;
        return 2.0 * common / total;
    }

    /// Two modifiers can have the very same text, and are still two.
    private class ReferenceOrText : IEqualityComparer<object>
    {
        public static readonly ReferenceOrText Instance = new();
        public new bool Equals(object? a, object? b) => a is string x && b is string y ? x == y : ReferenceEquals(a, b);
        public int GetHashCode(object o) => o is string s ? s.GetHashCode() : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o);
    }
}
