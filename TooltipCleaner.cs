using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace PoETool;

/// Takes what was behind a tooltip out of its picture, so that it can lie over something else. The game lets a bit of that through.
static class TooltipCleaner
{
    /// At most this much of what is behind can be seen.
    private const float Through = 0.32f;
    /// From what brightness above that something counts as the tooltip's own, and from what as all of it.
    private const float Some = 10, All = 36;
    /// How dark ours is behind the lines, as the part of the panel under it.
    public const int Dark = 232;

    /// `behind` is the same place without the tooltip. The first `head` rows, with the name in its frame, stay as they are.
    public static Bitmap Clean(Bitmap tooltip, Bitmap behind, int head)
    {
        var (own, under) = (Pixels(tooltip), Pixels(behind));
        for (int i = Math.Clamp(head, 0, tooltip.Height) * tooltip.Width * 4; i < own.Length; i += 4)
        {
            float seen = Math.Max(own[i], Math.Max(own[i + 1], own[i + 2]));
            // By colour, as a white line over something red differs from it in the others.
            float more = Math.Max(own[i] - Through * under[i], Math.Max(own[i + 1] - Through * under[i + 1], own[i + 2] - Through * under[i + 2]));
            float part = Math.Clamp((more - Some) / (All - Some), 0, 1);
            for (int c = 0; c < 3; c++) own[i + c] = (byte)(own[i + c] * part);
            own[i + 3] = (byte)(Dark + (255 - Dark) * seen * part / 255);
        }
        var clean = new Bitmap(tooltip.Width, tooltip.Height, PixelFormat.Format32bppPArgb);
        var data = clean.LockBits(new(Point.Empty, clean.Size), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
        Marshal.Copy(own, 0, data.Scan0, own.Length);
        clean.UnlockBits(data);
        return clean;
    }

    /// Whether the frame around the name is still in the second picture.
    public static bool IsStillThere(Bitmap tooltip, Bitmap now, int head)
    {
        var (a, b) = (Pixels(tooltip), Pixels(now));
        int end = Math.Clamp(head, 1, tooltip.Height) * tooltip.Width * 4, bright = 0, same = 0;
        for (int i = 0; i < end; i += 4)
        {
            if (a[i + 2] < 110) continue;
            bright++;
            if (Math.Abs(a[i] - b[i]) + Math.Abs(a[i + 1] - b[i + 1]) + Math.Abs(a[i + 2] - b[i + 2]) < 60) same++;
        }
        return same > bright / 2;
    }

    private static byte[] Pixels(Bitmap picture)
    {
        var data = picture.LockBits(new(Point.Empty, picture.Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        var pixels = new byte[picture.Width * picture.Height * 4];
        Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
        picture.UnlockBits(data);
        return pixels;
    }
}
