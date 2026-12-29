using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace PoETool;

/// Sees whether the stash is open, by the words "Highlight Items" beside its search box. The stash is always at the
/// left of the screen and as high as the game. Sizes are for a game 1440 pixels high.
record StashSpot(bool Open, bool Covered, bool HasText, bool IsMaps)
{
    /// Everything that is looked at: from the strip above our buttons down to the search box.
    private const int Left = 60, Right = 880, StripTop = 1018, LineTop = 1179, LineHigh = 28;
    private const int WordsLeft = 362, Cell = 4, Across = 45, Down = 7, BoxLeft = 552, BoxRight = 820;
    private const double Alike = 0.7;

    /// How orange each cell of the words is.
    private const string Words =
        "011000000013112211011211111111121111121100000" +
        "07218060001a114752011741222112712101011000000" +
        "0920a171683a8537635776881a611294a347286776264" +
        "0965a096481a1937649286482901029361a6691909672" +
        "0920a09286090947648636472910029361a0290909148" +
        "052060529925152432797324257001518348250505273" +
        "000000065731010101947110010110000001100000000";

    /// How bright the empty strip between the stash and our buttons is, every 80 pixels.
    private static readonly int[] Strip = [10, 14, 16, 18, 22, 21, 21, 18, 15, 14, 10];

    /// Looks at the screen: a few small parts of it, so it costs next to nothing.
    public static StashSpot Look(Rectangle game)
    {
        float scale = TooltipSpot.Scale(game.Height);
        int S(float v) => (int)MathF.Round(v * scale);
        using var words = Copy(new(game.X + S(WordsLeft), game.Y + S(LineTop), S(BoxRight - WordsLeft), S(LineHigh)));
        if (!HasWords(words, scale)) return new(false, false, false, false);
        using var strip = Copy(new(game.X + S(Left), game.Y + S(StripTop), S(Right - Left), 2));
        using var tiers = Copy(new(game.X + S(TiersLeft), game.Y + S(TiersTop), S(TiersWide), S(TiersHigh)));
        return new(true, IsCovered(strip), HasBright(words, scale), TiersSeen(tiers, scale) >= EnoughTiers);
    }

    /// The same in a saved picture.
    public static (StashSpot Spot, double Score, int Tiers) Look(Bitmap picture)
    {
        float scale = TooltipSpot.Scale(picture.Height);
        int S(float v) => (int)MathF.Round(v * scale);
        using var words = picture.Clone(new Rectangle(S(WordsLeft), S(LineTop), S(BoxRight - WordsLeft), S(LineHigh)), PixelFormat.Format32bppPArgb);
        using var strip = picture.Clone(new Rectangle(S(Left), S(StripTop), S(Right - Left), 2), PixelFormat.Format32bppPArgb);
        using var tiers = picture.Clone(new Rectangle(S(TiersLeft), S(TiersTop), S(TiersWide), S(TiersHigh)), PixelFormat.Format32bppPArgb);
        int seen = TiersSeen(tiers, scale);
        return (HasWords(words, scale) ? new(true, IsCovered(strip), HasBright(words, scale), seen >= EnoughTiers) : new(false, false, false, false), Score(words, scale), seen);
    }

    // ---- The tab for waystones has a button for each tier at the top: I to V in white, VI to X in yellow, the rest in red.

    private const int TiersLeft = 84, TiersTop = 220, TiersWide = 722, TiersHigh = 126, EnoughTiers = 12;
    private const float FirstTier = 116.4f - TiersLeft, NextTier = 93.4f, UpperTiers = 239 - TiersTop, LowerTiers = 326 - TiersTop;

    /// How many of the sixteen have the right colour.
    private static int TiersSeen(Bitmap tiers, float scale)
    {
        var (pixels, wide) = Pixels(tiers);
        int seen = 0;
        for (int tier = 0; tier < 16; tier++)
        {
            float centre = FirstTier + tier % 8 * NextTier, middle = tier < 8 ? UpperTiers : LowerTiers;
            int white = 0, yellow = 0, red = 0;
            for (int y = Math.Max(0, (int)((middle - 14) * scale)); y < Math.Min(tiers.Height, (middle + 14) * scale); y++)
                for (int x = Math.Max(0, (int)((centre - 24) * scale)); x < Math.Min(wide, (centre + 24) * scale); x++)
                {
                    int at = (y * wide + x) * 4, b = pixels[at], g = pixels[at + 1], r = pixels[at + 2];
                    if (r < 130) continue;
                    if (r > 2 * g && r > 2 * b) red++;
                    else if (g > 0.75 * r && b < 0.7 * r) yellow++;
                    else if (g > 0.85 * r && b > 0.8 * r) white++;
                }
            int right = tier < 5 ? white : tier < 10 ? yellow : red;
            if (right > 25 * scale * scale && right > 2 * (white + yellow + red - right)) seen++;
        }
        return seen;
    }

    private static Bitmap Copy(Rectangle area)
    {
        var picture = new Bitmap(area.Width, area.Height, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(picture);
        g.CopyFromScreen(area.Location, Point.Empty, area.Size);
        return picture;
    }

    private static bool HasWords(Bitmap words, float scale) => Score(words, scale) >= Alike;

    /// How much the cells are like those of the words, 1 at most.
    private static double Score(Bitmap words, float scale)
    {
        var (pixels, wide) = Pixels(words);
        var seen = new double[Across * Down];
        for (int i = 0; i < seen.Length; i++)
        {
            int left = (int)(i % Across * Cell * scale), top = (int)(i / Across * Cell * scale);
            int right = Math.Max(left + 1, (int)((i % Across + 1) * Cell * scale)), bottom = Math.Max(top + 1, (int)((i / Across + 1) * Cell * scale));
            for (int y = top; y < Math.Min(bottom, words.Height); y++)
                for (int x = left; x < right; x++) seen[i] += Math.Max(0, pixels[(y * wide + x) * 4 + 2] - pixels[(y * wide + x) * 4]);
            seen[i] /= (right - left) * (bottom - top);
        }
        var known = Words.Select(c => (double)Convert.ToInt32(c.ToString(), 16)).ToArray();
        double a = seen.Average(), b = known.Average(), ab = 0, aa = 0, bb = 0;
        for (int i = 0; i < seen.Length; i++)
        {
            ab += (seen[i] - a) * (known[i] - b);
            aa += (seen[i] - a) * (seen[i] - a);
            bb += (known[i] - b) * (known[i] - b);
        }
        return aa == 0 ? 0 : ab / Math.Sqrt(aa * bb);
    }

    /// What the player typed is much brighter than the game's "Type keywords here...".
    private static bool HasBright(Bitmap words, float scale)
    {
        var (pixels, wide) = Pixels(words);
        int bright = 0;
        for (int y = 0; y < words.Height; y++)
            for (int x = (int)((BoxLeft - WordsLeft) * scale); x < wide; x++) if (pixels[(y * wide + x) * 4 + 2] > 185) bright++;
        return bright > 60 * scale * scale;
    }

    /// Whether the tooltip of an item reaches down to where our buttons are; it is darker than what is behind it.
    /// The mouse pointer alone is not enough.
    private static bool IsCovered(Bitmap strip)
    {
        const int Every = 20, Most = 4;
        var (pixels, wide) = Pixels(strip);
        int count = (Strip.Length - 1) * 80 / Every;
        var share = new double[count];
        for (int i = 0; i < count; i++)
        {
            int at = i * Every / 80, between = i * Every % 80;
            double usual = Strip[at] + (Strip[at + 1] - Strip[at]) * between / 80.0;
            share[i] = pixels[Math.Min(wide - 1, i * Every * wide / (Right - Left)) * 4 + 2] / usual;
        }
        double middle = Math.Max(0.1, share.Order().ElementAt(count / 2));
        return share.Count(s => s / middle is < 0.55 or > 1.8) > Most;
    }

    private static (byte[] Pixels, int Wide) Pixels(Bitmap picture)
    {
        var data = picture.LockBits(new(Point.Empty, picture.Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        var pixels = new byte[picture.Width * picture.Height * 4];
        for (int y = 0; y < picture.Height; y++) Marshal.Copy(data.Scan0 + y * data.Stride, pixels, y * picture.Width * 4, picture.Width * 4);
        picture.UnlockBits(data);
        return (pixels, picture.Width);
    }
}
