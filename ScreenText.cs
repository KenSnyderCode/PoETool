using System.Collections.Concurrent;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace PoETool;

record Word(string Text, RectangleF Box)
{
    public float MiddleY => Box.Top + Box.Height / 2;
}

/// A run of words on one line, without big gaps.
class Row(List<Word> words)
{
    public List<Word> Words { get; } = words;
    public string Text { get; } = string.Join(" ", words.Select(w => w.Text));
    public RectangleF Box { get; } = words.Select(w => w.Box).Aggregate(RectangleF.Union);
    public float MiddleY => Box.Top + Box.Height / 2;
    public float MiddleX => Box.Left + Box.Width / 2;
}

/// One way of separating the text from the art showing through the tooltip.
/// Pixels darker than Background become white, those brighter by Ramp become black, and those in
/// between grey. A small Ramp is close to pure black and white (binarization).
/// Background 0 means: work out the best split for this piece of the picture (Otsu's method).
record Cleanup(string Name, int Background, int Ramp, bool BlueOnly = false, bool DarkText = false)
{
    // The game dims the art to about 70 of 255, and its text is 150 or brighter.
    public static readonly Cleanup Normal = new("normal", 85, 70);
    /// For bright art behind the text.
    public static readonly Cleanup Strict = new("strict", 105, 70);
    /// For grey or thin text.
    public static readonly Cleanup Soft = new("soft", 70, 70);
    /// Modifiers are blue and most art is warm, so the blue channel alone hides the art.
    public static readonly Cleanup Blue = new("blue", 90, 90, true);
    public static readonly Cleanup Binary = new("binary", 125, 8);
    public static readonly Cleanup Auto = new("auto", 0, 8);
    /// For ink on paper, as in the book of runeshapes.
    public static readonly Cleanup Paper = new("paper", 125, 70, DarkText: true);
    public static readonly Cleanup Gentle = new("gentle", 40, 180);
}

/// Reads text with the recognition built into Windows.
static class ScreenText
{
    /// At most this many recognitions run at once, to leave the processor to the game.
    private static readonly SemaphoreSlim Gate = new(4);
    private static readonly ConcurrentBag<OcrEngine> Engines = [];

    private static OcrEngine NewEngine() =>
        OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language("en-US"))
        ?? OcrEngine.TryCreateFromUserProfileLanguages()
        ?? throw new InvalidOperationException("Windows has no text recognition language installed (Settings > Language > English > Optional features).");

    /// Reads part of a picture, enlarged by `scale`, once per clean-up, at the same time.
    /// Boxes come back in the picture's own coordinates.
    public static List<List<Row>> Read(Bitmap picture, Rectangle area, float scale, params Cleanup[] cleanups)
    {
        Bitmap part;
        lock (picture) // A Bitmap can only be used by one thread at a time.
        {
            area.Intersect(new Rectangle(Point.Empty, picture.Size));
            if (area.Width < 40 || area.Height < 10) return cleanups.Select(_ => new List<Row>()).ToList();
            scale = Math.Min(scale, (float)OcrEngine.MaxImageDimension / Math.Max(area.Width, area.Height));
            part = new Bitmap((int)(area.Width * scale), Math.Max(40, (int)(area.Height * scale)), PixelFormat.Format32bppPArgb);
            using var g = Graphics.FromImage(part);
            g.InterpolationMode = scale == 1 ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(picture, new RectangleF(0, 0, area.Width * scale, area.Height * scale), area, GraphicsUnit.Pixel);
        }
        var size = part.Size;
        var data = part.LockBits(new Rectangle(Point.Empty, size), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        var pixels = new byte[data.Stride * data.Height];
        Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
        part.UnlockBits(data);
        part.Dispose();

        return Task.WhenAll(cleanups.Select(cleanup => Task.Run(() =>
        {
            var words = Recognise(Apply(cleanup, pixels), size);
            return Rows(words.Select(w => w with { Box = new RectangleF(
                area.X + w.Box.X / scale, area.Y + w.Box.Y / scale, w.Box.Width / scale, w.Box.Height / scale) }));
        }))).GetAwaiter().GetResult().ToList();
    }

    /// A copy of one line of text, a little wider and with extra space between the characters left of
    /// spreadUntil. Leaves out the first few characters. Null when there is no text.
    public static Bitmap? Spread(Bitmap picture, Rectangle area, float spreadUntil, int drop, int space)
    {
        const int Margin = 30, Ink = 100;
        const float Stretch = 1.3f;
        Bitmap line;
        lock (picture)
        {
            area.Intersect(new Rectangle(Point.Empty, picture.Size));
            if (area.Width < 10 || area.Height < 10) return null;
            line = picture.Clone(area, PixelFormat.Format32bppArgb);
        }
        using var _ = line;
        // A character is a run of columns with something bright in them.
        var characters = new List<(int Left, int Right)>();
        int start = -1;
        for (int x = 0; x <= line.Width; x++)
        {
            bool ink = x < line.Width && Enumerable.Range(line.Height / 6, line.Height * 2 / 3)
                .Any(y => line.GetPixel(x, y) is var c && Math.Max(c.R, Math.Max(c.G, c.B)) > Ink);
            if (ink && start < 0) start = x;
            if (!ink && start >= 0) { characters.Add((start, x)); start = -1; }
        }
        if (characters.Count <= drop) return null;

        var result = new Bitmap((int)((line.Width + space * characters.Count + 2 * Margin) * Stretch), line.Height + 20, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(result);
        g.Clear(Color.FromArgb(20, 20, 20));
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.ScaleTransform(Stretch, 1);
        float at = Margin;
        for (int i = drop; i < characters.Count; i++)
        {
            var (left, right) = characters[i];
            if (i > drop) at += left - characters[i - 1].Right + (area.X + left < spreadUntil ? space : 0);
            g.DrawImage(line, new RectangleF(at, 10, right - left, line.Height), new Rectangle(left, 0, right - left, line.Height), GraphicsUnit.Pixel);
            at += right - left;
        }
        return result;
    }

    private static List<Word> Recognise(byte[] pixels, Size size)
    {
        Gate.Wait();
        try
        {
            if (!Engines.TryTake(out var engine)) engine = NewEngine();
            using var software = SoftwareBitmap.CreateCopyFromBuffer(pixels.AsBuffer(), BitmapPixelFormat.Gray8, size.Width, size.Height, BitmapAlphaMode.Ignore);
            var result = engine.RecognizeAsync(software).AsTask().GetAwaiter().GetResult();
            Engines.Add(engine);
            return result.Lines.SelectMany(l => l.Words).Select(w => new Word(w.Text, new RectangleF(
                (float)w.BoundingRect.X, (float)w.BoundingRect.Y, (float)w.BoundingRect.Width, (float)w.BoundingRect.Height))).ToList();
        }
        finally { Gate.Release(); }
    }

    /// Turns colour pixels into one grey value each.
    private static byte[] Apply(Cleanup cleanup, byte[] bgra)
    {
        int Light(int i) => cleanup.DarkText ? 255 - bgra[i + 2] : cleanup.BlueOnly ? bgra[i] : Math.Max(bgra[i], Math.Max(bgra[i + 1], bgra[i + 2]));
        int background = cleanup.Background;
        if (background == 0)
        {
            var counts = new int[256];
            for (int i = 0; i < bgra.Length; i += 4) counts[Light(i)]++;
            background = BestSplit(counts);
        }
        // Black text on white, which the recognition handles best.
        var ink = new byte[256];
        for (int v = 0; v < 256; v++) ink[v] = (byte)(255 - Math.Clamp((v - background) * 255 / cleanup.Ramp, 0, 255));
        var result = new byte[bgra.Length / 4];
        for (int i = 0; i < result.Length; i++) result[i] = ink[Light(i * 4)];
        return result;
    }

    /// Otsu's method: the brightness that splits the pixels into the two most distinct groups.
    private static int BestSplit(int[] counts)
    {
        double total = counts.Sum(), sum = counts.Select((c, v) => (double)c * v).Sum(), dark = 0, darkSum = 0, best = -1;
        int split = 128;
        for (int v = 0; v < 256; v++)
        {
            dark += counts[v];
            darkSum += (double)counts[v] * v;
            if (dark == 0 || dark == total) continue;
            double gap = darkSum / dark - (sum - darkSum) / (total - dark);
            double score = dark * (total - dark) * gap * gap;
            if (score > best) (best, split) = (score, v);
        }
        return split;
    }

    /// Windows sometimes splits a line or joins it to a neighbour, so lines are rebuilt from word positions.
    private static List<Row> Rows(IEnumerable<Word> words)
    {
        var lines = new List<List<Word>>();
        foreach (var w in words.OrderByDescending(w => w.Box.Height * Math.Min(w.Box.Width, 200)))
        {
            var line = lines.FirstOrDefault(l => w.MiddleY > l[0].Box.Top && w.MiddleY < l[0].Box.Bottom
                && w.Box.Height < l[0].Box.Height * 1.6f);
            if (line is null) lines.Add([w]); else line.Add(w);
        }
        var rows = new List<Row>();
        foreach (var line in lines)
        {
            var run = new List<Word>();
            foreach (var w in line.OrderBy(w => w.Box.Left))
            {
                if (run.Count > 0 && w.Box.Left - run[^1].Box.Right > line[0].Box.Height * 1.3f)
                {
                    rows.Add(new Row(run));
                    run = [];
                }
                run.Add(w);
            }
            rows.Add(new Row(run));
        }
        return rows.OrderBy(r => r.Box.Top).ToList();
    }
}
