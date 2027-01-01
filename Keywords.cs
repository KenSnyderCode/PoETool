using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PoETool;

/// What the game says about the underlined words on an item. See tools/build_keywords.py.
partial class Keywords
{
    private record Kept(Dictionary<string, string[]> terms, Dictionary<string, string> words);
    private readonly Kept kept;

    private Keywords(Kept kept) => this.kept = kept;

    public static Keywords Load(string path) => new(JsonSerializer.Deserialize<Kept>(File.ReadAllText(path))!);

    public string Title(string id) => kept.terms[id][0];

    /// Its explanation in paragraphs of words, with the keyword each word belongs to, if any.
    public List<List<(string Word, string? Id)>> Text(string id) =>
        kept.terms[id][1].Split('\n').Select(line =>
        {
            var words = new List<(string, string?)>();
            // A link and what is written against it, such as a full stop, stay together.
            foreach (Match m in Pieces().Matches(line))
                words.Add((m.Value, null));
            return words.SelectMany(w => Links(w.Item1)).ToList();
        }).ToList();

    private static IEnumerable<(string, string?)> Links(string piece)
    {
        var link = Link().Match(piece);
        if (!link.Success) return [(piece, null)];
        // A link of several words can be broken over two lines, so each word is one by itself.
        var words = link.Groups[2].Value.Split(' ');
        return words.Select((w, i) => ((i == 0 ? piece[..link.Index] : "") + w + (i == words.Length - 1 ? piece[(link.Index + link.Length)..] : ""), (string?)link.Groups[1].Value));
    }

    [GeneratedRegex(@"(?:\[[^\]]*\]|[^\s\[])+")] private static partial Regex Pieces();
    [GeneratedRegex(@"\[([^\]|]+)\|([^\]]*)\]")] private static partial Regex Link();

    /// Every keyword a line could have, longer ones too: which of them are underlined is for the picture to say.
    private IEnumerable<(int Start, int Length, string Id)> In(string line)
    {
        var starts = Enumerable.Range(0, line.Length).Where(i => char.IsLetter(line[i]) && (i == 0 || !char.IsLetter(line[i - 1]))).ToList();
        foreach (int start in starts)
            for (int end = start + 1, words = 0; end <= line.Length && words < 5; end++)
            {
                if (end < line.Length && (char.IsLetter(line[end]) || !char.IsLetter(line[end - 1]))) continue;
                words++;
                if (kept.words.TryGetValue(line[start..end], out var id)) yield return (start, end - start, id);
            }
    }

    /// Where the underlined words are on a tooltip, in its own pixels, and which keywords they are.
    public List<(RectangleF Area, string Id)> Find(Bitmap tooltip, TooltipSpot spot, TradeItem item, Func<string, float> width)
    {
        float scale = spot.Scaled;
        var found = new List<(RectangleF, string)>();
        var lines = item.Shows.SelectMany(p => p).Concat(item.Rest).SelectMany(l => l.Split('\n')).Distinct().Select(text =>
        {
            var key = item.Mods.SelectMany(m => m.Lines).FirstOrDefault(l => l.Line.Split('\n')[0] == text) as object ?? item.Properties.FirstOrDefault(p => p.Value.Split('\n')[0] == text).Key;
            return (Text: text, Box: key is not null && spot.Lines.TryGetValue(key, out var box) ? box : (RectangleF?)null);
        }).ToList();
        // How large the letters are compared to ours, by the lines that are on one row.
        var sizes = lines.Where(l => l.Box is { } b && b.Height < 34 * scale && l.Text.Length > 8).Select(l => l.Box!.Value.Width / width(l.Text)).Order().ToList();
        float size = sizes.Count > 0 ? sizes[sizes.Count / 2] : 1.075f * scale;
        var places = (from l in lines
                      from k in In(l.Text)
                      let whole = width(l.Text) * size
                      let left = width(l.Text[..k.Start]) * size
                      let wide = width(l.Text.Substring(k.Start, k.Length)) * size
                      select (l.Box, k.Id, Wide: wide, X: spot.Area.Width / 2f - whole / 2 + left + wide / 2, IsBroken: whole > spot.Area.Width - 100 * scale || l.Box is { } b && b.Height > 40 * scale)).ToList();
        foreach (var (x, y, w) in Underlines(tooltip, spot.Head, scale))
        {
            if (y < spot.TextFrom) continue;
            var best = places.Where(p => Math.Abs(p.Wide - w) < Math.Max(7 * scale, 0.12f * w))
                .Where(p => p.Box is not { } b || y > b.Top - spot.Area.Y && y < b.Bottom - spot.Area.Y + 10 * scale)
                .Select(p => (p.Id, Off: Math.Abs(p.Wide - w) + (p.IsBroken ? 20 * scale : Math.Abs(p.X - x - w / 2f))))
                .Where(p => p.Off < 30 * scale).OrderBy(p => p.Off).ToList();
            if (best.Count > 0) found.Add((new(x, y - 23 * scale, w, 28 * scale), best[0].Id));
        }
        return found;
    }

    /// The lines under words: of one colour from end to end, with next to nothing above and below them.
    private static List<(int X, int Y, int Wide)> Underlines(Bitmap picture, int head, float scale)
    {
        int wide = picture.Width, high = picture.Height, shortest = (int)(16 * scale), away = Math.Max(2, (int)MathF.Ceiling(2 * scale));
        var data = picture.LockBits(new(Point.Empty, picture.Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        var pixels = new byte[wide * high * 4];
        Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
        picture.UnlockBits(data);
        int Light(int x, int y) => (y * wide + x) * 4 is var i ? Math.Max(pixels[i], Math.Max(pixels[i + 1], pixels[i + 2])) : 0;
        var lines = new List<(int X, int Y, int Wide)>();
        for (int y = head + 10; y < high - away - 1; y++)
            for (int x = (int)(30 * scale); x < wide - 30 * scale; x++)
            {
                int first = Light(x, y);
                if (first < 70) continue;
                int end = x, clear = 0;
                for (int gap = 0; end < wide - 1 && gap <= 4 * scale; end++)
                {
                    gap = Math.Abs(Light(end, y) - first) < 34 ? 0 : gap + 1;
                    if (gap == 0 && Light(end, y + away) < first * 0.55) clear++;
                }
                while (end > x && Math.Abs(Light(end - 1, y) - first) >= 34) end--;
                if (end - x < shortest || clear < 0.85 * (end - x)) continue;
                // The gold lines between the parts of a tooltip fade out at their ends.
                int past = (int)MathF.Ceiling(4 * scale);
                if (x > past && Light(x - past, y) > first * 0.6 || end + past < wide && Light(end - 1 + past, y) > first * 0.6) { x = end; continue; }
                if (!lines.Any(l => y - l.Y <= away + 1 && Math.Abs(l.X - x) < 6 * scale)) lines.Add((x, y, end - x));
                x = end;
            }
        return lines;
    }
}

/// The explanation of one keyword, as the game shows it.
class KeywordView : PanelView
{
    private const float Wide = 558, Room = 540, Size = 22.8f, Row = 32;
    private static readonly Color Title = Color.FromArgb(237, 225, 192), Ink = Color.FromArgb(183, 171, 131), Over = Color.FromArgb(237, 225, 192);

    private readonly Keywords keywords;
    private readonly System.Drawing.Text.PrivateFontCollection plain = new();
    private readonly Font body;
    private readonly RectangleF anchor;

    public string Id { get; }

    /// `anchor` is the word it is about, in the game.
    public KeywordView(Size game, string fontPath, Keywords keywords, string id, RectangleF anchor) : base(game, null!, fontPath)
    {
        (this.keywords, this.anchor, Id, PanelWidth) = (keywords, anchor, id, Wide);
        plain.AddFontFile(Path.Combine(Path.GetDirectoryName(fontPath)!, "Mate-Regular.ttf"));
        body = new Font(plain.Families[0], Size, GraphicsUnit.Pixel);
    }

    public override bool IsMoving => false;
    public override Task Search() => Task.CompletedTask;

    /// The keyword under a point of the picture, with where it is there.
    public (string Id, RectangleF Area)? LinkAt(Point at) => At(at) is { Id: { } id } spot ? (id, new(spot.Area.X * Scale, spot.Area.Y * Scale, spot.Area.Width * Scale, spot.Area.Height * Scale)) : null;

    public override Bitmap Draw(double time, out Point corner)
    {
        using var none = new Bitmap(1, 1);
        using var measure = Graphics.FromImage(none);
        Prepare(measure, Scale);
        float space = measure.MeasureString("a b", body, int.MaxValue, Tight).Width - measure.MeasureString("ab", body, int.MaxValue, Tight).Width;
        var rows = new List<(List<(string Word, string? Id, float Wide)> Words, float Wide)>();
        foreach (var paragraph in keywords.Text(Id))
        {
            var row = new List<(string Word, string? Id, float Wide)>();
            float used = 0;
            foreach (var (word, id) in paragraph)
            {
                float w = measure.MeasureString(word, body, int.MaxValue, Tight).Width;
                if (row.Count > 0 && used + space + w > Room) { rows.Add((row, used)); (row, used) = ([], 0); }
                used += (row.Count > 0 ? space : 0) + w;
                row.Add((word, id, w));
            }
            rows.Add((row, used));
        }
        float high = 55 + rows.Count * Row + 8;
        var picture = new Bitmap((int)MathF.Ceiling(Wide * Scale), (int)MathF.Ceiling(high * Scale), PixelFormat.Format32bppPArgb);
        Spots.Clear();
        using (var g = Graphics.FromImage(picture))
        {
            g.Clear(Color.FromArgb(238, 0, 0, 0));
            Prepare(g, Scale);
            Centred(g, keywords.Title(Id), 26.7f, Title, 24);
            Rule(g, 39);
            float y = 55;
            foreach (var (words, used) in rows)
            {
                float x = (Wide - used) / 2;
                for (int i = 0; i < words.Count; i++)
                {
                    var (word, id, w) = words[i];
                    bool lit = id is not null && Hover == id;
                    using (var ink = new SolidBrush(lit ? Over : Ink)) g.DrawString(word, body, ink, x, y + 1, Tight);
                    if (id is not null)
                    {
                        // Under the space as well when the next word is of the same link, but not under a full stop.
                        float line = measure.MeasureString(word.TrimEnd('.', ',', ')', ':', ';'), body, int.MaxValue, Tight).Width;
                        if (i + 1 < words.Count && words[i + 1].Id == id) line = w + space;
                        using var brush = new SolidBrush(Color.FromArgb(lit ? 255 : 170, lit ? Over : Ink));
                        g.FillRectangle(brush, x, y + 27, line, 1.4f);
                        Spots.Add(new(new(x, y, line, Row - 2), null, Id: id));
                    }
                    x += w + space;
                }
                y += Row;
            }
        }
        // Above the word, else below, and never on it.
        float left = Math.Clamp(anchor.X + anchor.Width / 2 - picture.Width / 2f, 0, Math.Max(0, Game.Width - picture.Width)), top = anchor.Top - picture.Height;
        if (top < 0) top = anchor.Bottom;
        if (top + picture.Height > Game.Height)
        {
            top = Math.Clamp(anchor.Top - picture.Height / 2f, 0, Math.Max(0, Game.Height - picture.Height));
            left = anchor.Right + picture.Width <= Game.Width ? anchor.Right : Math.Max(0, anchor.Left - picture.Width);
        }
        corner = new((int)left, (int)top);
        return picture;
    }

    public override void Dispose()
    {
        body.Dispose();
        plain.Dispose();
        base.Dispose();
    }
}

/// The explanations over a price check: one for the word under the mouse, and on it one for a word in that, and so on.
class KeywordPopups(Rectangle game, string fontPath, Keywords keywords) : IDisposable
{
    /// How long the mouse has to be on a word, and how long it can be beside everything, in milliseconds.
    private const int Dwell = 220, Slip = 250;

    private class Popup(KeywordView view, Rectangle place) : IDisposable
    {
        public readonly OverlayForm Window = new();
        public readonly KeywordView View = view;
        public Rectangle Place = place;
        public void Dispose() { Window.Dispose(); View.Dispose(); }
    }

    private readonly List<Popup> open = [];
    private readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
    private (int Level, string Id)? waiting;
    private long since, seen;

    /// `under` is the word of the price check itself that the mouse is on, in the game.
    public void Follow(Point mouse, (string Id, RectangleF Area)? under)
    {
        int level = open.FindLastIndex(p => p.Place.Contains(mouse));
        if (level >= 0)
        {
            var popup = open[level];
            var at = new Point(mouse.X - popup.Place.X, mouse.Y - popup.Place.Y);
            under = popup.View.LinkAt(at) is { } link ? (link.Id, new(link.Area.X + popup.Place.X, link.Area.Y + popup.Place.Y, link.Area.Width, link.Area.Height)) : null;
            popup.View.Move(at);
            seen = clock.ElapsedMilliseconds;
        }
        if (under is not { } word)
        {
            waiting = null;
            // Those above this one stay for a moment, for a mouse that is on its way there.
            if (open.Count > level + 1 && clock.ElapsedMilliseconds > seen + Slip) Close(level + 1);
            else if (level >= 0 && open.Count > level + 1) { if (since == 0) since = clock.ElapsedMilliseconds; else if (clock.ElapsedMilliseconds > since + Slip) Close(level + 1); }
            else since = 0;
            return;
        }
        seen = clock.ElapsedMilliseconds;
        if (open.Count > level + 1 && open[level + 1].View.Id == word.Id) { waiting = null; since = 0; return; }
        if (waiting != (level + 1, word.Id)) { (waiting, since) = ((level + 1, word.Id), clock.ElapsedMilliseconds); return; }
        if (clock.ElapsedMilliseconds < since + Dwell) return;
        Close(level + 1);
        waiting = null;
        since = 0;
        Open(word.Id, word.Area);
    }

    private void Open(string id, RectangleF area)
    {
        var view = new KeywordView(game.Size, fontPath, keywords, id, area);
        Popup? made = null;
        void Draw()
        {
            using var picture = view.Draw(0, out var corner);
            made ??= new(view, new(corner, picture.Size));
            Native.SetLayeredPicture(made.Window.Handle, picture, new(game.X + corner.X, game.Y + corner.Y));
        }
        Draw();
        view.Changed += Draw;
        open.Add(made!);
        Native.ShowWindow(made!.Window.Handle, Native.SW_SHOWNOACTIVATE);
        Native.SetWindowPos(made.Window.Handle, Native.HWND_TOPMOST, 0, 0, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOMOVE | Native.SWP_NOACTIVATE);
    }

    public int Count => open.Count;

    public void Close(int from = 0)
    {
        for (; open.Count > from; open.RemoveAt(open.Count - 1)) open[^1].Dispose();
        since = 0;
    }

    public void Dispose() => Close();

    /// Lies over the rest without taking the keyboard.
    private class OverlayForm : Form
    {
        public OverlayForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            Text = "PoETool keyword";
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var p = base.CreateParams;
                p.ExStyle |= Native.WS_EX_LAYERED | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOPMOST;
                return p;
            }
        }

        protected override void WndProc(ref Message m)
        {
            const int MouseActivate = 0x21, NoActivate = 3;
            if (m.Msg == MouseActivate) { m.Result = NoActivate; return; }
            base.WndProc(ref m);
        }
    }
}
