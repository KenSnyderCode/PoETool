namespace PoETool;

/// Everything that drops with one look, by kind and in columns, over the row for that look. Clicks go through it.
class DropList : Form
{
    private const int LineHeight = 19, Pad = 14, Gap = 22;
    private const TextFormatFlags Flags = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;
    private readonly List<List<(string Text, bool Head)>> columns;
    private readonly List<int> widths;
    private readonly Font plain, bold;
    private readonly float k;

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            const int Through = 0x20, NoButton = 0x80, NoActivate = 0x8000000, Layered = 0x80000;
            var made = base.CreateParams;
            made.ExStyle |= Through | NoButton | NoActivate | Layered;
            return made;
        }
    }

    public DropList(List<(string Kind, List<string> Names)> drops, float scale, Rectangle row, Form window)
    {
        k = scale;
        (plain, bold) = (new Font("Segoe UI", 13 * k, GraphicsUnit.Pixel), new Font("Segoe UI Semibold", 13 * k, GraphicsUnit.Pixel));
        (AutoScaleMode, FormBorderStyle, ShowInTaskbar, StartPosition, DoubleBuffered) = (AutoScaleMode.None, FormBorderStyle.None, false, FormStartPosition.Manual, true);
        BackColor = Color.FromArgb(26, 23, 20);
        var screen = Screen.FromControl(window).WorkingArea;

        // As few columns as fit under or over the row; more on a low screen.
        int most = Math.Max(8, Math.Min(28, (int)((screen.Height * 0.6f - 2 * Pad * k) / (LineHeight * k))));
        columns = Split(drops, most);
        widths = [.. columns.Select(c => c.Max(l => TextRenderer.MeasureText(l.Text, l.Head ? bold : plain, Size.Empty, Flags).Width) + 2)];
        var size = new Size(widths.Sum() + (int)((2 * Pad + Gap * (columns.Count - 1)) * k), (int)((columns.Max(c => c.Count) * LineHeight + 2 * Pad) * k));
        int gap = (int)(4 * k), y = row.Bottom + gap;
        if (y + size.Height > screen.Bottom) y = row.Top - gap - size.Height >= screen.Top ? row.Top - gap - size.Height : Math.Max(screen.Top, screen.Bottom - size.Height);
        int x = Math.Max(screen.Left, Math.Min(row.Left + (int)(34 * k), screen.Right - size.Width));
        Owner = window;
        // For pictures, the window is off the screen and this stays with it.
        Bounds = window is DarkWindow { Hidden: true } ? new(new Point(row.Left, row.Bottom), size) : new(new Point(x, y), size);
        Opacity = 1;
        Show();
        Size = size;
    }

    /// One line for each name, with a head for each kind, again on top of the next column when it goes on there. Never a head alone at the bottom.
    private static List<List<(string Text, bool Head)>> Split(List<(string Kind, List<string> Names)> drops, int most)
    {
        var all = new List<List<(string, bool)>> { new() };
        foreach (var (kind, names) in drops)
        {
            var now = all[^1];
            if (now.Count > 0 && now.Count + 1 + Math.Min(3, names.Count + 1) > most) all.Add(now = []);
            if (now.Count > 0) now.Add(("", false));
            now.Add((kind, true));
            foreach (var name in names)
            {
                if (now.Count == most) all.Add(now = [(kind, true)]);
                now.Add((name, false));
            }
        }
        return all;
    }

    /// Every name in it, for tests.
    public IEnumerable<string> Names => columns.SelectMany(c => c).Where(l => !l.Head && l.Text != "").Select(l => l.Text);

    protected override void OnPaint(PaintEventArgs e)
    {
        float x = Pad * k;
        for (int c = 0; c < columns.Count; c++)
        {
            for (int i = 0; i < columns[c].Count; i++)
                TextRenderer.DrawText(e.Graphics, columns[c][i].Text, columns[c][i].Head ? bold : plain, new Point((int)x, (int)((Pad + i * LineHeight) * k)),
                    columns[c][i].Head ? Color.FromArgb(226, 196, 134) : Color.FromArgb(196, 188, 174), Flags);
            x += widths[c] + Gap * k;
        }
        using var edge = new Pen(Color.FromArgb(92, 76, 50));
        e.Graphics.DrawRectangle(edge, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) { plain.Dispose(); bold.Dispose(); }
    }
}
