using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace PoETool;

/// What the player looks at in there, kept while the game runs. The socket and what they want are in the settings.
class JewelState(Timeless timeless)
{
    public Timeless Timeless => timeless;
    public JewelKind Kind = timeless.Kinds[0];
    public bool Finding = true;
    public int? Number;
    public Leader? Leader;
    /// The jewel that was under the mouse; its own extra modifiers only count for its own number.
    public JewelText? Jewel;

    public void Take(JewelText jewel) => (Jewel, Kind, Number, Leader, Finding) = (jewel, jewel.Kind, jewel.Number, jewel.Leader, false);
}

/// Timeless jewels: what a number turns the notables around a socket into, and which numbers are the best for what the player wants.
/// On the left the passive tree to pick the socket on, and below that what is around it.
class TimelessView : PanelView
{
    private const float Wide = 1080, Left = 22, Map = 470, Top = 124, AroundTop = Top + Map + 52, Around = 330, Right = Left + Map + 30, ListWide = Wide - Right - 22, End = AroundTop + Around + 74;
    /// How much of the tree goes into the maps, and how far the jewel reaches, in its own units. All of the tree, and room for the names around it.
    private const float Half = 14300, Closest = 10, Reach = 1260, NearHalf = 1500;
    private const float WantedTop = Top + 44, WantedHigh = 376, FoundTop = WantedTop + WantedHigh + 62, FoundRow = 32;
    private const int FoundRows = 9;
    private static readonly Color Name = Rgb(0xd8c79a), New = Rgb(0xe0813f), Bright = Rgb(0xcfc4ab);

    private readonly JewelState state;
    private readonly Timeless timeless;
    private readonly Settings settings;
    private JewelSocket? socket;
    private Bitmap? tree, near;
    private int nearOf;
    /// How many times larger than all of it the tree is, what is in the middle of its map, and what the picture of it was made for.
    private float zoom = 1;
    private PointF middle;
    private (float, PointF) treeOf;

    /// What is typed, and into which of the two boxes: the number or the words to look for.
    private enum Box { None, Number, Words }
    private Box typing;
    private bool fresh;
    private string number = "", words = "";

    private int top, wantedTop, foundTop, shownRows;
    private List<NumberFound> found = [];
    private bool busy;
    private int asked;

    /// To the trade site with these numbers.
    public event Action<JewelSearch>? NumbersWanted;
    /// For tests.
    public Task Finding { get; private set; } = Task.CompletedTask;
    public IReadOnlyList<NumberFound> Found => found;

    public TimelessView(JewelState state, Settings settings, Size game, CurrencyPictures logos, string fontPath) : base(game, logos, fontPath)
    {
        (this.state, timeless, this.settings, PanelWidth) = (state, state.Timeless, settings, Wide);
        socket = timeless.Sockets.FirstOrDefault(s => s.Id == settings.JewelSocket);
        number = state.Number?.ToString() ?? "";
        Look();
    }

    private JewelKind Kind => state.Kind;
    private List<string> Wanted => settings.JewelWanted.TryGetValue(Kind.Name, out var mine) ? mine : settings.JewelWanted[Kind.Name] = [];
    private bool Counts(int notable) => !settings.JewelSkipped.Contains(notable);
    private int Counted => socket?.Near.Count(Counts) ?? 0;

    public override bool IsMoving => busy;
    /// Enter.
    public override Task Search() => Task.CompletedTask;

    // ---- What happens.

    private void Pick(JewelSocket other)
    {
        socket = other;
        settings.JewelSocket = other.Id;
        settings.Save();
        top = 0;
        Look();
    }

    private void Show(JewelKind kind)
    {
        if (kind == Kind) return;
        (state.Kind, state.Leader, state.Number, number) = (kind, null, null, "");
        if (state.Jewel?.Kind == kind) { (state.Number, state.Leader) = (state.Jewel.Number, state.Jewel.Leader); number = state.Number.ToString()!; }
        top = wantedTop = 0;
        Look();
    }

    private void Show(int which)
    {
        (state.Number, number, state.Finding, top) = (which, which.ToString(), false, 0);
    }

    private void Want(string name)
    {
        if (!Wanted.Remove(name)) Wanted.Add(name);
        settings.Save();
        Look();
    }

    private void Skip(int notable)
    {
        if (!settings.JewelSkipped.Remove(notable)) settings.JewelSkipped.Add(notable);
        settings.Save();
        Look();
    }

    /// Goes through all the numbers again. That takes a moment the first time for each socket.
    private void Look() => Finding = LookNow();

    private async Task LookNow()
    {
        int mine = ++asked;
        foundTop = 0;
        if (socket is not { } there || Wanted.Count == 0) { (found, busy) = ([], false); return; }
        var (kind, wanted, skipped) = (Kind, Wanted.ToHashSet(), settings.JewelSkipped.ToHashSet());
        busy = true;
        var best = await Task.Run(() => timeless.Find(kind, there, n => !skipped.Contains(n), wanted));
        if (mine != asked) return;
        (found, busy) = (best, false);
        Change();
    }

    // ---- Typing.

    public override bool IsTyping => typing != Box.None;

    public override void Type(char key)
    {
        if (typing == Box.None) return;
        ref var text = ref (typing == Box.Number ? ref number : ref words);
        var before = fresh ? "" : text;
        if (key == '\b') text = before == "" ? "" : before[..^1];
        else if (typing == Box.Number ? char.IsAsciiDigit(key) && before.Length < 5 : !char.IsControl(key) && before.Length < 30) text = before + key;
        else return;
        fresh = false;
        if (typing == Box.Number) { state.Number = int.TryParse(number, out int typed) ? typed : null; top = 0; }
        else wantedTop = 0;
        Change();
    }

    public override void FinishTyping(bool keep = true)
    {
        if (typing == Box.Words && !keep) words = "";
        typing = Box.None;
        Change();
    }

    // ---- What it looks like.

    public override Bitmap Draw(double time, out Point corner)
    {
        var picture = new Bitmap((int)MathF.Ceiling(Wide * Scale), (int)MathF.Ceiling((End + 2) * Scale), PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(picture))
        {
            g.Clear(Color.FromArgb(244, 0, 0, 0));
            Compose(g, time);
        }
        corner = Placed(new((Game.Width - picture.Width) / 2f, (Game.Height - picture.Height) / 2f), picture.Size);
        Origin = Point.Empty;
        return Framed(picture, ref corner);
    }

    private void Compose(Graphics g, double time)
    {
        Prepare(g, Scale);
        Spots.Clear();
        using (var edge = new SolidBrush(Rgb(0x6b5630))) g.FillRectangle(edge, 0, 0, Wide, 2);
        DrawPin(g, Wide - 4, 8, drawn: false);
        Choose(g, 34, 26, [.. timeless.Kinds.Select(k => (k.Name, k == Kind, (Action)(() => Show(k))))]);
        Choose(g, 80, 21, [("Check a jewel", !state.Finding, () => state.Finding = false), ("Find a jewel", state.Finding, () => state.Finding = true)]);
        Rule(g, 96);
        DrawTree(g);
        DrawAround(g);
        if (state.Finding) DrawFinder(g, time); else DrawCheck(g);
        float y = Rule(g, End - 40);
        Centred(g, $"Experimental, made for the passive tree of {timeless.Tree}. Compare it with the game before you buy a jewel for it.", 16, Hint, y + 10);
        DrawBottom(g, End);
    }

    /// Words next to each other, one of them on.
    private void Choose(Graphics g, float middle, float size, (string Text, bool On, Action Click)[] all)
    {
        const float Between = 56;
        float x = (Wide - all.Sum(a => Width(g, a.Text, size)) - Between * (all.Length - 1)) / 2;
        foreach (var (text, on, click) in all)
        {
            float w = Width(g, text, size);
            Text(g, text, size, on ? Gold : Hover == text ? Bright : Quiet, x, middle);
            if (on) using (var under = new SolidBrush(Rgb(0xb48a42))) g.FillRectangle(under, x - 10, middle + size * 0.66f, w + 20, 2);
            Spots.Add(new(new(x - 14, middle - 17, w + 28, 36), click, Id: text));
            x += w + Between;
        }
    }

    // ---- The maps.

    private static readonly RectangleF Square = new(Left, Top, Map, Map);
    private float TreeScale => Map / 2 / Half * zoom;
    private PointF OnTree(float x, float y) => new(Left + Map / 2 + (x - middle.X) * TreeScale, Top + Map / 2 + (y - middle.Y) * TreeScale);

    /// What is under the mouse stays there.
    private void Zoom(int steps)
    {
        float x = Pointer.X - Left - Map / 2, y = Pointer.Y - Top - Map / 2, before = TreeScale;
        zoom = Math.Clamp(zoom * MathF.Pow(1.3f, steps), 1, Closest);
        LookAt(middle.X + x / before - x / TreeScale, middle.Y + y / before - y / TreeScale);
    }

    /// Never past the edge of the tree.
    private void LookAt(float x, float y)
    {
        float room = Half - Half / zoom;
        middle = new(Math.Clamp(x, -room, room), Math.Clamp(y, -room, room));
    }

    public override bool Holds(Point at) => zoom > 1 && Square.Contains(Inside(at));

    public override void Pull(float x, float y)
    {
        LookAt(middle.X - x / TreeScale, middle.Y - y / TreeScale);
        Change();
    }

    /// For tests.
    public (float Zoom, PointF Middle) Looks => (zoom, middle);

    private PointF OnNear(float x, float y)
    {
        float scale = Around / 2 / NearHalf;
        return new(Left + Map / 2 + (x - socket!.X) * scale, AroundTop + Around / 2 + (y - socket.Y) * scale);
    }

    /// The passive tree never changes, so it is drawn once.
    private Bitmap Background(float width, float height, Action<Graphics> draw)
    {
        var picture = new Bitmap((int)MathF.Ceiling(width * Scale), (int)MathF.Ceiling(height * Scale), PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(picture);
        Prepare(g, Scale);
        draw(g);
        return picture;
    }

    private void Put(Graphics g, Bitmap picture, float x, float y)
    {
        var before = g.Save();
        g.ResetTransform();
        g.DrawImage(picture, new Rectangle((int)(x * Scale), (int)(y * Scale), picture.Width, picture.Height));
        g.Restore(before);
    }

    private void DrawDots(Graphics g, Func<float, float, PointF> place, Func<int[], bool> seen, float line, float[] sizes)
    {
        using var pen = new Pen(Rgb(0x4a4231), line);
        foreach (var link in timeless.Links)
        {
            var (a, b) = (timeless.Dots[link[0]], timeless.Dots[link[1]]);
            if (seen(a) || seen(b)) g.DrawLine(pen, place(a[0], a[1]), place(b[0], b[1]));
        }
        Color[] inks = [Rgb(0x6e624a), Rgb(0xa08a5c), Rgb(0xb98f4a), Rgb(0x6e624a)];
        foreach (var dot in timeless.Dots)
        {
            if (!seen(dot) || sizes[dot[2]] is var r && r == 0) continue;
            var at = place(dot[0], dot[1]);
            using var ink = new SolidBrush(inks[dot[2]]);
            g.FillEllipse(ink, at.X - r, at.Y - r, 2 * r, 2 * r);
        }
    }

    private void DrawTree(Graphics g)
    {
        if (tree is null || treeOf != (zoom, middle))
        {
            tree?.Dispose();
            treeOf = (zoom, middle);
            float large = MathF.Sqrt(zoom), half = Half / zoom + 300;
            tree = Background(Map, Map, b =>
            {
                b.Clear(Rgb(0x0a0907));
                b.TranslateTransform(-Left, -Top);
                DrawDots(b, OnTree, d => Math.Abs(d[0] - middle.X) < half && Math.Abs(d[1] - middle.Y) < half, 0.8f * large, [0.9f * large, 1.8f * large, 2.6f * large, 0]);
            });
        }
        Put(g, tree, Left, Top);
        Spots.Add(new(Square, Wheel: Zoom));
        var whole = g.Save();
        g.SetClip(Square);
        foreach (var start in timeless.Starts)
        {
            float w = Width(g, start.Name, 15), x, y;
            if (zoom > 1) (x, y) = OnTree(start.X, start.Y) is var at ? (at.X - w / 2, at.Y) : default;
            else
            {
                // Outside of the tree, on the side where the class starts.
                bool side = Math.Abs(start.X) > Math.Abs(start.Y) * 0.6f;
                x = side ? start.X < 0 ? Left + 8 : Left + Map - w - 8 : Left + Map / 2 - w / 2;
                y = start.Y < 0 ? Top + 13 : Top + Map - 13;
            }
            Text(g, start.Name, 15, Hint, x, y);
        }
        if (socket is not null)
        {
            var at = OnTree(socket.X, socket.Y);
            float reach = Reach * TreeScale;
            using var glow = new SolidBrush(Color.FromArgb(zoom > 1 ? 24 : 50, 255, 205, 110));
            using var ring = new Pen(Gold, 1.5f);
            g.FillEllipse(glow, at.X - reach, at.Y - reach, 2 * reach, 2 * reach);
            g.DrawEllipse(ring, at.X - reach, at.Y - reach, 2 * reach, 2 * reach);
        }
        string? named = null;
        // From close by, the mouse tells the notables apart.
        if (zoom > 2)
            foreach (var (id, notable) in timeless.Notables)
            {
                var at = OnTree(notable.X, notable.Y);
                if (!Square.Contains(at)) continue;
                if (Hover == "t" + id)
                {
                    named = notable.Name;
                    using var ring = new Pen(Gold, 2);
                    g.DrawEllipse(ring, at.X - 9, at.Y - 9, 18, 18);
                }
                Spots.Add(new(new(at.X - 9, at.Y - 9, 18, 18), Id: "t" + id));
            }
        JewelSocket? under = null;
        float size = 6.5f * MathF.Pow(zoom, 0.35f);
        foreach (var s in timeless.Sockets)
        {
            var at = OnTree(s.X, s.Y);
            if (!Square.Contains(at)) continue;
            var id = "s" + s.Id;
            bool over = Hover == id, lit = over || s == socket;
            if (over) under = s;
            float r = lit ? size * 1.35f : size, hit = Math.Max(10, size + 2);
            PointF[] shape = [new(at.X, at.Y - r), new(at.X + r, at.Y), new(at.X, at.Y + r), new(at.X - r, at.Y)];
            // Blue, to tell them from the rest of the tree: these are what to click.
            using var fill = new SolidBrush(lit ? Gold : Rgb(0x1d4a63));
            using var edge = new Pen(lit ? Color.White : Rgb(0x7fc4e8), 1.6f);
            g.FillPolygon(fill, shape);
            g.DrawPolygon(edge, shape);
            Spots.Add(new(new(at.X - hit, at.Y - hit, 2 * hit, 2 * hit), () => Pick(s), Id: id));
        }
        g.Restore(whole);
        using (var frame = new Pen(Line, 1.5f)) g.DrawRectangle(frame, Square.X, Square.Y, Square.Width, Square.Height);

        var text = under is null && named is not null ? named : (under ?? socket) is { } shown ? "Near " + timeless.Near(shown) : "Click the jewel socket you use";
        float high = 18;
        while (high > 13 && Width(g, text, high) > Map) high--;
        void Below(string line, float tall, Color ink, float y) => Text(g, line, tall, ink, Left + (Map - Width(g, line, tall)) / 2, y);
        Below(text, high, under is not null || named is not null ? Gold : socket is null ? Problem : Name, Top + Map + 18);
        Below(zoom > 1 ? "Scroll to zoom, drag to move" : "Scroll to zoom in", 15, Hint, Top + Map + 38);
    }

    /// The notables are numbered here as on the list.
    private void DrawAround(Graphics g)
    {
        if (socket is null) return;
        if (near is null || nearOf != socket.Id)
        {
            near?.Dispose();
            nearOf = socket.Id;
            near = Background(Map, Around, b =>
            {
                b.TranslateTransform(-Left, -AroundTop);
                using var round = new GraphicsPath();
                float reach = Around / 2 * Reach / NearHalf + 14, x = Left + Map / 2, y = AroundTop + Around / 2;
                round.AddEllipse(x - reach, y - reach, 2 * reach, 2 * reach);
                b.SetClip(round);
                using (var back = new SolidBrush(Rgb(0x0d0b08))) b.FillPath(back, round);
                DrawDots(b, OnNear, d => Math.Abs(d[0] - socket.X) < 2600 && Math.Abs(d[1] - socket.Y) < 2600, 1.6f, [3, 0, 8, 0]);
                b.ResetClip();
                using var ring = new Pen(Line, 1.5f);
                b.DrawEllipse(ring, x - reach, y - reach, 2 * reach, 2 * reach);
            });
        }
        Put(g, near, Left, AroundTop);
        var centre = OnNear(socket.X, socket.Y);
        DrawDiamond(g, centre.X, centre.Y, 11, true);

        var turned = Turned();
        int pointed = -1;
        for (int i = 0; i < socket.Near.Length; i++)
        {
            int id = socket.Near[i];
            var notable = timeless.Notables[id];
            var at = OnNear(notable.X, notable.Y);
            string spot = "n" + id, text = (i + 1).ToString();
            bool over = Hover == spot, on = !state.Finding || Counts(id), good = !state.Finding && turned is not null && Wanted.Contains(turned[i].Name);
            if (over) pointed = id;
            float r = over ? 14 : 12;
            using (var fill = new SolidBrush(over ? Rgb(0x4a3818) : on ? Rgb(0x2a2010) : Rgb(0x100e0b))) g.FillEllipse(fill, at.X - r, at.Y - r, 2 * r, 2 * r);
            using (var rim = new Pen(good ? Rising : on ? LineBright : Rgb(0x463a25), good ? 2.4f : 1.6f)) g.DrawEllipse(rim, at.X - r, at.Y - r, 2 * r, 2 * r);
            Text(g, text, 15, on ? Gold : Quiet, at.X - Width(g, text, 15) / 2, at.Y);
            Spots.Add(new(new(at.X - 14, at.Y - 14, 28, 28), state.Finding ? () => Skip(id) : null, Id: spot));
        }

        // What the one under the mouse is without the jewel.
        float y = AroundTop + Around + 2;
        if (pointed < 0)
        {
            if (state.Finding) Text(g, "Click the ones you don't take, so they don't count", 15, Hint, Left + (Map - Width(g, "Click the ones you don't take, so they don't count", 15)) / 2, y + 8);
            return;
        }
        var lines = Wrap(g, timeless.Notables[pointed].Name + ": " + string.Join(", ", timeless.Notables[pointed].Stats.Select(s => s.Replace("\n", " "))), 14, Map).ToList();
        if (lines.Count > 2) lines = [lines[0], lines[1].TrimEnd() + " …"];
        for (int i = 0; i < lines.Count; i++) Text(g, lines[i], 14, Pale, Left + (Map - Width(g, lines[i], 14)) / 2, y + i * 15);
    }

    // ---- One jewel.

    private record Turn(string Name, string[] Stats, bool Extra);

    /// What the notables near the socket become, in their order. Null without a socket or a number that exists.
    private List<Turn>? Turned()
    {
        if (socket is null || state.Number is not { } n || !Kind.Has(n)) return null;
        uint hidden = Timeless.Hidden(Kind, n, socket);
        var extra = state.Jewel is { } jewel && jewel.Kind == Kind && jewel.Number == n && socket.Sure ? Timeless.Place(socket, hidden, jewel.Overrides) : [];
        return [.. socket.Near.Select(i => extra.TryGetValue(i, out var o) ? new Turn(o.Name, o.Stats, true) : Kind.Pool[Timeless.Pick(Kind, i, hidden)] is var r ? new(r.Name, r.Stats, false) : null!)];
    }

    /// For tests: what the list says.
    public IEnumerable<string> Lines => Turned()?.Select((t, i) => $"{i + 1} {timeless.Notables[socket!.Near[i]].Name} -> {t.Name}{(t.Extra ? " (extra)" : "")}") ?? [];

    private void DrawBox(Graphics g, RectangleF box, Box which, string text, string empty)
    {
        bool on = typing == which, over = Hover == "box" + which;
        using (var fill = new SolidBrush(Rgb(0x0d0b08))) g.FillRectangle(fill, box);
        using (var border = new Pen(on ? LineBright : over ? Line : Rgb(0x4d4028))) g.DrawRectangle(border, box);
        float middle = box.Y + box.Height / 2, x = box.X + 12;
        Spots.Add(new(box, () => (typing, fresh) = (which, true), Id: "box" + which));
        if (text == "" && !on) Text(g, empty, 17, Hint, x, middle);
        else
        {
            float end = x + Width(g, text, 18);
            // All of it is replaced by the first key.
            if (on && fresh && text != "") using (var chosen = new SolidBrush(Rgb(0x7a5a20))) g.FillRectangle(chosen, x - 2, box.Y + 5, end - x + 4, box.Height - 10);
            Text(g, text, 18, Color.White, x, middle);
            if (on) using (var caret = new Pen(Color.White, 1.5f)) g.DrawLine(caret, end + 2, middle - 9, end + 2, middle + 9);
        }
    }

    private void Words(Graphics g, string text, float y, Color ink, float size = 18)
    {
        foreach (var line in Wrap(g, text, size, ListWide)) { Text(g, line, size, ink, Right, y); y += size + 6; }
    }

    private void DrawCheck(Graphics g)
    {
        float x = Text(g, "Number on the jewel", 19, Name, Right, Top + 16) + 14;
        DrawBox(g, new(x, Top, 110, 32), Box.Number, number, $"{Kind.First}-{Kind.Last}");
        float y = Top + 60;
        if (state.Number is { } n && !Kind.Has(n) && typing != Box.Number) { Words(g, $"{Kind.Name} only has numbers from {Kind.First} to {Kind.Last}.", y, Problem); return; }
        if (Turned() is not { } turned)
        {
            Words(g, socket is null ? "Click your jewel socket on the tree." : "Type the number that is on the jewel, or check its price in the game and click \"What it changes on your tree\".", y, Hint);
            return;
        }
        var mine = state.Jewel is { } j && j.Kind == Kind && j.Number == state.Number ? j.Overrides : [];
        if (mine.Length > 0)
        {
            var names = string.Join(" and ", mine.Select(o => o.Name));
            foreach (var line in Wrap(g, socket!.Sure ? $"Where {names} {(mine.Length > 1 ? "go" : "goes")} is our best guess." : $"{names} also {(mine.Length > 1 ? "replace two of these" : "replaces one of these")}, but we can't tell which in this socket.", 16, ListWide))
            { Text(g, line, 16, Problem, Right, y - 14); y += 20; }
        }
        if (socket!.Keystones.Length > 0) y = DrawKeystones(g, y - 14);
        else y -= 18;

        // As many as fit; the wheel does the rest.
        float from = y, until = End - 50;
        int last = turned.Count;
        float High(Turn t) => 48 + 17 * (t.Stats.Sum(s => Wrap(g, s, 15, ListWide - 50).Count()) - 1);
        int most = 0;
        for (float all = 0; most < last && (all += High(turned[^(most + 1)])) <= until - from; most++) { }
        top = Math.Clamp(top, 0, last - most);
        Spots.Add(new(new(Right - 10, from, ListWide + 20, until - from), Wheel: steps => top -= steps));
        int shown = 0;
        for (int i = top; i < last && y + High(turned[i]) <= until; i++, shown++)
        {
            var (turn, id) = (turned[i], socket.Near[i]);
            float high = High(turn);
            bool over = Hover == "n" + id, good = Wanted.Contains(turn.Name);
            if (i % 2 == 0) using (var stripe = new SolidBrush(Color.FromArgb(10, 255, 255, 255))) g.FillRectangle(stripe, Right - 8, y, ListWide + 12, high);
            if (over) Glow(g, Right - 8, y, ListWide + 12, high, 60);
            var index = (i + 1).ToString();
            Text(g, index, 17, Gold, Right + 12 - Width(g, index, 17) / 2, y + high / 2);
            float size = 19, room = ListWide - 46;
            string old = timeless.Notables[id].Name;
            while (size > 13 && Width(g, old, size - 3) + 26 + Width(g, turn.Name, size) > room) size--;
            float at = Text(g, old, size - 3, Hint, Right + 36, y + 15) + 7;
            using (var arrow = new SolidBrush(Hint)) g.FillPolygon(arrow, new PointF[] { new(at, y + 11), new(at + 7, y + 15), new(at, y + 19) });
            Text(g, turn.Name, size, turn.Extra ? Problem : good ? Rising : New, at + 15, y + 15);
            float line = y + 35;
            foreach (var stat in turn.Stats.SelectMany(s => Wrap(g, s, 15, ListWide - 50))) { Text(g, stat, 15, Pale, Right + 36, line); line += 17; }
            Spots.Add(new(new(Right - 8, y, ListWide + 12, high), null, steps => top -= steps, Id: "n" + id));
            y += high;
        }
        DrawBar(g, from, until - from, top, shown, last);
    }

    /// Only the leader on the jewel says what these become.
    private float DrawKeystones(Graphics g, float y)
    {
        float x = Right;
        foreach (var leader in Kind.Leaders)
        {
            bool on = state.Leader == leader;
            Text(g, leader.Name, 18, on ? Gold : Hover == leader.Name ? Bright : Quiet, x, y);
            float w = Width(g, leader.Name, 18);
            Spots.Add(new(new(x - 8, y - 14, w + 16, 28), () => state.Leader = on ? null : leader, Id: leader.Name));
            x += w + 26;
        }
        y += 24;
        var said = state.Leader is { } l ? $"{string.Join(" and ", socket!.Keystones)} → {l.Keystone}: {string.Join(", ", l.Stats)}" : $"Click the name on the jewel to see what the keystone {string.Join(" and ", socket!.Keystones)} becomes.";
        foreach (var line in Wrap(g, said, 15, ListWide)) { Text(g, line, 15, state.Leader is null ? Hint : Pale, Right, y); y += 18; }
        return y + 2;
    }

    private static void DrawBar(Graphics g, float y, float high, int first, int rows, int all)
    {
        if (all <= rows || rows == 0) return;
        float bar = Math.Max(18, high * rows / all);
        using var ink = new SolidBrush(Color.FromArgb(170, 0x8a, 0x6d, 0x3a));
        g.FillRectangle(ink, Wide - 12, y + (high - bar) * Math.Clamp(first / (float)(all - rows), 0, 1), 4, bar);
    }

    // ---- The best numbers.

    private void DrawFinder(Graphics g, double time)
    {
        DrawBox(g, new(Right, Top, ListWide - 120, 32), Box.Words, words, "What do you want? Try \"spell\" or \"life\"");
        var chosen = $"{Wanted.Count} chosen";
        Text(g, chosen, 17, Wanted.Count > 0 ? Gold : Hint, Right + ListWide - Width(g, chosen, 17), Top + 9);
        if (Wanted.Count > 0)
        {
            float w = Width(g, "Clear", 15);
            Text(g, "Clear", 15, Hover == "clear" ? Gold : Hint, Right + ListWide - w, Top + 29);
            Spots.Add(new(new(Right + ListWide - w - 10, Top + 19, w + 16, 20), () => { Wanted.Clear(); settings.Save(); Look(); }, Id: "clear"));
        }

        var all = words.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var list = Kind.Pool.Where(p => all.All(w => p.Name.Contains(w, StringComparison.OrdinalIgnoreCase) || p.Stats.Any(s => s.Contains(w, StringComparison.OrdinalIgnoreCase)))).ToList();
        float y = WantedTop, until = WantedTop + WantedHigh;
        List<string> Said(Replacement p) => [.. Wrap(g, string.Join(" · ", p.Stats), 15, ListWide - 44)];
        float High(Replacement p) => 30 + 17 * Said(p).Count;
        int most = 0;
        for (float sum = 0; most < list.Count && (sum += High(list[^(most + 1)])) <= WantedHigh; most++) { }
        wantedTop = Math.Clamp(wantedTop, 0, list.Count - most);
        Spots.Add(new(new(Right - 10, y, ListWide + 20, WantedHigh), Wheel: steps => wantedTop -= steps * 2));
        if (list.Count == 0) Words(g, "None of them has that.", y + 20, Hint);
        int shown = 0;
        for (int i = wantedTop; i < list.Count && y + High(list[i]) <= until; i++, shown++)
        {
            var (p, high) = (list[i], High(list[i]));
            bool on = Wanted.Contains(p.Name), over = Hover == "w" + p.Name;
            if (i % 2 == 0) using (var stripe = new SolidBrush(Color.FromArgb(10, 255, 255, 255))) g.FillRectangle(stripe, Right - 8, y, ListWide + 12, high);
            if (over) Glow(g, Right - 8, y, ListWide + 12, high, 60);
            DrawDiamond(g, Right + 9, y + high / 2, 8, on);
            Text(g, p.Name, 18, on ? Gold : over ? Bright : Name, Right + 32, y + 14);
            float line = y + 33;
            foreach (var said in Said(p)) { Text(g, said, 15, on ? Bright : Pale, Right + 32, line); line += 17; }
            Spots.Add(new(new(Right - 8, y, ListWide + 12, high), () => Want(p.Name), steps => wantedTop -= steps * 2, Id: "w" + p.Name));
            y += high;
        }
        DrawBar(g, WantedTop, WantedHigh, wantedTop, shown, list.Count);

        using (var line = new SolidBrush(Color.FromArgb(90, Line))) g.FillRectangle(line, Right - 8, until + 5, ListWide + 12, 1);
        y = until + 28;
        if (busy) { DrawBusy(g, y + 30, time); return; }
        if (socket is null) { Words(g, "Click your jewel socket on the tree.", y, Problem); return; }
        if (Wanted.Count == 0) { Words(g, "Click what you want above, and the best numbers for your socket show here.", y, Hint); return; }
        if (found.Count == 0) { Words(g, Counted == 0 ? "All notables around the socket are off. Click some of them on the left." : "No number does that here.", y, Hint); return; }
        var best = found[0].Hits;
        int many = found.Count(f => f.Hits == best);
        Words(g, $"Best for this socket: {best} of {Counted} notables, with {many:N0} {(many == 1 ? "number" : "numbers")}", y, Pale);
        DrawFound(g);
    }

    private void DrawFound(Graphics g)
    {
        foundTop = Math.Clamp(foundTop, 0, Math.Max(0, found.Count - FoundRows));
        Spots.Add(new(new(Right - 10, FoundTop, ListWide + 20, FoundRows * FoundRow), Wheel: steps => foundTop -= steps * 3));
        shownRows = Math.Min(FoundRows, found.Count);
        for (int i = 0; i < shownRows; i++)
        {
            var f = found[foundTop + i];
            float y = FoundTop + i * FoundRow, middle = y + FoundRow / 2;
            var id = "f" + f.Number;
            bool over = Hover == id;
            if (i % 2 == 0) using (var stripe = new SolidBrush(Color.FromArgb(10, 255, 255, 255))) g.FillRectangle(stripe, Right - 8, y, ListWide + 12, FoundRow);
            if (over) Glow(g, Right - 8, y, ListWide + 12, FoundRow, 76);
            Text(g, f.Number.ToString(), 20, over ? Gold : Rgb(0xecd096), Right, middle);
            Text(g, $"{f.Hits} of {Counted}", 17, Rising, Right + 74, middle);
            uint hidden = Timeless.Hidden(Kind, f.Number, socket!);
            var what = string.Join(", ", socket!.Near.Where(Counts).Select(n => Kind.Pool[Timeless.Pick(Kind, n, hidden)].Name).Where(Wanted.Contains).GroupBy(n => n).OrderByDescending(n => n.Count())
                .Select(n => n.Count() > 1 ? $"{n.Count()}× {n.Key}" : n.Key));
            float room = ListWide - 146, size = 15;
            if (Width(g, what, size) > room) { while (Width(g, what + "…", size) > room) what = what[..^1]; what += "…"; }
            Text(g, what, size, Pale, Right + 146, middle);
            Spots.Add(new(new(Right - 8, y, ListWide + 12, FoundRow), () => Show(f.Number), steps => foundTop -= steps * 3, Id: id));
        }
        DrawBar(g, FoundTop, FoundRows * FoundRow, foundTop, shownRows, found.Count);

        // In the middle of the list, not of the whole panel.
        var before = g.Save();
        int spots = Spots.Count;
        float move = Right + ListWide / 2 - Wide / 2;
        g.TranslateTransform(move, 0);
        DrawButton(g, FoundTop + FoundRows * FoundRow + 8, "Search trade for the best ones", () => NumbersWanted?.Invoke(new(timeless, Kind, socket!, found, Counted, null)), "trade");
        g.Restore(before);
        for (int i = spots; i < Spots.Count; i++) Spots[i] = Spots[i] with { Area = Spots[i].Area with { X = Spots[i].Area.X + move } };
    }

    private void DrawBusy(Graphics g, float y, double time)
    {
        var before = g.Save();
        g.TranslateTransform(Right + ListWide / 2 - Wide / 2, 0);
        DrawDots(g, y, time);
        g.Restore(before);
    }

    /// For tests: where something to click is, in the panel at 1440 pixels.
    public PointF Middle(string id) => Spots.Last(s => s.Id == id).Area is var a ? new(a.X + a.Width / 2, a.Y + a.Height / 2) : default;

    public override void Dispose()
    {
        tree?.Dispose();
        near?.Dispose();
        base.Dispose();
    }
}
