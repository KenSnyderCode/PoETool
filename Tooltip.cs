using System.Diagnostics;
using System.Text.RegularExpressions;

namespace PoETool;

enum LabelState { Working, Done, Unreadable }

/// Something to draw beside a modifier: its right edge and vertical middle, in picture coordinates.
record Label(LabelState State, string Text, Color Color, float Right, float MiddleY, float FontSize);

class ReadResult
{
    public List<Label> Labels { get; set; } = [];
    /// What was read and decided, for tuning.
    public List<string> Log { get; } = [];
    public int Tooltips { get; set; }
}

/// Finds item tooltips in a picture of the game and works out what to draw on them.
partial class TooltipReader(Weights weights)
{
    [GeneratedRegex(@"[I1L]TEM\s*LEVEL\s*(\w{1,3})", RegexOptions.IgnoreCase)]
    private static partial Regex ItemLevel();

    [GeneratedRegex(@"^T[\dIl|]{1,2}$")]
    private static partial Regex TierLabel();
    // What the game writes to the right of a modifier: a tier, or "CoW" on the league's red ones.
    [GeneratedRegex(@"^(T[\dIl|]{1,2}|C[O0]W)$", RegexOptions.IgnoreCase)]
    private static partial Regex RightLabel();
    // Its first letters are often misread: "IIQUE".
    [GeneratedRegex(@"^\w{0,3}QUE$", RegexOptions.IgnoreCase)]
    private static partial Regex UniqueLabel();
    [GeneratedRegex(@"(?<=[A-Za-z]) +[TI]?\d{1,2}$")]
    private static partial Regex LabelRest();

    [GeneratedRegex(@"(?<![\d.,])(\d{2,})\s*\)")]
    private static partial Regex RangeEnd();

    [GeneratedRegex(@"^(PREFIX|SUFFIX|IMPLICIT|UNIQUE)$", RegexOptions.IgnoreCase)]
    private static partial Regex SideLabel();

    /// Looks at one picture until everything is read or every approach has been tried.
    /// `progress` gets the labels so far each time there is news, from any thread.
    public ReadResult Read(Bitmap picture, Action<List<Label>>? progress = null, CancellationToken stop = default)
    {
        var result = new ReadResult();
        var clock = Stopwatch.StartNew();
        var look = FirstLook(picture, 1, Cleanup.Normal);
        var anchors = Anchors(look);
        if (anchors.Count == 0 && !stop.IsCancellationRequested)
        {
            look = FirstLook(picture, 1.5f, Cleanup.Soft);
            anchors = Anchors(look);
        }
        result.Log.Add($"{clock.ElapsedMilliseconds,4} ms  found {anchors.Count} tooltips");
        result.Tooltips = anchors.Count;

        var tooltips = anchors.Select(anchor => new Tooltip(weights, picture, anchor, Below(anchor, anchors), clock)).ToList();
        void Publish()
        {
            lock (result)
            {
                result.Labels = tooltips.SelectMany(t => t.Labels).ToList();
                if (!stop.IsCancellationRequested) progress?.Invoke(result.Labels);
            }
        }
        foreach (var t in tooltips) t.Guess(look);
        if (tooltips.Any(t => t.Labels.Count > 0)) Publish();
        Task.WhenAll(tooltips.Select(t => Task.Run(() => t.Read(Publish, stop)))).GetAwaiter().GetResult();
        Publish();
        foreach (var t in tooltips) result.Log.AddRange(t.Log);
        result.Log.Add($"{clock.ElapsedMilliseconds,4} ms  finished");
        return result;
    }

    /// Reads the whole picture in three overlapping parts at once, which is faster than in one go.
    public static List<Row> FirstLook(Bitmap picture, float scale, Cleanup cleanup)
    {
        int width = picture.Width, height = picture.Height;
        return Task.WhenAll(new[] { 0f, 0.3f, 0.6f }.Select(x => Task.Run(() =>
            ScreenText.Read(picture, new Rectangle((int)(x * width), 0, (int)(0.4f * width) + 1, height), scale, cleanup)[0])))
            .GetAwaiter().GetResult().SelectMany(r => r).ToList();
    }

    /// The "Ring: Item Level 82" lines. Parts of the picture overlap, so the same one can turn up twice.
    public static List<Row> Anchors(List<Row> look)
    {
        var anchors = new List<Row>();
        foreach (var row in look.Where(r => ItemLevel().IsMatch(r.Text)).OrderByDescending(r => r.Text.Length))
            if (!anchors.Any(a => Math.Abs(a.MiddleY - row.MiddleY) < a.Box.Height && Math.Abs(a.MiddleX - row.MiddleX) < a.Box.Height * 8))
                anchors.Add(row);
        return anchors;
    }

    /// Where the next tooltip starts when they are stacked (comparing with equipped rings).
    private static float Below(Row anchor, List<Row> anchors)
    {
        float line = anchor.Box.Height;
        return anchors.Where(a => a.Box.Top > anchor.Box.Bottom && Math.Abs(a.MiddleX - anchor.MiddleX) < line * 10)
            .Select(a => a.Box.Top - line * 3.5f).DefaultIfEmpty(anchor.Box.Top + line * 45).Min();
    }

    /// One tooltip on the screen. Positions follow from its item level line, which is centred.
    private class Tooltip(Weights weights, Bitmap picture, Row anchor, float bottom, Stopwatch clock)
    {
        private readonly float line = anchor.Box.Height;
        private float centre = anchor.MiddleX;
        private int itemLevel = 100;
        private string page = "";
        private List<Word> words = [];
        private readonly List<Entry> entries = [];

        public List<string> Log { get; } = [];
        public List<Label> Labels { get; private set; } = [];

        private class Entry(Row row, List<(Mod Mod, int Line)> matches)
        {
            public Row Row = row;
            public List<(Mod Mod, int Line)> Matches = matches;
            public LabelState State = LabelState.Done;
            public bool Wrapped;
            public float LabelY = row.MiddleY;
            /// Clean reads that are no known tier, by their numbers. See IsNoRoll.
            public readonly Dictionary<string, int> Others = [];
        }

        private void Say(string text)
        {
            lock (Log) Log.Add($"{clock.ElapsedMilliseconds,4} ms  {text}");
        }

        /// Puts the centre where the modifiers are centred that were read completely. The item level line,
        /// which it comes from at first, is off when a word of it was missed.
        private void Centre(IEnumerable<Row> rows, string page)
        {
            var whole = rows.Where(r => r.Box.Top > anchor.Box.Bottom && r.Box.Bottom < bottom && r.Box.Left < centre && r.Box.Right > centre
                && Math.Abs(r.MiddleX - centre) < line * 4 && weights.Match(page, LineText.Parse(r.Text)).Count > 0)
                .Select(r => r.MiddleX).Order().ToList();
            if (whole.Count > 0) centre = whole[whole.Count / 2];
        }

        /// Quick placeholders from the first look, before the careful read.
        public void Guess(List<Row> look)
        {
            var column = Column(look);
            if (ItemKind.Page(weights, anchor.Text, Name(look), column) is not { } guess) return;
            Centre(look, guess);
            column = Column(look);
            words = look.SelectMany(r => r.Words).ToList();
            if (IsUnique()) return;
            float right = RightEdge(column.Select(r => r.Box.Right).DefaultIfEmpty(centre).Max(), column);
            Labels = column.Where(r => !r.Text.Contains(':') && !IsAboveRolls(r))
                .Where(r => LineText.Parse(r.Text) is var l && (weights.Match(guess, l).Count > 0 || weights.LooksMisread(guess, l)))
                .GroupBy(r => MathF.Round(r.MiddleY / line)).Select(g => Working(g.First().MiddleY, right)).ToList();
        }

        public void Read(Action publish, CancellationToken stop)
        {
            if (stop.IsCancellationRequested) return;
            var area = Rectangle.Round(RectangleF.FromLTRB(centre - 36 * line, anchor.Box.Top - 5 * line, centre + 36 * line, bottom));
            var reads = ScreenText.Read(picture, area, line < 26 ? 2 : 1, Cleanup.Normal, Cleanup.Strict, Cleanup.Soft);
            Sort(reads);
            Say($"{page}, item level {itemLevel}");
            foreach (var e in entries) Say($"  {e.Row.Text}{(e.Matches.Count > 0 ? "  (ok)" : e.State == LabelState.Working ? "  (try again)" : "")}");
            Update();
            publish();

            var missing = entries.Where(e => e.State == LabelState.Working).ToList();
            Parallel.ForEach(missing, new ParallelOptions { MaxDegreeOfParallelism = 4 }, entry =>
            {
                var found = ReadAgain(entry, stop);
                lock (entries)
                {
                    entry.Matches = found ?? [];
                    entry.State = found is null ? LabelState.Unreadable : LabelState.Done;
                    Update();
                }
                publish();
            });
            foreach (var l in Labels) Say($"  {l.Text}");
        }

        /// Works out the item and its lines from several reads of the same tooltip.
        private void Sort(List<List<Row>> reads)
        {
            // The careful reads are better than the first look, so they come first.
            var headers = reads.SelectMany(r => r).Where(r => ItemLevel().IsMatch(r.Text) && Math.Abs(r.MiddleY - anchor.MiddleY) < line
                && Math.Abs(r.MiddleX - centre) < line * 4).Append(anchor).ToList();
            // Part of it may be missing: "Jewel:" for one. The widest is the most complete.
            centre = headers.MaxBy(h => h.Box.Width)!.MiddleX;
            itemLevel = headers.Select(h => int.TryParse(LineText.FixDigits(ItemLevel().Match(h.Text).Groups[1].Value), out int l) ? l : 0)
                .FirstOrDefault(l => l is > 0 and <= 100, 100);
            var rows = reads.SelectMany(Column).ToList();
            words = reads.SelectMany(r => r).SelectMany(r => r.Words).ToList();
            var name = string.Join(" ", reads.Select(Name));
            page = headers.Select(h => ItemKind.Page(weights, h.Text, name, rows)).FirstOrDefault(p => p is not null) ?? "";
            if (page == "")
            {
                Say("not a supported item: " + name + " | " + string.Join(" | ", headers.Concat(rows).Select(r => r.Text)));
                return;
            }
            if (IsUnique())
            {
                Say("a unique: its modifiers are fixed, not rolled");
                return;
            }
            Centre(reads.SelectMany(r => r), page);
            rows = reads.SelectMany(Column).ToList();
            // The same line from each read: keep the first version that is a known modifier.
            foreach (var row in rows)
            {
                var found = weights.Match(page, LineText.Parse(row.Text));
                var same = entries.FirstOrDefault(e => Math.Abs(e.Row.MiddleY - row.MiddleY) < line * 0.6f);
                if (same is null) entries.Add(same = new(row, found));
                else if (same.Matches.Count == 0 && found.Count > 0) (same.Row, same.Matches) = (row, found);
                else if (same.Matches.Count == 0 && row.Box.Width > same.Row.Box.Width) same.Row = row;
                if (found.Count == 0) IsNoRoll(same, LineText.Parse(row.Text));
            }
            entries.Sort((a, b) => a.Row.MiddleY.CompareTo(b.Row.MiddleY));
            JoinWrapped();
            foreach (var e in entries)
                if (e.Matches.Count == 0 && !e.Row.Text.Contains(':') && !IsAboveRolls(e.Row)
                    && !e.Others.Values.Any(times => times >= NoRollReads)
                    // A line with the game's tier label is a roll, however little of it was read.
                    && (weights.HasModifierWords(page, LineText.Parse(e.Row.Text)) || TierAt(e.Row) is not null))
                    e.State = LabelState.Working;
        }

        /// Long modifiers wrap onto a second line. Joins two lines when neither is a modifier but
        /// together they have the words of one.
        private void JoinWrapped()
        {
            for (int i = 0; i + 1 < entries.Count; i++)
            {
                Entry first = entries[i], second = entries[i + 1];
                if (first.Matches.Count > 0 || second.Matches.Count > 0 || first.Row.Text.Contains(':')
                    || second.Row.MiddleY - first.Row.MiddleY > line * 2) continue;
                var both = new Row([.. first.Row.Words, .. second.Row.Words]);
                double score = weights.WordScore(page, LineText.Parse(both.Text));
                if (score < 0.75 || score < 0.1 + Math.Max(weights.WordScore(page, LineText.Parse(first.Row.Text)), weights.WordScore(page, LineText.Parse(second.Row.Text)))) continue;
                entries[i] = new(both, weights.Match(page, LineText.Parse(both.Text))) { LabelY = (first.Row.MiddleY + second.Row.MiddleY) / 2, Wrapped = true };
                entries.RemoveAt(i + 1);
            }
        }

        /// Tries one line in different ways until it is a known modifier. Null when nothing worked;
        /// empty when it was read fine but is no rollable modifier, such as a rune.
        private List<(Mod Mod, int Line)>? ReadAgain(Entry entry, CancellationToken stop)
        {
            var row = entry.Row;
            // The text is centred, so its longer half tells where the other end must be.
            float half = Math.Max(row.Box.Right - centre, centre - row.Box.Left) + line * 1.5f;
            var strip = Rectangle.Round(RectangleF.FromLTRB(centre - half, row.Box.Top - line * 0.3f, centre + half, row.Box.Bottom + line * 0.3f));
            bool triedGap = false;
            foreach (var (scale, cleanup) in Attempts)
            {
                if (stop.IsCancellationRequested) return null;
                var reads = ScreenText.Read(picture, strip, scale, cleanup)[0];
                // A long line can fall apart, and a wrapped one has two rows: try the whole as well.
                var texts = entry.Wrapped ? [] : reads.Select(r => r.Text).ToList();
                if (reads.Count > 1 || entry.Wrapped) texts.Add(string.Join(" ", reads.Select(r => r.Text)));
                // The edge of the game's own tier label can get in: "TO ATTACKS 3".
                texts.AddRange(texts.Where(t => LabelRest().IsMatch(t)).Select(t => LabelRest().Replace(t, "")).ToList());
                foreach (var again in texts)
                {
                    var text = LineText.Parse(again);
                    var found = weights.Match(page, text);
                    Say($"    x{scale} {cleanup.Name}: {again}{(found.Count > 0 ? "  (ok)" : "")}");
                    if (found.Count > 0) return found;
                    if (IsNoRoll(entry, text)) return [];
                }
                if (!triedGap && !entry.Wrapped && reads.Count > 0)
                {
                    triedGap = true;
                    if (ReadGap(row, [.. reads.SelectMany(r => r.Words).OrderBy(w => w.Box.Left)], stop) is { } gap) return gap;
                }
            }
            // The words with the game's own tier label are enough when only one modifier has those words.
            if (TierAt(row) is { } tier && weights.MatchTier(page, LineText.Parse(row.Text), tier) is { } mod)
            {
                Say($"    from its tier label T{tier}: {row.Text}");
                return [(mod, 0)];
            }
            return null;
        }

        /// Windows leaves out some numbers completely, "44(41-45)" for one, however clean the picture is.
        /// It does see them with the characters spread apart. The range alone is enough, so the first
        /// characters, which belong to the roll, may go.
        private List<(Mod Mod, int Line)>? ReadGap(Row row, List<Word> seen, CancellationToken stop)
        {
            if (!weights.MissesNumbers(page, LineText.Parse(string.Join(" ", seen.Select(w => w.Text))))) return null;
            // The biggest hole: between two words, or before the first one, because the text is centred.
            float start = 2 * centre - seen[^1].Box.Right - line * 0.5f, end = seen[0].Box.Left;
            int before = 0;
            for (int i = 1; i < seen.Count; i++)
                if (seen[i].Box.Left - seen[i - 1].Box.Right > end - start) (start, end, before) = (seen[i - 1].Box.Right, seen[i].Box.Left, i);
            if (end - start < line * 1.5f) return null;

            var rest = Rectangle.Round(RectangleF.FromLTRB(start, row.Box.Top - line * 0.3f, seen[^1].Box.Right + line * 0.3f, row.Box.Bottom + line * 0.3f));
            var ends = new Dictionary<Mod, int>();
            foreach (var (drop, space, scale, cleanup) in Spreads)
            {
                if (stop.IsCancellationRequested) return null;
                using var spread = ScreenText.Spread(picture, rest, end, drop, space);
                if (spread is null) return null;
                var read = ScreenText.Read(spread, new Rectangle(Point.Empty, spread.Size), scale, cleanup)[0];
                var text = string.Join(" ", seen.Take(before).Select(w => w.Text).Concat(read.Select(r => r.Text)));
                var found = weights.Match(page, LineText.Parse(text));
                Say($"      spread {drop}/{space} x{scale} {cleanup.Name}: {text}{(found.Count > 0 ? "  (ok)" : "")}");
                if (found.Count > 0) return found;
                // "-45)" is the end of the range, which can be enough. Two reads have to agree on it.
                if (RangeEnd().Match(text) is { Success: true } last && weights.MatchEnd(page, LineText.Parse(text).Letters, last.Groups[1].Value) is { } mod
                    && (ends[mod] = ends.GetValueOrDefault(mod) + 1) == 2)
                {
                    Say($"      from the end of its range, {last.Groups[1].Value}");
                    return [(mod, 0)];
                }
            }
            return null;
        }

        private static readonly (int Drop, int Space, float Scale, Cleanup Cleanup)[] Spreads =
        [
            (2, 1, 1.5f, Cleanup.Strict), (0, 2, 2.5f, Cleanup.Strict), (2, 2, 2.5f, Cleanup.Soft), (1, 1, 1.5f, Cleanup.Strict),
            (3, 1, 2.5f, Cleanup.Normal), (2, 1, 3.5f, Cleanup.Normal), (0, 1, 1.5f, Cleanup.Normal), (3, 2, 1.5f, Cleanup.Strict),
            (1, 2, 3.5f, Cleanup.Soft), (0, 3, 3.5f, Cleanup.Normal),
        ];

        private const int NoRollReads = 3;

        /// Notes a read whose words are a modifier's but whose numbers are no tier. One such read may
        /// be a misread digit; several that agree mean it is a rune or the like. Never when the game shows a tier.
        private bool IsNoRoll(Entry entry, LineText text)
        {
            if (!weights.IsComplete(page, text) || text.Numbers.Any(n => n.IsUnsure) || TierAt(entry.Row) is not null) return false;
            var numbers = string.Join(" ", text.Numbers.Select(n => $"{n.Low}-{n.High}"));
            entry.Others[numbers] = entry.Others.GetValueOrDefault(numbers) + 1;
            return entry.Others[numbers] >= NoRollReads;
        }

        private static readonly (float Scale, Cleanup Cleanup)[] Attempts =
        [
            (2.5f, Cleanup.Normal), (3f, Cleanup.Strict), (2.5f, Cleanup.Blue), (2.5f, Cleanup.Soft), (3f, Cleanup.Auto),
            (4f, Cleanup.Normal), (2f, Cleanup.Blue), (2.5f, Cleanup.Binary), (3.5f, Cleanup.Gentle), (1.5f, Cleanup.Normal),
            (4f, Cleanup.Blue), (2.2f, Cleanup.Strict), (5f, Cleanup.Soft), (2.8f, Cleanup.Gentle),
        ];

        /// Rebuilds the labels from what is known now.
        private void Update()
        {
            var picked = new List<(Entry Entry, Mod Mod, float Y)>();
            for (int i = 0; i < entries.Count; i++)
            {
                bool Neighbour(int j, Mod mod, int notLine) =>
                    j >= 0 && j < entries.Count && entries[j].Matches.Any(x => x.Mod == mod && x.Line != notLine);

                var row = entries[i].Row;
                if (entries[i].Matches.Count == 0 || IsAboveRolls(row)) continue;
                // A two-line modifier only counts when its other line is right above or below.
                var matches = entries[i].Matches;
                var pairs = matches.Where(x => x.Mod.Lines.Length > 1
                    && (Neighbour(i - 1, x.Mod, x.Line) || Neighbour(i + 1, x.Mod, x.Line))).Select(x => x.Mod).ToList();
                var options = pairs.Count > 0 ? pairs : matches.Where(x => x.Mod.Lines.Length == 1).Select(x => x.Mod).ToList();
                if (options.Count == 0) continue;
                var mod = options[0];
                if (options.Count > 1 && TierAt(row) is { } shown) mod = options.FirstOrDefault(m => m.Tier == shown) ?? mod;

                if (picked.Count > 0 && picked[^1].Mod == mod && mod.Lines.Length > 1)
                {
                    // One modifier on two lines: between them, where the game puts its own label.
                    picked[^1] = picked[^1] with { Y = (picked[^1].Entry.Row.MiddleY + row.MiddleY) / 2 };
                    continue;
                }
                // Implicits and runes come first, so a repeated family means the earlier one was not a real roll.
                picked.RemoveAll(p => p.Mod.Family == mod.Family && p.Mod.Side == mod.Side);
                picked.Add((entries[i], mod, entries[i].LabelY));
            }
            var open = entries.Where(e => e.State != LabelState.Done).ToList();
            if (picked.Count + open.Count == 0) { Labels = []; return; }

            var rows = picked.Select(p => p.Entry.Row).Concat(open.Select(e => e.Row)).ToList();
            float right = RightEdge(rows.Max(r => r.Box.Right), rows);
            Labels = picked.Select(p =>
            {
                if (p.Mod.Unknown) return new Label(LabelState.Done, "n/a", Color.FromArgb(120, 120, 120), right, p.Y, line * 0.9f);
                double chance = weights.Chance(page, p.Mod, itemLevel);
                var text = (p.Mod.Estimated ? "*" : "") + (chance * 100).ToString(chance < 0.001 ? "0.00" : "0.0") + "%";
                return new Label(LabelState.Done, text, Rarity(chance), right, p.Y, line * 0.9f);
            }).Concat(open.Select(e => e.State == LabelState.Working ? Working(e.LabelY, right)
                : new Label(LabelState.Unreadable, "?", Color.FromArgb(120, 120, 120), right, e.LabelY, line * 0.9f))).ToList();
        }

        private Label Working(float y, float right) => new(LabelState.Working, "", Color.Empty, right, y, line * 0.9f);

        /// The item's name and base, on the two lines above the item level.
        private string Name(List<Row> rows) => string.Join(" ", rows.Where(r => r.MiddleY < anchor.Box.Top && r.MiddleY > anchor.Box.Top - line * 5
            && r.Box.Left < centre && r.Box.Right > centre).Select(r => r.Text));

        /// The lines of text down the middle of this tooltip. When Windows leaves out a number, a line is in
        /// two pieces with a hole between them; those are put back together.
        private List<Row> Column(List<Row> rows)
        {
            // Lines are centred, so a whole one sticks out equally far on both sides.
            float Lopsided(Row r) => Math.Abs(r.Box.Left + r.Box.Right - 2 * centre);
            var inside = rows.Where(r => r.Box.Top > anchor.Box.Top + line * 0.5f && r.Box.Bottom < bottom).ToList();
            var middle = new List<Row>();
            foreach (var row in inside.Where(r => r.Box.Left < centre && r.Box.Right > centre))
            {
                // The hole can be beside the middle: "Shades have" [14(10-15)%] "increased maximum Life".
                var whole = Lopsided(row) < line * 1.5f ? null : inside
                    .Where(r => Math.Abs(r.MiddleY - row.MiddleY) < line * 0.6f && (r.Box.Right <= row.Box.Left || r.Box.Left >= row.Box.Right))
                    .Select(r => r.Box.Left < row.Box.Left ? new Row([.. r.Words, .. row.Words]) : new Row([.. row.Words, .. r.Words]))
                    .MinBy(Lopsided);
                middle.Add(whole is not null && Lopsided(whole) < line * 1.5f ? whole : row);
            }
            // Or at the very middle, with a piece on either side of it.
            foreach (var left in inside.Where(r => r.Box.Right <= centre && r.Box.Right > centre - line * 10))
            {
                var right = inside.Where(r => r.Box.Left >= centre && r.Box.Left < centre + line * 10 && Math.Abs(r.MiddleY - left.MiddleY) < line * 0.6f)
                    .MinBy(r => r.Box.Left);
                if (right is not null && new Row([.. left.Words, .. right.Words]) is var both && Lopsided(both) < line * 1.5f
                    && !middle.Any(r => Math.Abs(r.MiddleY - left.MiddleY) < line * 0.6f))
                    middle.Add(both);
            }
            return middle;
        }

        /// Where numbers end: just left of the widest of the game's own labels ("T1", "CoW").
        private float RightEdge(float longest, List<Row> rows)
        {
            // The label of a modifier on two lines is halfway between them, a bit further from either.
            bool Beside(Word w) => rows.Any(r => Math.Abs(w.MiddleY - r.MiddleY) < line * 0.9f);
            var tiers = words.Where(w => w.Box.Left > longest && w.Box.Left < centre + 36 * line && RightLabel().IsMatch(w.Text) && Beside(w)).ToList();
            if (tiers.Count > 0) return tiers.Min(w => w.Box.Left) - line * 0.4f;
            // "Prefix" and "Suffix" are as far from the left edge as the tier labels are from the right one.
            var sides = words.Where(w => w.Box.Right < centre && w.Box.Left > centre - 36 * line && w.MiddleY > anchor.Box.Bottom && w.MiddleY < bottom
                && SideLabel().IsMatch(w.Text)).ToList();
            if (sides.Count > 0) return Math.Max(longest + line * 2.4f, 2 * centre - sides.Max(w => w.Box.Left) - line * 1.4f);
            return longest + line * 2.9f;
        }

        /// The game writes "Unique" where other items have "Prefix".
        private bool IsUnique() => words.Any(w => w.Box.Right < centre && w.Box.Left > centre - 36 * line
            && w.MiddleY > anchor.Box.Bottom && w.MiddleY < bottom && UniqueLabel().IsMatch(w.Text));

        /// Runes, enchants and implicits: everything above the game's "Prefix" label, or beside "Implicit".
        private bool IsAboveRolls(Row row) => words.Any(w => w.Box.Right < centre && w.Box.Left > centre - 36 * line
            && w.MiddleY > anchor.Box.Bottom && w.MiddleY < bottom
            && (w.Text.Equals("PREFIX", StringComparison.OrdinalIgnoreCase) ? row.MiddleY < w.MiddleY - line * 0.6f
                : w.Text.Equals("IMPLICIT", StringComparison.OrdinalIgnoreCase) && Math.Abs(w.MiddleY - row.MiddleY) < line * 0.6f));

        /// The tier the game shows for this line, when every read of it agrees.
        private int? TierAt(Row row)
        {
            var seen = words.Where(w => w.Box.Left > row.Box.Right && w.Box.Left < centre + 36 * line && TierLabel().IsMatch(w.Text)
                && Math.Abs(w.MiddleY - row.MiddleY) < line * 0.6f).Select(w => LineText.FixDigits(w.Text[1..])).Distinct().ToList();
            return seen.Count == 1 && int.TryParse(seen[0], out int tier) ? tier : null;
        }
    }

    private static Color Rarity(double chance) =>
        chance < 0.02 ? Color.FromArgb(255, 179, 71) : chance < 0.03 ? Color.FromArgb(240, 217, 138) : Color.FromArgb(169, 169, 169);
}
