using System.Drawing.Imaging;
using System.IO.Compression;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;

namespace PoETool;

/// An item in the ritual's grid. Names has more than one when the game uses one picture for all of them. IsDeferred: the player
/// put it off for later.
record RitualItem(string[] Names, bool Unique, Rectangle Cells, float Likeness, bool IsDeferred = false);

/// Finds the window with the favours of a ritual and copies its grid. Sizes are for a game 1440 pixels high.
static class RitualSpot
{
    public const float Cell = 70.2f;
    public const int Across = 12, Down = 10;
    /// From the middle of the window to the left of the grid and of the title.
    private const float GridLeft = -426.9f, TitleLeft = -85.5f;
    private const float GridTop = 355, TitleTop = 185;
    private const int Dot = 3, TitleAcross = 54, TitleDown = 13, Near = 9;
    private const double Alike = 0.75;

    /// How bright each part of the title "Favours" is.
    private static readonly double[] Title = (
        "babcb9788888aaa99aaaabbba77878799aaaabbabdc9988abab898" + "aacdbbbabaaabbcbbbabbcdbbbaa9aabbbbbbbb9aaaaacabcdba88" +
        "bcdacb5554deddddddcccdbcbcdcddecddbcccbcaaabbcbbbacb88" + "bddddd37eaeeecbeeadcddadddabeedadedacdb99baaa99cccdca9" +
        "deefee37eeeed15ee28eec2ea3835ee1bee69d53629a6654eecb9b" + "efeffe36bbee881dd93ee89d1eed1ae2aff7ad65d66b28bccebbcb" +
        "eeeeff347aee4e29ed1ce3ea3ffe37e2bee7ad66c48b904bcdbccb" + "dedeff38efea3634ee56a7e92ffe48d2bed6ac6326ccc932bddb9a" +
        "eefefe38efe5cec0cea15ded0aed2cd39ed5bc6591acdba0acdbba" + "efeeed37ded4ddd37dd25dee8174adda1646dc55c72b6445adcba9" +
        "deededeeddeddcdccddbceeeedbedbdccbcbccbbcbccdbab9acb87" + "cdddcbdcdddedddccddddededddcdcdccddccccbbbcbccdabb98a8" +
        "db9ccbabcbcccdccabccdddeeddbbabcabcbcccbbaacbcddcbaa9a").Select(c => (double)Convert.ToInt32(c.ToString(), 16)).ToArray();

    /// The window is in the middle of what an open inventory leaves free, or of the screen.
    private static float[] Middles(Size game) => [StashSpot.ShopMiddle(game), game.Width / TooltipSpot.Scale(game.Height) / 2];

    /// Where the grid is in the game, in pixels, or null when the window is not open. `copy` gives a part of the game's picture.
    public static (PointF Corner, double Score)? Find(Size game, Func<Rectangle, Bitmap> copy)
    {
        float scale = TooltipSpot.Scale(game.Height);
        (PointF, double)? best = null;
        double most = Alike;
        foreach (float middle in Middles(game))
        {
            var area = new Rectangle((int)((middle + TitleLeft - Near) * scale), (int)((TitleTop - 3) * scale), (int)((TitleAcross * Dot + 2 * Near) * scale), (int)((TitleDown * Dot + 6) * scale));
            if (area.X < 0 || area.Right > game.Width) continue;
            using var picture = copy(area);
            var pixels = Pixels(picture);
            for (int dy = 0; dy <= 6; dy += 3)
                for (float dx = 0; dx <= 2 * Near; dx += 1.5f)
                {
                    double score = StashSpot.Likeness(StashSpot.Dots(pixels, area.Width, dx, dy, TitleAcross, TitleDown, scale), Title);
                    if (score <= most) continue;
                    most = score;
                    best = (new(area.X + (dx - TitleLeft + GridLeft) * scale, area.Y + (dy + GridTop - TitleTop) * scale), score);
                }
        }
        return best;
    }

    /// The part of the game's picture with the grid, and a little around it.
    public static Rectangle Around(PointF corner, float scale)
    {
        int edge = (int)MathF.Ceiling(4 * scale);
        return new((int)corner.X - edge, (int)corner.Y - edge, (int)MathF.Ceiling(Across * Cell * scale) + 2 * edge, (int)MathF.Ceiling(Down * Cell * scale) + 2 * edge);
    }

    public static byte[] Pixels(Bitmap picture)
    {
        var data = picture.LockBits(new(Point.Empty, picture.Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        var pixels = new byte[picture.Width * picture.Height * 4];
        for (int y = 0; y < picture.Height; y++) Marshal.Copy(data.Scan0 + y * data.Stride, pixels, y * picture.Width * 4, picture.Width * 4);
        picture.UnlockBits(data);
        return pixels;
    }
}

/// The grid as 12 by 12 dots for each cell, with red, green and blue for each.
class RitualDots
{
    public const int PerCell = 12, Wide = RitualSpot.Across * PerCell, High = RitualSpot.Down * PerCell;
    public readonly float[] Values = new float[Wide * High * 3];

    /// `left` and `top`: where the grid starts in the picture.
    public RitualDots(byte[] pixels, int wide, float left, float top, float scale)
    {
        int high = pixels.Length / 4 / wide;
        float dot = RitualSpot.Cell * scale / PerCell;
        for (int row = 0; row < High; row++)
        {
            int y0 = Math.Clamp((int)MathF.Round(top + row * dot), 0, high - 1), y1 = Math.Clamp((int)MathF.Round(top + (row + 1) * dot), y0 + 1, high);
            for (int column = 0; column < Wide; column++)
            {
                int x0 = Math.Clamp((int)MathF.Round(left + column * dot), 0, wide - 1), x1 = Math.Clamp((int)MathF.Round(left + (column + 1) * dot), x0 + 1, wide);
                int red = 0, green = 0, blue = 0;
                for (int y = y0; y < y1; y++)
                    for (int x = x0, at = (y * wide + x0) * 4; x < x1; x++, at += 4) (blue, green, red) = (blue + pixels[at], green + pixels[at + 1], red + pixels[at + 2]);
                float count = (x1 - x0) * (y1 - y0);
                int to = (row * Wide + column) * 3;
                (Values[to], Values[to + 1], Values[to + 2]) = (red / count, green / count, blue / count);
            }
        }
    }

    public float this[int x, int y, int colour] => Values[(y * Wide + x) * 3 + colour];

    /// Whether there is something in the cell; an empty one is nearly black all over.
    public bool IsFull(int column, int row)
    {
        for (int colour = 0; colour < 3; colour++)
        {
            float sum = 0, squares = 0;
            int count = 0;
            for (int y = 1; y < PerCell - 1; y++)
                for (int x = 1; x < PerCell - 1; x++, count++)
                {
                    float v = this[column * PerCell + x, row * PerCell + y, colour];
                    (sum, squares) = (sum + v, squares + v * v);
                }
            if (squares / count - sum / count * (sum / count) > 81) return true;
        }
        return false;
    }

    /// The red of an empty cell but for its edge: a faint flower.
    private static readonly double[] Nothing = [.. Convert.FromHexString(
        "04030405080705040304050505070303060506050508090406050309080506070606070706060706060305080707080603060504060709090806030505060405" +
        "080805040605040709070606070a06040406070405050706060406060505060606050507").Select(b => (double)b)];

    /// Whether the cell is empty and in the open. A tooltip is as dark, but has no flower.
    public bool IsEmpty(int column, int row)
    {
        const int Inner = PerCell - 2;
        var red = new double[Inner * Inner];
        for (int i = 0; i < red.Length; i++) red[i] = this[column * PerCell + 1 + i % Inner, row * PerCell + 1 + i / Inner, 0];
        return StashSpot.Likeness(red, Nothing) > 0.6;
    }

    /// Whether nothing in the cell has a colour, but for what is behind the item: the game shows what the player can't afford in grey.
    public bool IsGrey(int column, int row)
    {
        // Two of the three colours are the same everywhere; which two depends on what is behind it.
        foreach (var (a, b) in new[] { (0, 1), (1, 2), (0, 2) })
        {
            float apart = 0;
            for (int y = 2; y < PerCell - 2; y++)
                for (int x = 2; x < PerCell - 2; x++) apart += Math.Abs(this[column * PerCell + x, row * PerCell + y, a] - this[column * PerCell + x, row * PerCell + y, b]);
            if (apart / ((PerCell - 4) * (PerCell - 4)) < 3) return true;
        }
        return false;
    }

    /// Whether the cell has the line above it and at its left of an item that was put off for later: gold, or grey.
    public bool IsMarked(int column, int row)
    {
        float above = 0, beside = 0;
        for (int i = 4; i < 9; i++)
        {
            int x = column * PerCell, y = row * PerCell;
            above += this[x + i, y, 0];
            beside += this[x, y + i, 0];
        }
        return above / 5 > 28 && beside / 5 > 28;
    }
}

/// Knows items by their pictures: data/pictures.bin, made by tools/build_pictures.py.
class RitualPictures
{
    private const int N = RitualDots.PerCell;
    /// On real screens the right picture gets 0.89 or more, and the best wrong one 0.85.
    private const float Alike = 0.88f;
    /// Without colours some pictures are nearly the same. When the best two are this close it can be either.
    private const float Doubt = 0.015f;
    /// Some items are the same model with another glow, such as most omens: their outlines are at least this alike, and so are they
    /// without colours. The ones that aren't are 0.90 and 0.80 at most among the omens.
    private const float SameOutline = 0.91f, SameModel = 0.85f;
    /// Between two of those, 1 is exactly the one and 0 is in the middle.
    private const float Sure = 0.5f;
    /// The game's tooltip lets a little of what is under it through. So a picture also has to be this strong, against how it is in the open.
    private const float Clear = 0.45f;
    /// What is behind an item: blue, red for one the character can't use, green under the mouse.
    private static readonly Vector3[] Behind = [new(4, 4, 30), new(43, 3, 3), new(4, 29, 4)];

    private record Kind(string[] Names, bool Unique, byte[] Dots);
    /// Pictures of one size, each made ready to compare: the average is 0 and the length 1.
    private class Sheet(int wide, int high, bool unique, List<Kind> kinds)
    {
        public readonly int Wide = wide, High = high;
        public readonly List<Kind> Kinds = kinds;
        public readonly bool[] Mask = MaskOf(wide, high, unique, false), MarkedMask = MaskOf(wide, high, unique, true);
        private readonly Dictionary<int, int[]> twins = [];
        /// The other kinds that are the same model.
        public int[] Twins(int kind)
        {
            if (twins.TryGetValue(kind, out var known)) return known;
            var grey = Ready(false, true);
            float[] Outline(Kind k)
            {
                var dots = new float[k.Dots.Length / 4 * 3];
                for (int i = 0; i < dots.Length; i++) dots[i] = k.Dots[i / 3 * 4 + 3];
                Normalise(dots, Mask);
                return dots;
            }
            var outline = Outline(Kinds[kind]);
            return twins[kind] = [.. Enumerable.Range(0, Kinds.Count).Where(i => i != kind && Product(grey[i].Dots, grey[kind].Dots) > SameModel && Product(Outline(Kinds[i]), outline) > SameOutline)];
        }
        private readonly (float[] Dots, float Length)[]?[] ready = new (float[], float)[4][];
        /// Every kind on the first background, then on the second and the third.
        public (float[] Dots, float Length)[] Ready(bool isMarked, bool grey) => ready[(isMarked ? 1 : 0) + (grey ? 2 : 0)] ??= Make(isMarked ? MarkedMask : Mask, grey);
        private (float[] Dots, float Length)[] Make(bool[] mask, bool grey) => [.. Behind.SelectMany(behind => Kinds.Select(k =>
        {
            var dots = new float[k.Dots.Length / 4 * 3];
            float Ink(int dot, int colour) => grey ? 0.7f * (0.299f * k.Dots[dot] + 0.587f * k.Dots[dot + 1] + 0.114f * k.Dots[dot + 2]) : k.Dots[dot + colour];
            for (int i = 0; i < dots.Length; i++) dots[i] = Ink(i / 3 * 4, i % 3) + (1 - k.Dots[i / 3 * 4 + 3] / 255f) * behind[i % 3];
            return (dots, Normalise(dots, mask));
        }))];
    }

    private readonly List<Sheet> sheets = [];
    public int Count { get; }

    public RitualPictures(string path)
    {
        using var file = File.OpenRead(path);
        using var unpacked = new BinaryReader(new BufferedStream(new GZipStream(file, CompressionMode.Decompress), 1 << 16));
        var bySize = new Dictionary<(int, int, bool), List<Kind>>();
        while (true)
        {
            var head = unpacked.ReadBytes(5);
            if (head.Length < 5) break;
            var names = Encoding.UTF8.GetString(unpacked.ReadBytes(head[3] | head[4] << 8)).Split('|');
            var dots = unpacked.ReadBytes(head[1] * head[2] * N * N * 4);
            var key = ((int)head[1], (int)head[2], head[0] == 1);
            if (!bySize.TryGetValue(key, out var kinds)) bySize[key] = kinds = [];
            kinds.Add(new(names, head[0] == 1, dots));
            Count++;
        }
        foreach (var ((wide, high, unique), kinds) in bySize) sheets.Add(new(wide, high, unique, kinds));
    }

    /// Leaves out the number of a stack, the corners of the frame around a unique, and all of the frame of an item put off for later.
    private static bool[] MaskOf(int wide, int high, bool unique, bool marked)
    {
        int w = wide * N, h = high * N;
        var mask = new bool[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                mask[y * w + x] = marked ? x >= 2 && y >= 2 && x < w - 2 && y < h - 2 && !(x < 4 && y < 4) && !(x >= w - 6 && y >= h - 6)
                    : unique ? !(x < 3 && y < 3) && !(x >= w - 3 && y >= h - 3) : !(x < 4 && y < 4);
        return mask;
    }

    /// Gives back how strong it was: 0 when it is all one colour.
    private static float Normalise(float[] dots, bool[] mask)
    {
        int count = 0;
        Vector3 sum = default;
        for (int i = 0; i < mask.Length; i++) if (mask[i]) { sum += new Vector3(dots[3 * i], dots[3 * i + 1], dots[3 * i + 2]); count++; }
        sum /= count;
        float length = 0;
        for (int i = 0; i < mask.Length; i++)
            for (int c = 0; c < 3; c++)
            {
                ref float v = ref dots[3 * i + c];
                v = mask[i] ? v - sum[c] : 0;
                length += v * v;
            }
        length = MathF.Sqrt(length);
        if (length < 1) return 0;
        for (int i = 0; i < dots.Length; i++) dots[i] /= length;
        return length;
    }

    private static float Product(float[] a, float[] b)
    {
        var sum = Vector<float>.Zero;
        int i = 0;
        for (; i <= a.Length - Vector<float>.Count; i += Vector<float>.Count) sum += new Vector<float>(a, i) * new Vector<float>(b, i);
        float all = Vector.Sum(sum);
        for (; i < a.Length; i++) all += a[i] * b[i];
        return all;
    }

    /// The items in the cells that are `free`. `shifted` has the same grid from a pixel or two beside it, the grid itself first.
    public List<RitualItem> Find(RitualDots[] shifted, bool[,] free)
    {
        const int Closest = 12;
        var found = new List<RitualItem>();
        foreach (var sheet in sheets)
            for (int row = 0; row + sheet.High <= RitualSpot.Down; row++)
                for (int column = 0; column + sheet.Wide <= RitualSpot.Across; column++)
                {
                    bool possible = true, any = false;
                    for (int y = row; y < row + sheet.High; y++)
                        for (int x = column; x < column + sheet.Wide; x++) { possible &= free[x, y]; any |= possible && shifted[0].IsFull(x, y); }
                    if (!possible || !any) continue;
                    bool marked = shifted[0].IsMarked(column, row);
                    bool grey = true;
                    for (int y = row; y < row + sheet.High; y++) for (int x = column; x < column + sheet.Wide; x++) grey &= shifted[0].IsGrey(x, y);
                    // Some things are grey anyway, so then it can be either.
                    (float[] Dots, float Length)[] ready = grey ? [.. sheet.Ready(marked, false), .. sheet.Ready(marked, true)] : sheet.Ready(marked, false);
                    var likeness = new float[ready.Length];
                    IEnumerable<int> which = Enumerable.Range(0, ready.Length);
                    for (int s = 0; s < shifted.Length; s++)
                    {
                        if (Cut(shifted[s], column, row, sheet, marked) is not var (seen, length)) break;
                        foreach (int i in which) if (length > Clear * ready[i].Length) likeness[i] = Math.Max(likeness[i], Product(seen, ready[i].Dots));
                        // Only the ones that come close are worth a better look.
                        if (s == 0) which = [.. which.OrderByDescending(i => likeness[i]).Take(Closest).Where(i => likeness[i] > 0.6f)];
                    }
                    int best = Array.IndexOf(likeness, likeness.Max());
                    var kind = sheet.Kinds[best % sheet.Kinds.Count];
                    if (likeness[best] < Alike) continue;
                    // The ones it can be as well: without colours every twin, else the twins that it is nearly as much like.
                    int chosen = best % sheet.Kinds.Count, behind = best - chosen;
                    var others = sheet.Twins(chosen).Where(i => grey || Between(ready[best].Dots, ready[behind + i].Dots, i) < Sure);
                    float Between(float[] a, float[] b, int other) => (likeness[best] - Likeness(other)) / Math.Max(0.001f, 1 - Product(a, b));
                    float Likeness(int other)
                    {
                        // It may not have been worth the better look.
                        for (int s = 1; s < shifted.Length; s++)
                            if (Cut(shifted[s], column, row, sheet, marked) is var (seen, _)) likeness[behind + other] = Math.Max(likeness[behind + other], Product(seen, ready[behind + other].Dots));
                        return likeness[behind + other];
                    }
                    if (grey) others = others.Concat(Enumerable.Range(0, ready.Length).Where(i => likeness[best] - likeness[i] < Doubt).Select(i => i % sheet.Kinds.Count));
                    string[] names = [.. kind.Names, .. others.ToList().SelectMany(i => sheet.Kinds[i].Names).Distinct().Except(kind.Names)];
                    found.Add(new(names, kind.Unique, new(column, row, sheet.Wide, sheet.High), likeness[best], marked));
                }
        // A part of a big picture can look like a small one, so the most alike goes first.
        var kept = new List<RitualItem>();
        foreach (var item in found.OrderByDescending(f => f.Likeness)) if (!kept.Any(k => k.Cells.IntersectsWith(item.Cells))) kept.Add(item);
        return kept;
    }

    private static (float[] Dots, float Length)? Cut(RitualDots from, int column, int row, Sheet sheet, bool marked)
    {
        int w = sheet.Wide * N, h = sheet.High * N;
        var dots = new float[w * h * 3];
        for (int y = 0; y < h; y++) Array.Copy(from.Values, ((row * N + y) * RitualDots.Wide + column * N) * 3, dots, y * w * 3, w * 3);
        return Normalise(dots, marked ? sheet.MarkedMask : sheet.Mask) is > 0 and var length ? (dots, length) : null;
    }
}

/// What is in the ritual's grid, kept up to date from one look at the screen to the next. An item is only shown while it can be
/// seen: not under the game's tooltip. Our own prices are on the screen too, so nothing is looked up from where one is shown.
class RitualBoard(RitualPictures pictures)
{
    private const int N = RitualDots.PerCell;
    /// How much of the bottom of an item our price can cover, and how far our frame comes in, in dots.
    public const int Price = 4, Frame = 1;
    /// And how much of the upper right corner of one that has to be checked.
    public const int Corner = 4;
    private const double Same = 0.93;
    private const float Still = 5;
    /// How much redder the dot with the top of the sign on a deferred item is, just above where our price goes.
    private const float Sign = 30;
    /// How many looks an item has to be gone for.
    private const int Gone = 4;

    private class Known(RitualItem item, float[] looks) { public readonly RitualItem Item = item; public readonly float[] Looks = looks; public bool Shown = true; public float Sign; public int Gone; }

    private readonly List<Known> known = [];
    private RitualDots? before, tried;

    /// Also what is under a tooltip now.
    public IEnumerable<RitualItem> All => known.Select(k => k.Item);
    /// What was bought or deferred since the last look: one item that left its place while the others stayed.
    public RitualItem? Left { get; private set; }

    public IEnumerable<RitualItem> Shown => known.Where(k => k.Shown).Select(k => k.Item);

    /// True when something else should be shown now.
    public bool Look(byte[] pixels, int wide, float left, float top, float scale)
    {
        var now = new RitualDots(pixels, wide, left, top, scale);
        bool changed = false;
        foreach (var k in known)
        {
            bool shown = Likeness(Inside(now, k.Item), k.Looks) >= Same;
            changed |= shown != k.Shown;
            k.Shown = shown;
            k.Gone = !shown && Cells(k.Item).All(c => now.IsEmpty(c.X, c.Y)) ? k.Gone + 1 : 0;
        }
        var gone = known.Where(k => k.Gone >= Gone).ToList();
        // When more go at once, the favours were rerolled. While something else is under a tooltip it can't tell yet.
        Left = gone.Count == 1 && known.Count(k => !k.Shown) == 1 ? gone[0].Item : null;
        if (Left is not null || gone.Count > 1) known.RemoveAll(gone.Contains);
        // The sign appeared or went away, so look at it again without our price on it.
        if (known.RemoveAll(k => k.Shown && Math.Abs(SignOf(now, k.Item) - k.Sign) > Sign) > 0) { tried = before = null; return true; }
        var free = new bool[RitualSpot.Across, RitualSpot.Down];
        bool wanted = false, still = before is not null;
        for (int y = 0; y < RitualSpot.Down; y++)
            for (int x = 0; x < RitualSpot.Across; x++)
            {
                free[x, y] = !known.Any(k => k.Shown && k.Item.Cells.Contains(x, y));
                if (!free[x, y]) continue;
                bool full = now.IsFull(x, y);
                // Until it holds still: a tooltip on its way, a new set of items, or our own price that is just going away.
                still = still && (!full || Difference(now, before!, x, y) < Still);
                wanted |= full && (tried is null || Difference(now, tried, x, y) >= Still);
            }
        before = now;
        if (!wanted || !still) return changed;
        tried = now;
        float step = 2 * scale;
        RitualDots[] shifted = [now, .. from dy in new[] { -1, 0, 1 } from dx in new[] { -1, 0, 1 } where dx != 0 || dy != 0 select new RitualDots(pixels, wide, left + dx * step, top + dy * step, scale)];
        foreach (var item in pictures.Find(shifted, free))
        {
            known.RemoveAll(k => k.Item.Cells.IntersectsWith(item.Cells));
            known.Add(new(item, Inside(now, item)) { Sign = SignOf(now, item) });
            changed = true;
        }
        return changed;
    }

    private static float SignOf(RitualDots dots, RitualItem item) => dots[item.Cells.Right * N - 3, item.Cells.Bottom * N - 5, 0];

    private static IEnumerable<Point> Cells(RitualItem item) =>
        from y in Enumerable.Range(item.Cells.Y, item.Cells.Height) from x in Enumerable.Range(item.Cells.X, item.Cells.Width) select new Point(x, y);

    /// The dots of an item that we never draw on. Only their red: under the mouse the blue behind an item turns green.
    private static float[] Inside(RitualDots dots, RitualItem item)
    {
        var cells = item.Cells;
        bool corner = item.Unique || item.Names.Length > 1;
        var inside = new List<float>();
        for (int y = cells.Top * N + Frame; y < cells.Bottom * N - Price; y++)
            for (int x = cells.Left * N + Frame; x < cells.Right * N - Frame; x++)
                if (!corner || x < cells.Right * N - Corner || y >= cells.Top * N + Corner) inside.Add(dots[x, y, 0]);
        return [.. inside];
    }

    private static float Difference(RitualDots a, RitualDots b, int column, int row)
    {
        float sum = 0;
        for (int y = row * N; y < (row + 1) * N; y++)
            for (int i = (y * RitualDots.Wide + column * N) * 3, end = i + N * 3; i < end; i++) sum += Math.Abs(a.Values[i] - b.Values[i]);
        return sum / (N * N * 3);
    }

    private static double Likeness(float[] a, float[] b)
    {
        double ma = a.Average(), mb = b.Average(), ab = 0, aa = 0, bb = 0;
        for (int i = 0; i < a.Length; i++)
        {
            ab += (a[i] - ma) * (b[i] - mb);
            aa += (a[i] - ma) * (a[i] - ma);
            bb += (b[i] - mb) * (b[i] - mb);
        }
        // Faint under a tooltip is not the same.
        return aa < 0.36 * bb || bb == 0 ? 0 : ab / Math.Sqrt(aa * bb);
    }
}
