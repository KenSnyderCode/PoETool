using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace PoETool;

/// Where an item's tooltip is in a picture of the game, and the lines on it that were found.
/// A key is a StatLine, or the name of a property such as "Armour".
record TooltipSpot(Rectangle Area, Dictionary<object, RectangleF> Lines)
{
    /// Sizes in this file and in PricePanel are for a game 1440 pixels high.
    private const float Designed = 1440;
    /// The tooltip is this much wider than its longest modifier, for the labels at the sides.
    private const float Sides = 230;
    /// From the middle of the last line to the bottom, from the middle of the first to the top, and the most between two.
    private const float Under = 23, Above = 23, Gap = 72;
    private const double Alike = 0.6;

    public static float Scale(int gameHeight) => gameHeight / Designed;

    /// What the game shows for an item whose text was copied. Null when it isn't in the picture.
    public static TooltipSpot? Find(Bitmap picture, TradeItem item, Point mouse, Action<string>? log = null)
    {
        float scale = Scale(picture.Height);
        var wanted = item.Mods.SelectMany(m => m.Lines).Select(l => (Key: (object)l, Text: l.Line)).Concat(item.Properties.Select(p => (Key: (object)p.Key, Text: p.Value))).ToList();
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
            if (best.Anchor is not null && best.Score >= 0.8) return Around(picture, item, best.Anchor, look, wanted, scale, log);
        }
        return null;
    }

    private static TooltipSpot Around(Bitmap picture, TradeItem item, Row anchor, List<Row> look, List<(object Key, string Text)> wanted, float scale, Action<string>? log)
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
        var frame = Frame(picture, centre, firstLine, scale);
        float guess = widest > 0 ? (widest + Sides * scale) / 2 : 0;
        // The frame is rounded at its ends, so the straight line stops short. It is for items without modifiers to go by.
        float half = guess > 0 ? guess : frame is { } f ? f.Half + 14 * scale : 230 * scale;
        float top = firstLine - Above * scale;
        log?.Invoke($"centre {centre:0} first line {firstLine:0} half {half:0} from lines {guess:0} from frame {frame?.Half:0} top {top:0}, frame {frame?.Top}");

        // The rows of the tooltip, each as every read has it, without the labels at the sides.
        float left = centre - half, right = centre + half;
        var rows = new List<(float Y, RectangleF Box, Dictionary<int, List<Word>> Texts)>();
        for (int i = 0; i < reads.Count; i++)
            foreach (var row in reads[i].Where(r => r.MiddleY > anchor.MiddleY + 12 * scale).OrderBy(r => r.MiddleY))
            {
                var words = row.Words.Where(w => w.Box.Left > left + 82 * scale && w.Box.Right < right - 50 * scale).ToList();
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
            if (row.Y - last > Gap * scale) break;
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
        var taken = new HashSet<int>();
        foreach (var (key, text, start, n, score) in pairs.ToList())
        {
            var these = Enumerable.Range(start, n).ToList();
            if (lines.ContainsKey(key) || these.Any(taken.Contains)) continue;
            taken.UnionWith(these);
            lines[key] = these.Select(i => rows[i].Box).Aggregate(RectangleF.Union);
            log?.Invoke($"  {score:0.00} y {rows[start].Y:0} x{n} {text.Replace('\n', '/')}");
        }
        foreach (var w in wanted.Where(w => !lines.ContainsKey(w.Key))) log?.Invoke($"  NOT FOUND {w.Text}");

        var found = Rectangle.Round(RectangleF.FromLTRB(left, top, right, last + Under * scale));
        found.Intersect(new Rectangle(Point.Empty, picture.Size));
        log?.Invoke($"area {found}");
        return new(found, lines);
    }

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
