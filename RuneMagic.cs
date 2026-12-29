using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace PoETool;

/// How a price looks by what it is worth, in the colours of the game's own runes: blue, then purple, then gold. Bold is how much
/// wider its strokes are, and Sparks how many there are at most.
record RuneRank(Color Ink, Color Glow, Color Spark, float Bold, float Size, int Sparks)
{
    private static readonly RuneRank
        Little = new(Rgb(0x40382e), Rgb(0x4f9fac), Rgb(0x8fd8dc), 0, 24, 2),
        Some = new(Rgb(0x16110c), Rgb(0x1cc4d8), Rgb(0x6ff2dc), 0.5f, 25, 6),
        Much = new(Rgb(0x3f1080), Rgb(0x9a4dff), Rgb(0xc99bff), 0.9f, 26, 10),
        Most = new(Rgb(0x7a4400), Rgb(0xf0a010), Rgb(0xffdc78), 1.2f, 27, 15);

    /// From 10 exalted, from a quarter of a divine, and from a whole one.
    public static RuneRank Of(double exalted, double divine) =>
        divine > 0 && exalted >= divine ? Most : divine > 0 && exalted >= Math.Max(10, divine / 4) ? Much : exalted >= 10 ? Some : Little;

    private static Color Rgb(int rgb) => Color.FromArgb(255, Color.FromArgb(rgb));
}

/// Lets the prices on the runeshape combinations appear: they burn into the paper from left to right in the colour of their
/// rank, grain by grain, cool down to ink, and leave a few
/// sparks, never the same ones twice.
static class RuneMagic
{
    private const double Line = 0.8, Wait = 0.05;
    private const float Soft = 0.4f;

    /// In seconds.
    public static double Lasts(int lines) => Line + Wait * (lines - 1);

    public static Bitmap Appear(Bitmap whole, List<RuneReward> rewards, List<RuneRank> ranks, float scale, double seconds, int seed)
    {
        int wide = whole.Width, high = whole.Height;
        var from = RitualSpot.Pixels(whole);
        var to = new byte[from.Length];
        for (int i = 0; i < rewards.Count; i++)
        {
            float done = Done(seconds, i);
            if (done <= 0) continue;
            var reward = rewards[i];
            var glow = ranks[i].Glow;
            float start = reward.Free.X * scale, half = 150 * scale, grain = 5 * scale;
            int top = Math.Max(0, (int)((reward.Top - 5) * scale)), bottom = Math.Min(high, (int)((reward.Bottom + 5) * scale));
            for (int y = top; y < bottom; y++)
                for (int x = 0; x < wide; x++)
                {
                    int at = (y * wide + x) * 4;
                    if (from[at + 3] == 0) continue;
                    float along = Math.Max(0, x - start), when = 0.5f * along / (along + half) + 0.5f * Noise(x / grain, y / grain);
                    float heat = (done * (1 + Soft) - when) / Soft;
                    if (heat <= 0) continue;
                    float seen = Math.Min(1, heat * 3), cool = Math.Clamp(heat * 1.4f - 0.4f, 0, 1);
                    // The paper of a scrap only gets a hint of it.
                    if (x >= RunePaper.Left * scale) cool = 0.75f + 0.25f * cool;
                    float lit = (1 - cool) * from[at + 3] / 255f;
                    to[at] = (byte)(seen * (from[at] * cool + glow.B * lit));
                    to[at + 1] = (byte)(seen * (from[at + 1] * cool + glow.G * lit));
                    to[at + 2] = (byte)(seen * (from[at + 2] * cool + glow.R * lit));
                    to[at + 3] = (byte)(seen * from[at + 3]);
                }
        }
        var picture = new Bitmap(wide, high, PixelFormat.Format32bppPArgb);
        var data = picture.LockBits(new(0, 0, wide, high), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
        for (int y = 0; y < high; y++) Marshal.Copy(to, y * wide * 4, data.Scan0 + y * data.Stride, wide * 4);
        picture.UnlockBits(data);
        using var g = Graphics.FromImage(picture);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.ScaleTransform(scale, scale);
        for (int i = 0; i < rewards.Count; i++) Sparks(g, rewards[i], ranks[i], seed + i * 97, Done(seconds, i));
        return picture;
    }

    private static float Done(double seconds, int line) => (float)Math.Clamp((seconds - line * Wait) / Line, 0, 1);

    /// They rise from where it burns, each in its own way, and stay on the free paper.
    private static void Sparks(Graphics g, RuneReward reward, RuneRank rank, int seed, float done)
    {
        const float Text = 85;
        var area = reward.Free;
        if (done is <= 0 or >= 1 || area.Width < 40) return;
        g.SetClip(area);
        int many = (int)MathF.Round(rank.Sparks * (0.5f + 0.5f * Hash(seed, 99)));
        for (int i = 0; i < many; i++)
        {
            float Any(int what) => Hash(seed + i * 7919, what);
            // Those further to the right come later, as the burning does, but not in step.
            float along = Any(1), life = 0.25f + 0.35f * Any(2), born = (1 - life) * Math.Clamp(0.7f * along + 0.5f * (Any(3) - 0.3f), 0, 1), age = (done - born) / life;
            if (age is <= 0 or >= 1) continue;
            float x = area.X + 6 + Math.Min(Text, area.Width - 20) * along + 22 * age * (Any(4) - 0.4f) + 2 * MathF.Sin(age * 5 + 6 * Any(5));
            float y = area.Y + area.Height * (0.3f + 0.45f * Any(6)) - age * (4 + 20 * Any(7)), big = Any(8), size = (1 + 1.5f * big * big) * (1 - 0.5f * age);
            // Up quickly, out slowly.
            float light = Math.Min(1, age * 5) * (1 - age * age) * (0.6f + 0.4f * Any(9));
            using var around = new SolidBrush(Color.FromArgb((int)(60 * light), rank.Glow));
            using var middle = new SolidBrush(Color.FromArgb((int)(255 * light), rank.Spark));
            g.FillEllipse(around, x - 2.2f * size, y - 2.2f * size, 4.4f * size, 4.4f * size);
            g.FillEllipse(middle, x - size, y - size, 2 * size, 2 * size);
        }
        g.ResetClip();
    }

    /// Between 0 and 1, in soft spots one unit wide.
    public static float Noise(float x, float y)
    {
        int left = (int)x, top = (int)y;
        float dx = x - left, dy = y - top;
        dx *= dx * (3 - 2 * dx);
        dy *= dy * (3 - 2 * dy);
        float above = Hash(left, top) + dx * (Hash(left + 1, top) - Hash(left, top)), below = Hash(left, top + 1) + dx * (Hash(left + 1, top + 1) - Hash(left, top + 1));
        return above + dy * (below - above);
    }

    private static float Hash(int x, int y)
    {
        uint h = unchecked((uint)x * 374761393u + (uint)y * 668265263u);
        h = unchecked((h ^ (h >> 13)) * 1274126177u);
        return ((h ^ (h >> 16)) & 0xffff) / 65535f;
    }
}
