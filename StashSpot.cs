using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace PoETool;

enum StashPlace { None, Stash, Shop }

/// Sees whether the stash or a shop is open. The stash: by the words "Highlight Items" beside its search box. The stash is always at the
/// left of the screen and as high as the game. Sizes are for a game 1440 pixels high.
record StashSpot(StashPlace Place, bool Covered, bool HasText, bool IsMaps)
{
    public bool Open => Place != StashPlace.None;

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
        if (!HasWords(words, scale))
        {
            using var box = Copy(new(game.X + S(ShopMiddle(game.Size) + ShopLeft), game.Y + S(ShopTop), S(ShopWide), S(ShopHigh)));
            return IsShop(box, scale) ? new(StashPlace.Shop, false, HasBright(box, scale, ShopText, ShopTextEnd), false) : new(StashPlace.None, false, false, false);
        }
        using var strip = Copy(new(game.X + S(Left), game.Y + S(StripTop), S(Right - Left), 2));
        using var tiers = Copy(new(game.X + S(TiersLeft), game.Y + S(TiersTop), S(TiersWide), S(TiersHigh)));
        return new(StashPlace.Stash, IsCovered(strip), HasBright(words, scale, BoxLeft - WordsLeft, BoxRight - WordsLeft), TiersSeen(tiers, scale) >= EnoughTiers);
    }

    /// The same in a saved picture.
    public static (StashSpot Spot, double Score, int Tiers) Look(Bitmap picture)
    {
        float scale = TooltipSpot.Scale(picture.Height);
        int S(float v) => (int)MathF.Round(v * scale);
        using var words = picture.Clone(new Rectangle(S(WordsLeft), S(LineTop), S(BoxRight - WordsLeft), S(LineHigh)), PixelFormat.Format32bppPArgb);
        using var strip = picture.Clone(new Rectangle(S(Left), S(StripTop), S(Right - Left), 2), PixelFormat.Format32bppPArgb);
        using var tiers = picture.Clone(new Rectangle(S(TiersLeft), S(TiersTop), S(TiersWide), S(TiersHigh)), PixelFormat.Format32bppPArgb);
        int seen = TiersSeen(tiers, scale, all: true);
        using var box = picture.Clone(new Rectangle(S(ShopMiddle(picture.Size) + ShopLeft), S(ShopTop), S(ShopWide), S(ShopHigh)), PixelFormat.Format32bppPArgb);
        var spot = HasWords(words, scale) ? new StashSpot(StashPlace.Stash, IsCovered(strip), HasBright(words, scale, BoxLeft - WordsLeft, BoxRight - WordsLeft), seen >= EnoughTiers)
            : new(IsShop(box, scale) ? StashPlace.Shop : StashPlace.None, false, HasBright(box, scale, ShopText, ShopTextEnd), false);
        return (spot, spot.Place == StashPlace.Shop ? ShopScore(box, scale) : Score(words, scale), seen);
    }

    // ---- The tab for waystones has a button for each tier at the top, with its Roman numeral. They go by the shape of
    // those: a search turns the tiers without a match grey.

    private const int TiersLeft = 84, TiersTop = 216, TiersWide = 722, TiersHigh = 134, EnoughTiers = 9;
    private const float FirstTier = 116.4f - TiersLeft, NextTier = 93.4f, UpperTiers = 239 - TiersTop, LowerTiers = 326 - TiersTop;
    private const int Dot = 3, DotsAcross = 16, DotsDown = 9;
    private const double SameShape = 0.75;

    /// How bright each part of the numerals is, from I to XVI.
    private static readonly double[][] Numerals = new[]
    {
        "0000000000000000000000013000000000000005f000000011111114c011111111111114c111111100000004c000000000000004d000000011111111311111111111111111111111",
        "00000000000000000000002103100000000000a80f300000111110950e111101111110950e111111000000950e100000000000960e10000011111122031111111111111111111111",
        "0000000000000000000002103012000001100b81f24e010011110a51e04b011111110a51e14b111100000a51e03b000000000a61e14c000011111221311311111111111111111111",
        "0000000000000000000002121002000000001d29601b000011111c04b046011111111c01d192111100000c008980000000000d003f30000011111211041111111111111111111111",
        "000000000000000000000021002000000000009701b100001111113b047011111111111c29211111000000088900000000000003f300000011111110401111111111111111111111",
        "0000000000000000000013001221000001101f215998011111110a70a2961111111114e1a0961111000000f9509600000000009f1096000011111114112211111111111111111111",
        "000000000000000000022002131120001114d00a3f34e0111111e21b0e13c011111197570e13c01100003da10e13c00001111e900e13c01111111321131131111111111111111111",
        "00000000000000000021002120110210009700c3c0870d31113c0473a0850c11110d2913a0850c1100089803a0850c100002f303a0850c1011104111212112111111111111111111",
        "0000000000000000000002112011000000000972d0930000111109409a801111111109512f21111100000940799000000000095370d2000011111222112211111111111111111111",
        "000000000000000000000021031000001111108c0f1111111111111fc411111111111118f01111110000001bf5000000000000845e00000011111131031111111111111111111111",
        "1111111111111111111113112121111122221d4593e12222222224fa23c22222333331e823c23333222223bf13c1222212121b0a82c1222122223222413222223333333333333333",
        "111111111111111111122121211211112222d093971d222222218981851c122222222f22851c122222217a91851c1222111370d2851c111122222222222322223333333333333333",
        "00000000000000001112011111211211112e0a3861d23c112218a71851b22a122221f22851b22b121116a91850b12a1111280d2850c12b1122212222213213222333332233333333",
        "00011000010000001113012121211121221d5593e0f224812223eb13b19618322221d723b24d0a121113be13b11e8411111a0a82b118f01122222231322142223333333333333333",
        "000000000000000011112012211020111111b4389610c01112213c913b13612222221b711d181222111138d1178711111111808712f3111112222213113122222222232222222222",
        "00000000000000001112012211020201111b4488611b2c011222c913b1362a122221b621c1822a1211129d0187802a11110908712f312a0112222131141213122222232222222222",
    }.Select(Known).ToArray();

    /// How many of the sixteen numerals are where they should be.
    private static int TiersSeen(Bitmap tiers, float scale, bool all = false)
    {
        var (pixels, wide) = Pixels(tiers);
        int seen = 0;
        for (int tier = 0; tier < 16; tier++)
        {
            float left = FirstTier + tier % 8 * NextTier - DotsAcross * Dot / 2f, top = (tier < 8 ? UpperTiers : LowerTiers) - DotsDown * Dot / 2f;
            double best = 0;
            // A pixel or two beside it will do.
            for (int dy = -2; dy <= 2 && best < SameShape; dy += 2)
                for (int dx = -2; dx <= 2 && best < SameShape; dx += 2) best = Math.Max(best, Likeness(Dots(pixels, wide, left + dx, top + dy, DotsAcross, DotsDown, scale), Numerals[tier]));
            if (best >= SameShape) seen++;
            // Enough, or no longer possible.
            if (!all && (seen >= EnoughTiers || seen + 15 - tier < EnoughTiers)) break;
        }
        return seen;
    }

    /// How bright each part of a picture is, with `across` parts beside each other.
    public static double[] Dots(byte[] pixels, int wide, float left, float top, int across, int down, float scale, int dot = Dot)
    {
        var dots = new double[across * down];
        int high = pixels.Length / 4 / wide;
        for (int i = 0; i < dots.Length; i++)
        {
            int x0 = (int)MathF.Round((left + i % across * dot) * scale), x1 = Math.Max(x0 + 1, (int)MathF.Round((left + (i % across + 1) * dot) * scale));
            int y0 = (int)MathF.Round((top + i / across * dot) * scale), y1 = Math.Max(y0 + 1, (int)MathF.Round((top + (i / across + 1) * dot) * scale));
            for (int y = Math.Max(0, y0); y < Math.Min(y1, high); y++)
                for (int x = Math.Max(0, x0); x < Math.Min(x1, wide); x++) dots[i] += pixels[(y * wide + x) * 4] + pixels[(y * wide + x) * 4 + 1] + pixels[(y * wide + x) * 4 + 2];
            dots[i] /= (x1 - x0) * (y1 - y0);
        }
        return dots;
    }

    // ---- The shops of vendors and other players share one window, in the middle of what the inventory leaves free. It
    // has no words beside its search box, so it goes by the ends of the box, with the magnifying glass and the cross.

    private const float Inventory = 889, ShopLeft = -183.5f;
    private const int ShopTop = 1152, ShopWide = 370, ShopHigh = 54, ShopEndLeft = 322, ShopText = 44, ShopTextEnd = 310;

    public static float ShopMiddle(Size game) => (game.Width / TooltipSpot.Scale(game.Height) - Inventory) / 2;

    private static readonly double[] ShopStart = Known(
        "200000111100011111111111042222222222031111111111031111222111031127fde411" +
        "02116eb75f310212aa8229610212a622296102127d424d210326fdcbc411034fe4222111" +
        "032952111111031111111111021111111111020000000000022222222222210000000110"), ShopEnd = Known(
        "000000000000000622222222222211123333333333333351111111111111103111111111" +
        "111110311114beeb41111031114caffbb411103011b919a18a11103011ef8117fe111030" +
        "11efa119fe11103011ba17719b111040114a7ff8a41110401114beeb4111104011111111" +
        "111110311111111111111031000000000000003133333333333333211111101111111113");

    private static double[] Known(string dots) => dots.Select(c => (double)Convert.ToInt32(c.ToString(), 16)).ToArray();

    private static bool IsShop(Bitmap box, float scale) => ShopScore(box, scale) >= SameShape;

    private static double ShopScore(Bitmap box, float scale)
    {
        var (pixels, wide) = Pixels(box);
        return Math.Min(Likeness(Dots(pixels, wide, 0, 0, 12, 18, scale), ShopStart), Likeness(Dots(pixels, wide, ShopEndLeft, 0, 16, 18, scale), ShopEnd));
    }

    /// 1 when both go up and down together, however bright or dark they are.
    public static double Likeness(double[] seen, double[] known)
    {
        double a = seen.Average(), b = known.Average(), ab = 0, aa = 0, bb = 0;
        for (int i = 0; i < seen.Length; i++)
        {
            ab += (seen[i] - a) * (known[i] - b);
            aa += (seen[i] - a) * (seen[i] - a);
            bb += (known[i] - b) * (known[i] - b);
        }
        return aa == 0 ? 0 : ab / Math.Sqrt(aa * bb);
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
        return Likeness(seen, known);
    }

    /// What the player typed is much brighter than the game's "Type keywords here...".
    private static bool HasBright(Bitmap words, float scale, int from, int to)
    {
        var (pixels, wide) = Pixels(words);
        int bright = 0;
        for (int y = 0; y < words.Height; y++)
            for (int x = (int)(from * scale); x < Math.Min(wide, to * scale); x++) if (pixels[(y * wide + x) * 4 + 2] > 185) bright++;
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
