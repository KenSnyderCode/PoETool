using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace PoETool;

/// Where the player picks sounds for drops: one for each look that drops have, with its colours, beam and icon, what looks like
/// that in the chosen strictness, and what it sounds like.
class SoundsPanel : Panel
{
    /// `Drops` is everything that looks like this, by kind, for a list to open over the row.
    private record Row(string Id, string Name, string Note, LootFilter.Sample Look, List<(string Kind, List<string> Names)>? Drops);

    private static readonly Color Back = Color.FromArgb(18, 16, 14), Raised = Color.FromArgb(36, 32, 27), Line = Color.FromArgb(92, 76, 50),
        Gold = Color.FromArgb(226, 196, 134), Soft = Color.FromArgb(196, 188, 174), Dim = Color.FromArgb(146, 138, 124), Warning = Color.FromArgb(255, 150, 90);

    /// A row is drawn on a picture of its own, which moves the text along.
    private const TextFormatFlags Flags = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.PreserveGraphicsTranslateTransform;

    private readonly FilterUpdater filter;
    private readonly FontFamily title;
    private readonly ComboBox strictness = new() { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, BackColor = Raised, ForeColor = Soft };
    private readonly CheckBox jackpots = new() { Text = "Show bases that could be a very valuable unique, like Utility Belt, as best drops\n(may lead to disappointment)", ForeColor = Soft };
    private readonly Button reset = new() { FlatStyle = FlatStyle.Flat, BackColor = Raised, ForeColor = Soft };
    /// What was chosen before the last reset, until something else is.
    private FilterUpdater.Choices? before;
    private readonly RowList list = new() { BorderStyle = BorderStyle.None, BackColor = Back, DrawMode = DrawMode.OwnerDrawFixed, IntegralHeight = false };
    private readonly System.Windows.Forms.Label note = new() { ForeColor = Dim, UseMnemonic = false };
    private readonly LinkLabel packs = new() { LinkColor = Gold, ActiveLinkColor = Soft, LinkBehavior = LinkBehavior.HoverUnderline, ForeColor = Dim, UseMnemonic = false };
    private readonly ContextMenuStrip menu = new() { ShowImageMargin = false, BackColor = Raised, ForeColor = Soft, Renderer = new ToolStripProfessionalRenderer(new Dark()) };
    private bool filling;
    /// What drops with the look under the mouse, after a moment.
    private readonly System.Windows.Forms.Timer soon = new() { Interval = 200 };
    private DropList? drops;
    private int over = -1;
    /// Says what the arrow in a row does.
    private readonly ToolTip hint = new() { OwnerDraw = true, InitialDelay = 300, ReshowDelay = 100 };
    private bool overReset;

    /// For tests: instead of asking for a file.
    public Func<string?> Pick;

    public SoundsPanel(FilterUpdater filter, FontFamily title)
    {
        (this.filter, this.title, BackColor) = (filter, title, Back);
        Pick = () =>
        {
            using var dialog = new OpenFileDialog { Title = "Pick a sound", Filter = $"Sounds|{Sounds.Files}" };
            return dialog.ShowDialog(FindForm()) == DialogResult.OK ? dialog.FileName : null;
        };
        strictness.Items.AddRange([.. FilterUpdater.Levels.Select(l => l.Name[2..])]);
        strictness.SelectedIndex = FilterUpdater.LevelInGame ?? 0;
        strictness.SelectedIndexChanged += (_, _) => Fill();
        jackpots.CheckedChanged += (_, _) => { if (filling) return; before = null; filter.LoudJackpots = jackpots.Checked; Saved(); };
        reset.FlatAppearance.BorderColor = Line;
        reset.FlatAppearance.MouseOverBackColor = Color.FromArgb(50, 44, 36);
        reset.Click += (_, _) => Reset();
        list.DrawItem += (_, e) =>
        {
            if (list.Items[e.Index] is Row row) Draw(e.Graphics, e.Bounds, row);
            else DrawHeading(e.Graphics, e.Bounds, (string)list.Items[e.Index]);
        };
        list.Pressed += (index, at) => { ShowDrops(-1); Press(index, at); };
        list.MouseMove += (_, e) =>
        {
            int index = list.IndexFromPoint(e.Location);
            bool arrow = index >= 0 && index < list.Items.Count && list.Items[index] is Row under && filter.SoundOf(under.Id) is not null && ResetArea(list.GetItemRectangle(index)).Contains(e.Location);
            if (arrow != overReset) hint.SetToolTip(list, (overReset = arrow) ? "Return to default" : null);
            bool on = index >= 0 && index < list.Items.Count && list.Items[index] is Row { Drops: not null } && e.X < PlayArea(list.GetItemRectangle(index)).X && list.GetItemRectangle(index).Contains(e.Location);
            if ((on ? index : -1) == over) return;
            ShowDrops(-1);
            over = on ? index : -1;
            if (on) soon.Start();
        };
        hint.Draw += (_, e) =>
        {
            using (var fill = new SolidBrush(Raised)) e.Graphics.FillRectangle(fill, e.Bounds);
            using (var edge = new Pen(Line)) e.Graphics.DrawRectangle(edge, 0, 0, e.Bounds.Width - 1, e.Bounds.Height - 1);
            TextRenderer.DrawText(e.Graphics, e.ToolTipText, e.Font, e.Bounds, Soft, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        };
        list.MouseLeave += (_, _) => ShowDrops(-1);
        list.MouseWheel += (_, _) => ShowDrops(-1);
        soon.Tick += (_, _) => ShowDrops(over);
        packs.Text = "Sound packs: coming soon. Made one? Share it on GitHub.";
        packs.LinkArea = new(packs.Text.IndexOf("Share"), "Share it on GitHub".Length);
        packs.LinkClicked += (_, _) => CraftOfExile.OpenLink("https://github.com/KenSnyderCode/PoETool/issues");
        Controls.AddRange([strictness, reset, jackpots, list, note, packs]);
    }

    private bool arranging;

    /// The list gets the room the others leave.
    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (arranging || packs is null) return;
        arranging = true;
        int At(int size) => LogicalToDeviceUnits(size);
        var (width, height) = (ClientSize.Width, ClientSize.Height);
        strictness.Bounds = new(0, 0, At(150), At(26));
        reset.Bounds = new(width - At(170), 0, At(164), At(30));
        jackpots.Bounds = new(0, At(32), width, At(40));
        list.Bounds = new(0, At(78), width, Math.Max(1, height - At(78 + 66)));
        note.Bounds = new(0, height - At(60), width, At(38));
        packs.Bounds = new(0, height - At(21), width, At(21));
        arranging = false;
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        list?.Invalidate(); // Its rows are drawn from the right edge.
    }

    /// Fresh from the filter as it is now.
    public void Fill()
    {
        ShowDrops(-1);
        filling = true;
        jackpots.Checked = filter.LoudJackpots;
        filling = false;
        (reset.Text, reset.Enabled) = before is null ? ("Return all to default", !filter.Chosen.IsDefault) : ("Undo", true);
        int top = list.TopIndex;
        list.ItemHeight = Math.Clamp(LogicalToDeviceUnits(44), 1, 255);
        list.BeginUpdate();
        list.Items.Clear();
        bool ready = filter.IsOn && FilterUpdater.Read(strictness.SelectedIndex) is not null;
        if (ready) foreach (var row in Rows(FilterUpdater.Read(strictness.SelectedIndex)!)) list.Items.Add(row);
        if (list.Items.Count > 0) list.TopIndex = Math.Min(top, list.Items.Count - 1);
        list.EndUpdate();
        if (!ready) Say("Click \"Get live filters\" first: these sounds are part of those filters.", Warning);
        else Say("Each colour and beam has one sound, in every strictness. Which drops have that look changes with the strictness and their price.", Dim);
    }

    private void Say(string text, Color color) => (note.Text, note.ForeColor) = (text, color);

    private static IEnumerable<object> Rows(string text)
    {
        var prices = FilterUpdater.NewestPrices();
        var samples = LootFilter.Samples(text);
        string group = "";
        foreach (var look in Sounds.Looks)
        {
            if (!samples.TryGetValue(look.Id, out var sample)) continue;
            var (name, note) = (look.Name, look.Note);
            if (name == "")
            {
                // Those that players know best: the most traded.
                var known = sample.Items.Distinct().OrderByDescending(n => prices.Items.TryGetValue(n, out var price) ? price[1] : -1).ToList();
                if (known.Count == 0) continue;
                (name, note) = (known[0], string.Join(", ", known.Skip(1).Take(4)));
            }
            // Only for currency: the others have hundreds of bases, or say it all by themselves.
            var drops = look.Group != Sounds.Looks[0].Group ? null : sample.Items.Distinct().GroupBy(n => sample.Kinds[n])
                .Select(g => (g.Key, g.OrderByDescending(n => prices.Items.TryGetValue(n, out var price) ? price[0] : -1).ThenBy(n => n).ToList()))
                .OrderBy(g => Array.IndexOf(LootFilter.KindOrder, g.Key)).ToList();
            if (look.Group != group) yield return group = look.Group;
            yield return new Row(look.Id, name, note, sample, drops);
        }
    }

    /// Opens the list of what drops with that row's look, or closes it for -1.
    public void ShowDrops(int index)
    {
        soon.Stop();
        over = index;
        drops?.Dispose();
        drops = null;
        if (index < 0 || index >= list.Items.Count || list.Items[index] is not Row { Drops: { } all } || !Visible || FindForm() is not { } window) return;
        drops = new DropList(all, DeviceDpi / 96f, list.RectangleToScreen(list.GetItemRectangle(index)), window);
    }

    /// For tests: the list for a row, and how many rows there are.
    public DropList? Drops => drops;
    public int RowCount => list.Items.Count;

    // ---- What a click does.

    private Rectangle SoundArea(Rectangle row) => new(row.Right - LogicalToDeviceUnits(164), row.Y + LogicalToDeviceUnits(8), LogicalToDeviceUnits(158), row.Height - LogicalToDeviceUnits(16));
    private Rectangle PlayArea(Rectangle row) => new(SoundArea(row).X - LogicalToDeviceUnits(30), row.Y, LogicalToDeviceUnits(28), row.Height);

    /// The arrow at the end of a sound of the player's own, which goes back to the filter's.
    private Rectangle ResetArea(Rectangle row) => SoundArea(row) is var box ? new(box.Right - LogicalToDeviceUnits(30), box.Y, LogicalToDeviceUnits(30), box.Height) : default;

    /// For tests: a click on that arrow.
    public void PressReset(string look)
    {
        int index = list.Items.Cast<object>().ToList().FindIndex(i => i is Row row && row.Id == look);
        var area = ResetArea(list.GetItemRectangle(index));
        Press(index, new(area.X + area.Width / 2, area.Y + area.Height / 2));
    }

    private void Press(int index, Point at)
    {
        if (list.Items[index] is not Row row) return;
        var area = list.GetItemRectangle(index);
        var now = filter.SoundOf(row.Id);
        if (now is not null && PlayArea(area).Contains(at)) { Play(now); return; }
        if (now is not null && ResetArea(area).Contains(at)) { Sounds.Stop(); Set(row.Id, null); return; }
        if (!SoundArea(area).Contains(at)) return;
        menu.Items.Clear();
        menu.Items.Add("Choose a file…", null, (_, _) => Choose(row.Id));
        if (now is not null) menu.Items.Add("Return to default", null, (_, _) => Set(row.Id, null));
        var used = Sounds.Looks.Select(l => filter.SoundOf(l.Id)).OfType<string>().Where(u => u != now).Distinct().Order().ToList();
        if (used.Count > 0) menu.Items.Add(new ToolStripSeparator());
        foreach (var sound in used) menu.Items.Add(Sounds.Name(sound), null, (_, _) => Set(row.Id, sound));
        foreach (ToolStripItem item in menu.Items) item.ForeColor = Soft;
        menu.Show(list, new Point(SoundArea(area).X, SoundArea(area).Bottom));
    }

    /// Everything here as the filters come, or back to how it was right after that.
    public void Reset()
    {
        Sounds.Stop();
        var to = before ?? new();
        before = before is null ? filter.Chosen : null;
        filter.Chosen = to;
        Saved();
    }

    private void Set(string look, string? sound)
    {
        before = null;
        filter.SetSound(look, sound);
        Saved();
    }

    public async void Choose(string look)
    {
        if (Pick() is not { } path) return;
        try
        {
            Say("Adding the sound…", Dim);
            var sound = await Sounds.Add(path);
            if (IsDisposed) return;
            Set(look, sound);
            Play(sound);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { if (!IsDisposed) Say(e.Message, Warning); }
    }

    private void Play(string sound)
    {
        try { Sounds.Play(sound); }
        catch (Exception) { Say("Windows could not play that here. The game may still be able to.", Warning); }
    }

    private void Saved()
    {
        Fill();
        if (!filter.IsOn) return;
        if (filter.Failed) Say(filter.Status, Warning);
        else Say("Saved. Type /reloaditemfilter in the game's chat to load it.", Gold);
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible) return;
        Sounds.Stop();
        ShowDrops(-1);
    }

    // ---- What a row looks like.

    private void DrawHeading(Graphics g, Rectangle area, string text)
    {
        using (var back = new SolidBrush(Back)) g.FillRectangle(back, area);
        using var font = new Font("Segoe UI Semibold", 14 * LogicalToDeviceUnits(100) / 100f, GraphicsUnit.Pixel);
        TextRenderer.DrawText(g, text, font, area, Gold, TextFormatFlags.Bottom | Flags);
    }

    private void Draw(Graphics g, Rectangle area, Row row)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float k = LogicalToDeviceUnits(100) / 100f;
        using (var back = new SolidBrush(Back)) g.FillRectangle(back, area);
        using (var line = new Pen(Color.FromArgb(40, Line))) g.DrawLine(line, area.X, area.Bottom - 1, area.Right, area.Bottom - 1);
        var look = row.Look;
        float middle = area.Y + area.Height / 2f;
        int right = PlayArea(area).X;
        float left = area.X + 34 * k;
        DrawBeam(g, area, k, look);
        // As large as in the game against each other, but smaller.
        using (var font = new Font(title, Math.Clamp(look.Size * 0.36f, 9, 17) * k, GraphicsUnit.Pixel))
        {
            var size = g.MeasureString(row.Name, font, int.MaxValue, StringFormat.GenericTypographic);
            var label = new RectangleF(left, middle - size.Height / 2 - 2 * k, Math.Min(size.Width + 14 * k, right - left - 74 * k), size.Height + 4 * k);
            using (var fill = new SolidBrush(look.Back)) g.FillRectangle(fill, label);
            if (look.Border.A > 0) using (var edge = new Pen(look.Border)) g.DrawRectangle(edge, label);
            using (var ink = new SolidBrush(look.Text)) g.DrawString(row.Name, font, ink, new RectangleF(label.X + 7 * k, label.Y + 2 * k, label.Width - 8 * k, label.Height), StringFormat.GenericTypographic);
            left = label.Right + 8 * k;
        }
        TextRenderer.DrawText(g, row.Note, Font, new Rectangle((int)left, area.Y, Math.Max(0, right - (int)left), area.Height), Dim, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | Flags);

        var sound = filter.SoundOf(row.Id);
        var box = SoundArea(area);
        using (var fill = new SolidBrush(Raised)) g.FillRectangle(fill, box);
        using (var edge = new Pen(sound is null ? Color.FromArgb(120, Line) : Line)) g.DrawRectangle(edge, box);
        TextRenderer.DrawText(g, sound is null ? "Filter's sound" : Sounds.Name(sound), Font, Rectangle.FromLTRB(box.X + (int)(8 * k), box.Y, sound is null ? box.Right - (int)(8 * k) : ResetArea(area).X, box.Bottom), sound is null ? Dim : Gold,
            TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | Flags);
        if (sound is null) return;
        // An arrow that turns back.
        var place = ResetArea(area);
        float cx = place.X + place.Width / 2f, cy = middle, r = 5.5f * k;
        using (var turn = new Pen(Soft, 1.6f * k)) g.DrawArc(turn, cx - r, cy - r, 2 * r, 2 * r, 200, 290);
        using (var tip = new SolidBrush(Soft)) g.FillPolygon(tip, [new(cx - r - 3.2f * k, cy - 5.5f * k), new(cx - r - 1.2f * k, cy + 1.2f * k), new PointF(cx - r + 4.6f * k, cy - 2.6f * k)]);
        float x = PlayArea(area).X + 9 * k;
        using var play = new SolidBrush(Gold);
        g.FillPolygon(play, [new(x, middle - 6 * k), new(x + 10 * k, middle), new PointF(x, middle + 6 * k)]);
    }

    private static Color Paint(string name) => name switch
    {
        "Red" => Color.FromArgb(235, 55, 40), "Yellow" => Color.FromArgb(250, 220, 70), "Blue" => Color.FromArgb(70, 120, 255), "Cyan" => Color.FromArgb(70, 230, 240),
        "White" => Color.FromArgb(240, 240, 240), "Pink" => Color.FromArgb(255, 120, 200), "Purple" => Color.FromArgb(170, 80, 240), "Brown" => Color.FromArgb(165, 105, 55),
        "Orange" => Color.FromArgb(255, 145, 40), "Green" => Color.FromArgb(80, 220, 90), _ => Color.FromArgb(140, 140, 140),
    };

    /// The beam the drop stands in, half as high when it is only there for a moment, and the icon on the map.
    private static void DrawBeam(Graphics g, Rectangle area, float k, LootFilter.Sample look)
    {
        var words = look.Beam.Split(' ');
        float x = area.X + 14 * k, bottom = area.Bottom - 3 * k;
        if (words[0] != "")
        {
            var ink = Paint(words[0]);
            float high = (area.Height - 4 * k) * (words.Contains("Temp") ? 0.55f : 1);
            foreach (var (wide, strength) in new[] { (12f, 40), (7f, 80), (2.5f, 230) })
            {
                var beam = new RectangleF(x - wide * k / 2, bottom - high, wide * k, high);
                using var light = new LinearGradientBrush(RectangleF.Inflate(beam, 1, 1), Color.FromArgb(0, ink), Color.FromArgb(strength, ink), 90f);
                g.FillRectangle(light, beam);
            }
        }
        if (look.Icon.Split(' ') is not [var size, var color, var shape]) return;
        float r = size switch { "0" => 6.5f, "1" => 5.5f, _ => 4.5f } * k, y = area.Y + area.Height / 2f;
        PointF[] Around(int corners, float turn, float inner = 1) => [.. Enumerable.Range(0, corners).Select(i =>
        {
            double a = (turn + 360.0 * i / corners) * Math.PI / 180;
            float far = i % 2 == 0 ? r : r * inner;
            return new PointF(x + far * (float)Math.Cos(a), y + far * (float)Math.Sin(a));
        })];
        using var fill = new SolidBrush(Paint(color));
        using var edge = new Pen(Color.FromArgb(200, 0, 0, 0), 1.2f * k);
        var points = shape switch
        {
            "Diamond" => Around(4, -90), "Star" => Around(10, -90, 0.45f), "Hexagon" => Around(6, -90), "Square" => Around(4, -45), "Triangle" => Around(3, -90),
            "Pentagon" => Around(5, -90), "Cross" => Around(8, -90, 0.4f), "Kite" => Around(4, -90, 1), _ => null,
        };
        if (points is null) { g.FillEllipse(fill, x - r, y - r, 2 * r, 2 * r); g.DrawEllipse(edge, x - r, y - r, 2 * r, 2 * r); }
        else { g.FillPolygon(fill, points); g.DrawPolygon(edge, points); }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { menu.Dispose(); soon.Dispose(); hint.Dispose(); drops?.Dispose(); }
        base.Dispose(disposing);
    }

    private class Dark : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => Raised;
        public override Color MenuItemSelected => Color.FromArgb(62, 52, 36);
        public override Color MenuItemBorder => Line;
        public override Color MenuBorder => Line;
        public override Color SeparatorDark => Line;
        public override Color SeparatorLight => Raised;
    }

    /// Rows that can be pressed but not selected, without flicker.
    private class RowList : ListBox
    {
        public event Action<int, Point>? Pressed;

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            _ = SetWindowTheme(Handle, "DarkMode_Explorer", null);
        }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Bounds.Width <= 0) return;
            using var buffer = BufferedGraphicsManager.Current.Allocate(e.Graphics, e.Bounds);
            base.OnDrawItem(new DrawItemEventArgs(buffer.Graphics, e.Font, e.Bounds, e.Index, DrawItemState.None));
            buffer.Render();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int at = IndexFromPoint(e.Location);
            Cursor = at >= 0 && Items[at] is Row && e.X > Width - LogicalToDeviceUnits(222) ? Cursors.Hand : Cursors.Default;
        }

        protected override void WndProc(ref Message m)
        {
            const int Down = 0x201, Twice = 0x203;
            if (m.Msg is Down or Twice)
            {
                var at = new Point((short)(m.LParam & 0xFFFF), (short)(m.LParam >> 16 & 0xFFFF));
                Focus(); // For the wheel.
                int index = IndexFromPoint(at);
                if (index >= 0 && index < Items.Count) Pressed?.Invoke(index, at);
                return;
            }
            base.WndProc(ref m);
        }

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] private static extern int SetWindowTheme(nint window, string name, string? list);
    }
}
