using System.Drawing.Imaging;
using System.Text.RegularExpressions;

namespace PoETool;

/// A reward of the runeshape combinations: how many of what, and the middle of its line, for a game 1440 pixels high.
record RuneReward(string Name, int Count, float Middle, double Each)
{
    public double Whole => Count * Each;
}

/// Finds the book with the runeshape combinations of an expedition, at the left of the screen, and reads the rewards in it.
/// Sizes are for a game 1440 pixels high, and count from where the book is expected to start.
static partial class RuneSpot
{
    /// The lines with the rewards: a line's sides, and the part of all of them that has the names.
    public const float LineLeft = 67, LineRight = 725, LineHigh = 54;
    public static readonly RectangleF Names = new(286, 196, 438, 716);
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

    /// The part of the game's picture with the names.
    public static Rectangle NamesIn(PointF corner, float scale) =>
        new((int)(corner.X + Names.X * scale), (int)(corner.Y + Names.Y * scale), (int)(Names.Width * scale), (int)(Names.Height * scale));

    [GeneratedRegex(@"^\W*([\dlIiOo]{1,4})\s*[xX×]\s*(.+)$")] private static partial Regex Line();

    /// The rewards in a picture of the names. What has no price, or could be read as two things, is left out.
    public static List<RuneReward> Read(Bitmap names, float scale, RuneNames known)
    {
        var rewards = new List<RuneReward>();
        // The text reader likes letters of about 40 pixels.
        foreach (var line in ScreenText.Read(names, new(Point.Empty, names.Size), Math.Max(1, 2 / scale), Cleanup.Paper)[0])
        {
            var parts = Line().Match(line.Text);
            if (!parts.Success || !int.TryParse(Regex.Replace(parts.Groups[1].Value, "[lIi]", "1").Replace('O', '0').Replace('o', '0'), out int count) || count < 1) continue;
            if (known.Find(parts.Groups[2].Value) is { } item) rewards.Add(new(item.Name, count, Names.Y + line.MiddleY / scale, item.Price));
        }
        return rewards;
    }
}

/// Everything with a price by its name, also when a letter or two were misread.
class RuneNames
{
    private readonly List<(string Name, string Plain, string Digits, double Price)> all;

    public RuneNames(Prices prices)
    {
        all = [.. prices.Items.Select(i => (i.Key, Plain(i.Key), Digits(i.Key), i.Value[0]))];
        foreach (var name in prices.Uniques.Values.SelectMany(u => u).Select(u => u[0].GetString()!).Distinct())
            if (RitualPrice.Of(new([name], true, default, 1), prices) is { } price) all.Add((name, Plain(name), Digits(name), price.Least));
    }

    private static string Plain(string name) => string.Concat(name.Where(char.IsLetter)).ToLowerInvariant();
    /// Such as a level, which has to be right.
    private static string Digits(string name) => string.Concat(name.Where(char.IsAsciiDigit));

    public (string Name, double Price)? Find(string read)
    {
        string plain = Plain(read), digits = Digits(read);
        var close = all.Where(a => a.Digits == digits && Math.Abs(a.Plain.Length - plain.Length) <= 3).Select(a => (a.Name, a.Price, Wrong: Distance(a.Plain, plain))).OrderBy(a => a.Wrong).Take(2).ToList();
        if (close.Count == 0 || close[0].Wrong > Math.Min(3, plain.Length / 6) || close.Count > 1 && close[1].Wrong == close[0].Wrong) return null;
        return (close[0].Name, close[0].Price);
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

/// The rewards on the page, read again only when the page looks different and holds still.
class RuneBoard
{
    private const int Dot = 6;
    private const double Other = 6;
    private RuneNames? known;
    private DateTimeOffset pricesOf;
    private double[]? before, read;

    public List<RuneReward> Rewards { get; private set; } = [];

    /// True when something else should be shown now.
    public bool Look(Bitmap names, float scale, Func<Prices> prices)
    {
        int across = (int)(RuneSpot.Names.Width / Dot), down = (int)(RuneSpot.Names.Height / Dot);
        var now = StashSpot.Dots(RitualSpot.Pixels(names), names.Width, 0, 0, across, down, scale, Dot);
        // The change of the line that changed most, so that one other name is enough.
        double Change(double[]? old) => old is null ? double.MaxValue : Enumerable.Range(0, down).Max(y => Enumerable.Range(y * across, across).Average(i => Math.Abs(now[i] - old[i]) / 3));
        bool still = Change(before) < Other;
        before = now;
        if (!still || Change(read) < Other) return false;
        read = now;
        if (known is null || DateTimeOffset.UtcNow - pricesOf > TimeSpan.FromHours(20)) { var newest = prices(); (known, pricesOf) = (new(newest), newest.Date); }
        var rewards = RuneSpot.Read(names, scale, known);
        bool same = rewards.Count == Rewards.Count && rewards.Zip(Rewards).All(p => p.First.Name == p.Second.Name && p.First.Count == p.Second.Count && Math.Abs(p.First.Middle - p.Second.Middle) < 2);
        if (!same) Rewards = rewards;
        return !same;
    }
}
