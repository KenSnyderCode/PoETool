using System.Drawing.Imaging;
using System.Text.RegularExpressions;

namespace PoETool;

/// A reward of the runeshape combinations: how many of what, the middle of its text and where its line is, for a game 1440 pixels
/// high. Free is the empty paper between its runes and its name. Each is null when nobody publishes a price, as for skills;
/// Varies when it is the least of several, as without a level.
record RuneReward(string Name, int Count, float Middle, float Top, float Bottom, RectangleF Free, double? Each, bool Varies)
{
    public double Whole => Count * (Each ?? 0);
}

/// Finds the book with the runeshape combinations of an expedition, at the left of the screen, and reads the rewards in it.
/// Sizes are for a game 1440 pixels high, and count from where the book is expected to start.
static partial class RuneSpot
{
    /// The lines with the rewards: a line's sides, all of the lines, and the part that has the names.
    public const float LineLeft = 67, LineRight = 725;
    public static readonly RectangleF Page = new(LineLeft, 196, LineRight - LineLeft, 716), Names = new(286, 196, 438, 716);
    /// Where the slider goes: the empty end of the page.
    public static readonly PointF SliderTop = new(396, 912);

    private static readonly PointF Usual = new(0, 4);
    private const float TitleLeft = 270, TitleTop = 156;
    private const int Dot = 3, Across = 78, Down = 12, Near = 9;
    private const double Alike = 0.75;

    /// How bright each part of the title "Runeshape Combinations" is.
    private static readonly double[] Title = (
        "cdcadccddddbcdcbbabccccccbcccdbcbcddbbdccdcbdddda8dddddcccdddcccccbacddcdcccbc" +
        "ed007eedeeeeeddddc97ddddcbcddcbdddddb36dcdddeeee98eeceeeedeeedcdccdbccdddddcbd" +
        "ee2e3dddefefedcdde97ddeedddcdddddedd52aeeddeeeee6afd8cdddeeefc2488dddddddeddde" +
        "ee263cde97b8eb4aa27797fd85d047c57eed1cee9596ca7d6a89dc87ced86d4cedd65c6a9eb3ad" +
        "ee05c88d4365d2b63ab425e953d1b6175eea6deb1b35733b636467519d943e5da565a4365e49ee" +
        "de16d9684434b12b65b08482d2d2d4237ee99dd26f57241936b45813862c2d5da65ad5434c35cd" +
        "cb127a43556332ddc770d22881613859eeea5c52a94835244728591740781a6ba52c595634c88e" +
        "bb1a3617658468354195d3914b31bca259cc204614b95883806b4a1b1613a3a267217d694651ac" +
        "bb8baabbbbbcbbcbbaadcccaa9a2ab9bbbcbaabbbbabaabbbbbbbbaabbabbcbbcbacabbbcbabab" +
        "bbaaaaabaabbbbaabbbbaaaaa9928b8bacbb9ababaabbaaaaabbabababbaabbbbbbbbbb9a9aa99" +
        "788888898778888886875676666678699879688999699899879888999998788979989865666656" +
        "454343553466545444433444455554555556444554555466655455555655444454444325533343").Select(c => (double)Convert.ToInt32(c.ToString(), 16)).ToArray();

    /// Where the book starts in the game, in pixels, or null when it is not open. `copy` gives a part of the game's picture.
    public static (PointF Corner, double Score)? Find(Size game, Func<Rectangle, Bitmap> copy)
    {
        float scale = TooltipSpot.Scale(game.Height);
        var area = new Rectangle((int)((Usual.X + TitleLeft - Near) * scale), (int)((Usual.Y + TitleTop - Near) * scale), (int)((Across * Dot + 2 * Near) * scale), (int)((Down * Dot + 2 * Near) * scale));
        using var picture = copy(area);
        var pixels = RitualSpot.Pixels(picture);
        (PointF, double)? best = null;
        double most = Alike;
        for (float dy = 0; dy <= 2 * Near; dy += 1.5f)
            for (float dx = 0; dx <= 2 * Near; dx += 1.5f)
            {
                double score = StashSpot.Likeness(StashSpot.Dots(pixels, area.Width, dx, dy, Across, Down, scale), Title);
                if (score <= most) continue;
                most = score;
                best = (new(area.X + (dx - TitleLeft) * scale, area.Y + (dy - TitleTop) * scale), score);
            }
        return best;
    }

    /// The part of the game's picture with the lines.
    public static Rectangle PageIn(PointF corner, float scale) =>
        new((int)(corner.X + Page.X * scale), (int)(corner.Y + Page.Y * scale), (int)(Page.Width * scale), (int)(Page.Height * scale));

    [GeneratedRegex(@"^\W*([\dlIiOo]{1,4})\s*[xX×]\s+(.+)$")] private static partial Regex Line();

    /// The rewards in a picture of the page.
    public static List<RuneReward> Read(Bitmap page, float scale, RuneNames known)
    {
        var rewards = new List<RuneReward>();
        var pixels = RitualSpot.Pixels(page);
        var light = Light(pixels, page.Size, scale);
        var names = new Rectangle((int)((Names.X - Page.X) * scale), 0, page.Width - (int)((Names.X - Page.X) * scale), page.Height);
        // The text reader likes letters of about 40 pixels.
        foreach (var line in ScreenText.Read(page, names, Math.Max(1, 2 / scale), Cleanup.Paper)[0])
        {
            // Scribbles on the page are not on a line of their own.
            if (LineAround(light, line.MiddleY / scale) is not var (top, bottom)) continue;
            string text = line.Text;
            int count = 1;
            var item = known.Find(text);
            if (item is null && Line().Match(text) is { Success: true } parts && int.TryParse(Regex.Replace(parts.Groups[1].Value, "[lIi]", "1").Replace('O', '0').Replace('o', '0'), out int many) && many > 0)
                (item, text, count) = (known.Find(parts.Groups[2].Value), parts.Groups[2].Value, many);
            rewards.Add(new(item?.Name ?? text, count, Page.Y + line.MiddleY / scale, Page.Y + top, Page.Y + bottom, FreeOf(pixels, page.Width, scale, top, bottom, line.Box.Left / scale), item?.Price, item?.Varies ?? false));
        }
        return rewards;
    }

    /// The paper between the last rune and the name. In a line that is two high the runes are above the name.
    private static RectangleF FreeOf(byte[] pixels, int wide, float scale, float top, float bottom, float name)
    {
        const float First = 76 - LineLeft, Next = 54, Rune = 45, High = 54, Edge = 8;
        const double Drawn = 14;
        bool two = bottom - top > 1.5f * High;
        float end = two ? Page.Width - Edge : name - Edge, start = First;
        // A rune is ink on paper; without one the paper is nearly even.
        while (start + Rune <= end)
        {
            const int Across = 11, Down = 10;
            var dots = StashSpot.Dots(pixels, wide, start + 6, top + 12, Across, Down, scale);
            double middle = dots.Average();
            if (Math.Sqrt(dots.Average(d => (d - middle) * (d - middle))) / 3 < Drawn) break;
            start += Next;
        }
        start += Rune - Next + Edge;
        return new(Page.X + start, Page.Y + top, Math.Max(0, end - start), Math.Min(High, bottom - top));
    }

    /// How light each row of the picture is where a line has only text.
    private static float[] Light(byte[] pixels, Size size, float scale)
    {
        const int From = 393, To = 653;
        var light = new float[(int)(size.Height / scale)];
        for (int y = 0; y < light.Length; y++)
        {
            int row = Math.Min(size.Height - 1, (int)(y * scale)) * size.Width, count = 0;
            for (int x = (int)(From * scale); x < Math.Min(size.Width, To * scale); x++, count++) light[y] += pixels[(row + x) * 4 + 2];
            light[y] /= count;
        }
        return light;
    }

    /// From one dark gap to the next, or null when the text is not on a light strip. The first of the lines can be two high.
    private static (float Top, float Bottom)? LineAround(float[] light, float middle)
    {
        const float Dark = 132;
        const int Text = 14, Least = 48, Most = 115;
        int top = (int)middle - Text, bottom = (int)middle + Text;
        if (top < 0 || bottom >= light.Length) return null;
        while (top > 0 && light[top] >= Dark) top--;
        while (bottom < light.Length - 1 && light[bottom] >= Dark) bottom++;
        // Half scrolled away.
        if (bottom == light.Length - 1) return null;
        return bottom - top is >= Least and <= Most ? (top, bottom) : null;
    }
}

/// Everything with a price by its name, also when a letter or two were misread.
class RuneNames
{
    private readonly List<(string Name, string Plain, string Digits, double Price, bool Varies)> all;

    public RuneNames(Prices prices)
    {
        all = [.. prices.Items.Select(i => (i.Key, Plain(i.Key), Digits(i.Key), i.Value[0], false))];
        // The game does not always say which level it is.
        foreach (var levels in all.Where(a => a.Name.Contains(" (Level ")).GroupBy(a => a.Name[..a.Name.IndexOf(" (Level ")]).ToList())
            all.Add((levels.Key, Plain(levels.Key), "", levels.Min(l => l.Price), true));
        foreach (var name in prices.Uniques.Values.SelectMany(u => u).Select(u => u[0].GetString()!).Distinct())
            if (RitualPrice.Of(new([name], true, default, 1), prices) is { } price) all.Add((name, Plain(name), Digits(name), price.Least, price.Varies));
    }

    private static string Plain(string name) => string.Concat(name.Where(char.IsLetter)).ToLowerInvariant();
    /// Such as a level, which has to be right.
    private static string Digits(string name) => string.Concat(name.Where(char.IsAsciiDigit));

    public (string Name, double Price, bool Varies)? Find(string read)
    {
        string plain = Plain(read), digits = Digits(read);
        var close = all.Where(a => a.Digits == digits && Math.Abs(a.Plain.Length - plain.Length) <= 3).Select(a => (a.Name, a.Price, a.Varies, Wrong: Distance(a.Plain, plain))).OrderBy(a => a.Wrong).Take(2).ToList();
        if (close.Count == 0 || close[0].Wrong > Math.Min(3, plain.Length / 6) || close.Count > 1 && close[1].Wrong == close[0].Wrong) return null;
        return (close[0].Name, close[0].Price, close[0].Varies);
    }

    /// How many letters have to be changed, added or left out.
    private static int Distance(string a, string b)
    {
        var row = Enumerable.Range(0, b.Length + 1).ToArray();
        for (int i = 1; i <= a.Length; i++)
        {
            int corner = row[0];
            row[0] = i;
            for (int j = 1; j <= b.Length; j++) (corner, row[j]) = (row[j], Math.Min(Math.Min(row[j], row[j - 1]) + 1, corner + (a[i - 1] == b[j - 1] ? 0 : 1)));
        }
        return row[^1];
    }
}

/// The rewards on the page. They go away as soon as a name moves, as when the list is scrolled, and are read again once the page
/// has held still for a moment. Our prices are written on the page too, on the paper that was free, so there it does not look.
class RuneBoard
{
    private const int Dot = 6, Other = 25, Few = 2, Settled = 3;
    private const double Alike = 0.7;
    private static readonly int Across = (int)(RuneSpot.Names.Width / Dot), Down = (int)(RuneSpot.Names.Height / Dot);
    private RuneNames? known;
    private DateTimeOffset pricesOf;
    private double[]? before, read;
    private int still;

    public List<RuneReward> Rewards { get; private set; } = [];
    /// The book's own paper, for prices that go beside it. Kept from an earlier page when this one has no room to take it from.
    public RunePaper? Paper { get; private set; }

    /// For another page.
    public void Clear() => (Rewards, read, before, still) = ([], null, null, 0);

    /// True when something else should be shown now.
    public bool Look(Bitmap page, float scale, Func<Prices> prices)
    {
        var now = StashSpot.Dots(RitualSpot.Pixels(page), page.Width, RuneSpot.Names.X - RuneSpot.Page.X, 0, Across, Down, scale, Dot);
        if (read is not null && Rewards.Any(r => HasMoved(r, now, read))) { Clear(); return true; }
        still = before is not null && !IsOther(now, before) ? still + 1 : 0;
        before = now;
        if (still < Settled || read is not null && !IsOther(now, read)) return false;
        if (known is null || DateTimeOffset.UtcNow - pricesOf > TimeSpan.FromHours(20)) { var newest = prices(); (known, pricesOf) = (new(newest), newest.Date); }
        if (Rewards.Count > 0)
        {
            // Perhaps only a line lit up under the mouse.
            using var without = (Bitmap)page.Clone();
            using (var g = Graphics.FromImage(without))
            using (var paper = new SolidBrush(Color.FromArgb(178, 168, 152)))
                foreach (var free in Rewards.Select(r => r.Free)) g.FillRectangle(paper, (free.X - RuneSpot.Page.X) * scale, (free.Y - RuneSpot.Page.Y + 6) * scale, free.Width * scale, (free.Height - 12) * scale);
            if (IsSame(RuneSpot.Read(without, scale, known))) { read = now; return false; }
            Clear();
            return true;
        }
        read = now;
        Rewards = RuneSpot.Read(page, scale, known);
        Paper = RunePaper.From(page, scale, Rewards) ?? Paper;
        return Rewards.Count > 0;
    }

    /// The names are known to be the same, and a lit one can be misread.
    private bool IsSame(List<RuneReward> others) => others.Count == Rewards.Count && others.Zip(Rewards).All(p => p.First.Count == p.Second.Count
        && Math.Abs(p.First.Middle - p.Second.Middle) < 3 && Math.Abs(p.First.Top - p.Second.Top) < 5);

    /// Whether the name is not where it was. A line that only got lighter still has the same letters.
    private bool HasMoved(RuneReward reward, double[] now, double[] then)
    {
        const float Letters = 12;
        var dots = Enumerable.Range(0, now.Length).Where(i => Math.Abs(At(i).Y + Dot / 2 - reward.Middle) < Letters && !IsOurs(At(i))).ToList();
        return dots.Count > 0 && StashSpot.Likeness([.. dots.Select(i => now[i])], [.. dots.Select(i => then[i])]) < Alike;
    }

    /// Whether a letter or more is different, where we don't write.
    private bool IsOther(double[] a, double[] b)
    {
        int count = 0;
        for (int i = 0; i < a.Length; i++)
            if (Math.Abs(a[i] - b[i]) / 3 >= Other && !IsOurs(At(i)) && ++count >= Few) return true;
        return false;
    }

    private static PointF At(int dot) => new(RuneSpot.Names.X + dot % Across * Dot, RuneSpot.Names.Y + dot / Across * Dot);

    private bool IsOurs(PointF dot) => Rewards.Any(r => r.Free.IntersectsWith(new(dot, new(Dot, Dot))) || Math.Abs(dot.Y + Dot / 2 - r.Top) < 11 || Math.Abs(dot.Y + Dot / 2 - r.Bottom) < 11);
}
