using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace PoETool;

/// A piece of the paper that the runeshape combinations are on, taken from the game's own picture, for scraps that look the same.
class RunePaper
{
    /// A scrap: its size, and where it starts, which is after the book's scroll bar. The last bit on the right is its shadow.
    public const float Left = RuneSpot.LineRight + 30, Wide = 98, High = 44;
    public const float Shadow = 3;

    private readonly byte[] pixels;
    private readonly int wide, high;

    private RunePaper(byte[] pixels, int wide, int high) => (this.pixels, this.wide, this.high) = (pixels, wide, high);

    /// From the line with the most room, or null when none has enough.
    public static RunePaper? From(Bitmap page, float scale, List<RuneReward> rewards)
    {
        const float Least = 60, Edge = 9;
        if (rewards.Count == 0) return null;
        var free = rewards.MaxBy(r => r.Free.Width)!.Free;
        if (free.Width < Least) return null;
        var part = Rectangle.Intersect(new(Point.Empty, page.Size), Rectangle.Round(new RectangleF((free.X - RuneSpot.Page.X) * scale, (free.Y - RuneSpot.Page.Y + Edge) * scale, (free.Width - 4) * scale, (free.Height - 2 * Edge) * scale)));
        if (part.Width < 8 || part.Height < 8) return null;
        using var piece = page.Clone(part, PixelFormat.Format32bppPArgb);
        return new(RitualSpot.Pixels(piece), piece.Width, piece.Height);
    }

    /// Until there was room somewhere.
    public static RunePaper Plain { get; } = MakePlain();

    private static RunePaper MakePlain()
    {
        const int Wide = 160, High = 40;
        var pixels = new byte[Wide * High * 4];
        for (int i = 0; i < Wide * High; i++)
        {
            float light = 0.88f + 0.14f * RuneMagic.Noise(i % Wide / 3f, i / Wide / 25f) + 0.08f * RuneMagic.Noise(i % Wide / 20f, i / Wide / 12f);
            (pixels[i * 4], pixels[i * 4 + 1], pixels[i * 4 + 2], pixels[i * 4 + 3]) = ((byte)(148 * light), (byte)(164 * light), (byte)(174 * light), 255);
        }
        return new(pixels, Wide, High);
    }

    /// With torn, darker edges and a shadow. `which` makes them different from each other.
    public Bitmap Scrap(float scale, int which)
    {
        int across = (int)(Wide * scale), down = (int)(High * scale), start = which * 53 % wide;
        var to = new byte[across * down * 4];
        for (int y = 0; y < down; y++)
            for (int x = 0; x < across; x++)
            {
                float inside = Inside(x / scale, y / scale, which), paper = Math.Clamp(inside * scale + 0.5f, 0, 1);
                float shade = 0.55f * Math.Clamp(Inside(x / scale - Shadow, y / scale - Shadow, which) / 4 + 0.3f, 0, 1);
                // Darkest at the very edge, as on the game's own strips.
                float light = 0.5f + 0.5f * Math.Clamp(inside / 4, 0, 1);
                int from = (Mirrored(y, high) * wide + Mirrored(x + start, wide)) * 4, at = (y * across + x) * 4;
                for (int c = 0; c < 3; c++) to[at + c] = (byte)(pixels[from + c] * light * paper);
                to[at + 3] = (byte)(255 * (paper + (1 - paper) * shade));
            }
        var picture = new Bitmap(across, down, PixelFormat.Format32bppPArgb);
        var data = picture.LockBits(new(0, 0, across, down), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
        for (int y = 0; y < down; y++) Marshal.Copy(to, y * across * 4, data.Scan0 + y * data.Stride, across * 4);
        picture.UnlockBits(data);
        return picture;
    }

    /// How far from the torn edge.
    private static float Inside(float x, float y, int which)
    {
        float Torn(float along, int side) => 2.2f * RuneMagic.Noise(along / 7 + which % 100, side) + 0.9f * RuneMagic.Noise(along / 1.7f, which % 100 + side);
        if (x < 0 || y < 0) return -1;
        return Math.Min(Math.Min(x - Torn(y, 1), Wide - Shadow - 1 - x - Torn(y, 2)), Math.Min(y - Torn(x, 3), High - Shadow - 1 - y - Torn(x, 4)));
    }

    private static int Mirrored(int at, int size)
    {
        at %= 2 * size;
        return at < size ? at : 2 * size - 1 - at;
    }
}
