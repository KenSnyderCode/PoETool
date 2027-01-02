using System.Diagnostics;
using System.Drawing.Imaging;
using System.Net;
using System.Text;

namespace PoETool;

/// Tries the price check without the game and without the trade site.
static class PriceTest
{
    /// Null when the arguments ask for something else.
    public static int? Run(string[] args, string home, string font)
    {
        TradeData Data() => TradeData.Load(Path.Combine(home, "data", "trade.json"));
        switch (args)
        {
            // PoETool --trade folder out.json: what would be searched for, for every copied item text in the folder.
            case ["--trade", var texts, var searches]:
                File.WriteAllText(searches, Searches(Data(), texts));
                return 0;

            // PoETool --sums folder out.txt: the totals of PoETool's own that each copied text gets, and what they ask the trade site for.
            case ["--sums", var copied, var totals]:
                File.WriteAllLines(totals, SumTest(Data(), copied));
                return 0;

            // PoETool --spot folder out.txt: finds the item of every copied text (*.item) in the picture of the same name.
            case ["--spot", var folder, var report]:
                var data = Data();
                using (var lines = new StreamWriter(report))
                    foreach (var path in Directory.GetFiles(folder, "*.item").Order())
                    {
                        lines.WriteLine("== " + Path.GetFileName(path));
                        using var picture = Load(Path.ChangeExtension(path, ".png"));
                        var clock = Stopwatch.StartNew();
                        if (TooltipSpot.Find(picture, TradeItem.Parse(File.ReadAllText(path), data), new(picture.Width / 2, picture.Height / 2), lines.WriteLine) is null) lines.WriteLine("NO TOOLTIP");
                        lines.WriteLine($"{clock.ElapsedMilliseconds} ms");
                    }
                return 0;

            // PoETool --panel item.item answers folder steps...: the price check over the picture of the same name, after each step.
            // Answers is a folder with search.json and fetch.json in place of the trade site. Steps: search, tab, open,
            // click:x,y  wheel:x,y,n  point:x,y  type:150| (in the panel, at 1440 pixels), drag:x,y (by so much).
            case ["--panel", var item, var answers, var results, .. var steps]:
                // The view expects to run on the interface thread, one thing at a time.
                Panel(Data(), item, answers, Directory.CreateDirectory(results).FullName, steps, font).GetAwaiter().GetResult();
                return 0;

            // PoETool --price item.item answers folder: the limits for what sellers ask, clicked and typed, with pictures.
            case ["--price", var priced, var replies, var target]:
                File.WriteAllLines(Path.Combine(Directory.CreateDirectory(target).FullName, "price.txt"), BuyoutTest(Data(), priced, replies, target, font).GetAwaiter().GetResult());
                return 0;

            // PoETool --market answer.json shots folder: the currency prices and their button, on pictures of the game.
            case ["--market", var saved, var shots, var into]:
                File.WriteAllLines(Path.Combine(Directory.CreateDirectory(into).FullName, "market.txt"), MarketTest(Data(), saved, shots, into, font).GetAwaiter().GetResult());
                return 0;

            // PoETool --sounds sound.wav folder: own sounds for drops, in filters written to that folder instead of the game's.
            case ["--sounds", var wave, var place]:
                Application.EnableVisualStyles();
                File.WriteAllLines(Path.Combine(Directory.CreateDirectory(place).FullName, "sounds.txt"), SoundTest(wave, place, font));
                return 0;

            // PoETool --live item.item answers out.txt: the real window, off the screen; takes the keyboard for a second.
            case ["--live", var item, var answers, var report]:
                Application.EnableVisualStyles();
                File.WriteAllLines(report, Live(Data(), item, answers, font));
                return 0;

            // PoETool --hide out.txt: whether a window like ours can be left out of pictures of the screen. 8 pixels in a corner, for a moment.
            case ["--hide", var seen]:
                using (var small = new StashWindow())
                using (var red = new Bitmap(8, 8, PixelFormat.Format32bppPArgb))
                {
                    using (var g = Graphics.FromImage(red)) g.Clear(Color.FromArgb(255, 201, 7, 99));
                    Native.SetLayeredPicture(small.Handle, red, Point.Empty);
                    Native.ShowWindow(small.Handle, Native.SW_SHOWNOACTIVATE);
                    var found = new List<string>();
                    void Take(string when)
                    {
                        for (var c = Stopwatch.StartNew(); c.ElapsedMilliseconds < 60; Thread.Sleep(5)) Application.DoEvents();
                        using var picture = new Bitmap(1, 1);
                        using (var g = Graphics.FromImage(picture)) g.CopyFromScreen(4, 4, 0, 0, new Size(1, 1));
                        found.Add($"{when}: {picture.GetPixel(0, 0)}");
                    }
                    Take("shown");
                    found.Add("hide " + Native.HideFromPictures(small.Handle, true));
                    Take("hidden from pictures");
                    Native.HideFromPictures(small.Handle, false);
                    Take("again");
                    File.WriteAllLines(seen, found);
                }
                return 0;

            // PoETool --travel folder out.txt: the click to a hideout, and searches with the login, on pages of our own; nothing goes to the internet.
            case ["--travel", var kept, var travels]:
                Application.EnableVisualStyles();
                var said = new List<string>();
                var all = Travels(Data(), Path.GetFullPath(kept), said);
                while (!all.IsCompleted) { Application.DoEvents(); Thread.Sleep(5); }
                if (all.Exception is { } wrong) said.Add("WRONG  " + wrong);
                File.WriteAllLines(travels, said);
                return 0;

            // PoETool --stash folder out: whether the stash is open in each picture, with the buttons drawn on the first three
            // that have it, and whether the searches find what they should. Out is a folder.
            case ["--stash", var shots, var output]:
                Directory.CreateDirectory(output);
                File.WriteAllLines(Path.Combine(output, "stash.txt"), Stash(shots, output, font));
                return 0;

            // PoETool --ritual folder out: the prices drawn on the ritual in each picture, and what happens under a tooltip. Out is a folder.
            case ["--ritual", var rituals, var drawn]:
                Directory.CreateDirectory(drawn);
                File.WriteAllLines(Path.Combine(drawn, "ritual.txt"), Ritual(Data(), home, rituals, drawn, font));
                return 0;

            // PoETool --runes folder out: the prices drawn beside the rewards for runeshapes in each picture. Out is a folder.
            case ["--runes", var books, var priced]:
                Directory.CreateDirectory(priced);
                File.WriteAllLines(Path.Combine(priced, "runes.txt"), Runes(Data(), books, priced, font));
                return 0;

            // PoETool --timeless folder out: what timeless jewels do, against the tables Path of Building comes with (its zips unpacked, as
            // ht.bin and uh.bin) and against what was seen in the game, and pictures of the window. The folder also has jewel.item,
            // screen.png, and search.json and fetch.json in place of the trade site. Out is a folder.
            case ["--timeless", var tables, var jewels]:
                File.WriteAllLines(Path.Combine(Directory.CreateDirectory(jewels).FullName, "timeless.txt"), TimelessTest(Data(), home, tables, jewels, font).GetAwaiter().GetResult());
                return 0;

            // PoETool --hotkey out.txt: what a game that reads the keys themselves sees of a hotkey that is held. With F23, which nobody has.
            case ["--hotkey", var held]:
                File.WriteAllLines(held, HotkeyTest.Run());
                return 0;

            // PoETool --limits out.txt: whether it keeps to the limits of the trade site.
            case ["--limits", var limits]:
                File.WriteAllLines(limits, Limits());
                return 0;
        }
        return null;
    }

    private static List<string> Stash(string shots, string output, string font)
    {
        var lines = new List<string>();
        void Check(string what, bool good) => lines.Add((good ? "ok     " : "WRONG  ") + what);
        // Every number against every limit.
        var wrong = new List<string>();
        for (int least = 1; least <= 999; least++)
        {
            var pattern = new System.Text.RegularExpressions.Regex(@"^x: \+" + StashSearch.AtLeast(least));
            for (int n = 0; n <= 1200; n++) if (pattern.IsMatch($"x: +{n}% (augmented)") != n >= least) wrong.Add($"{n} for {least}");
        }
        Check($"numbers {string.Join(", ", wrong.Take(5))}", wrong.Count == 0);
        var terms = StashSearch.Terms();
        int longest = 0;
        foreach (var t in terms) t.On = StashSearch.IsOnBar(t);
        for (int least = 1; least <= 199; least++) for (int many = 1; many <= 8; many++) { foreach (var t in terms) t.Set(t.Id == "mods" ? many : least); longest = Math.Max(longest, StashSearch.Text(terms).Length); }
        Check($"longest search of the buttons {longest} of {StashSearch.Longest}", longest <= StashSearch.Longest);
        // The button for corrupted, and what can't be on together with "Not corrupted" in the list.
        var around = StashSearch.Terms();
        using (var buttons = new StashBarView(around, new(2560, 1440), font))
        {
            buttons.SearchWanted += (because, _) => { if (because is { On: true }) StashSearch.MakeRoom(around, because); };
            foreach (var expected in new[] { "\"corrupted\"", "", "\"corrupted\"" })
            {
                buttons.Draw(0, out _).Dispose();
                buttons.Click(new(760, 40));
                Check($"corrupted button: {StashSearch.Text(around)}", StashSearch.Text(around) == expected);
            }
            StashTerm Of(string id) => around.First(t => t.Id == id);
            Of("clean").On = true;
            StashSearch.MakeRoom(around, Of("clean"));
            Check("not corrupted turns off corrupted", Of("clean").On && !Of("corrupted").On);
            buttons.Draw(0, out _).Dispose();
            buttons.Click(new(760, 40));
            Check("the button turns off not corrupted", Of("corrupted").On && !Of("clean").On);
            (Of("corrupted").On, Of("clean").On) = (false, true);
            Of("mods").Set(8);
            Of("mods").On = true;
            StashSearch.MakeRoom(around, Of("clean"));
            Check("not corrupted turns off more than 6 modifiers", Of("clean").On && !Of("mods").On);
            Of("mods").On = true;
            StashSearch.MakeRoom(around, Of("mods"));
            Check("more than 6 modifiers turns off not corrupted", !Of("clean").On && Of("mods").On);
        }
        // An item with each, on the limit and one short of it.
        void Finds(string id, int least, string item, bool expected)
        {
            var some = StashSearch.Terms();
            var one = some.First(t => t.Id == id);
            one.On = true;
            one.Set(least);
            Check($"{(expected ? "finds" : "skips")} {StashSearch.Text(some)} in {item.ReplaceLineEndings(" / ")}", (!one.HasNumber || one.Least == least) && StashSearch.Matches(StashSearch.Text(some), item) == expected);
        }
        foreach (var (id, has, item) in new[]
        {
            ("rarity", 25, "Item Rarity: +25% (augmented)\nMonster Rarity: +99% (augmented)"), ("pack", 17, "Pack Size: +17% (augmented)"), ("monsters", 48, "Item Rarity: +99% (augmented)\nMonster Rarity: +48% (augmented)"),
            ("effect", 13, "Monster Effectiveness: +13% (augmented)"), ("mods", 5, "Revives Available: 1 (augmented)"), ("tier", 14, "Waystone (Tier 14)"),
            ("speed", 30, "30% increased Movement Speed"), ("life", 105, "+105 to maximum Life"), ("shield", 48, "+48 to maximum Energy Shield"), ("mana", 9, "+9 to maximum Mana"), ("spirit", 50, "+50 to Spirit"),
            ("elemental", 41, "+41% to Fire Resistance"), ("elemental", 12, "+12% to Cold and Lightning Resistances"), ("all", 16, "+16% to all Elemental Resistances"), ("chaos", 23, "+23% to Chaos Resistance"),
            ("chaos", 10, "+10% to Fire and Chaos Resistances"), ("found", 18, "18% increased Rarity of Items found"), ("levels", 3, "+3 to Level of all Minion Skills"), ("attack", 8, "8% increased Attack Speed"),
            ("cast", 20, "20% increased Cast Speed"), ("spell", 119, "119% increased Spell Damage"), ("critical", 34, "34% increased Critical Hit Chance"),
            ("level", 82, "Item Level: 82"), ("level", 82, "Body Armour: Item Level 82"), ("quality", 20, "Quality: +20% (augmented)"),
        }) { Finds(id, has, item, true); Finds(id, has + 1, item, false); }
        foreach (int many in new[] { 7, 8 }) { Finds("mods", many, "Revives Available: 0\nCorrupted", true); Finds("mods", many, "Revives Available: 0", false); Finds("mods", many, "Revives Available: 1\nCorrupted", false); }
        foreach (var (id, item, skipped) in new[] { ("rare", "Rarity: Rare", "Rarity: Unique"), ("unique", "Rarity: Unique", "Rarity: Rare"), ("corrupted", "Rarity: Rare\nCorrupted", "Rarity: Rare"), ("clean", "Rarity: Rare", "Rarity: Rare\nCorrupted"), ("unknown", "Unidentified", "Rarity: Rare") })
            { Finds(id, 0, item, true); Finds(id, 0, skipped, false); }

        var clock = Stopwatch.StartNew();
        for (int i = 0; i < 50; i++) StashSpot.Look(new Rectangle(0, 0, 2560, 1440));
        double took = clock.Elapsed.TotalMilliseconds / 50, busy = Process.GetCurrentProcess().TotalProcessorTime.TotalMilliseconds;
        for (int i = 0; i < 50; i++) StashSpot.Look(new Rectangle(0, 0, 2560, 1440));
        lines.Add($"a look at the screen takes {took:0.0} ms, {(Process.GetCurrentProcess().TotalProcessorTime.TotalMilliseconds - busy) / 50:0.0} ms of it work");
        int drawn = 0;
        foreach (var path in Directory.GetFiles(shots, "*.png").Order())
        {
            using var picture = Load(path);
            var (spot, score, tiers) = StashSpot.Look(picture);
            lines.Add($"{Path.GetFileName(path)} {score:0.00} {(spot.Open ? spot.Place.ToString().ToLowerInvariant() : "-")}{(spot.IsMaps ? " maps" : "")}{(spot.Covered ? " covered" : "")}{(spot.HasText ? " text" : "")}, {tiers} tiers");
            if (!spot.Open || !spot.IsMaps && drawn >= 3) continue;
            drawn++;
            var shown = StashSearch.Terms();
            foreach (var t in shown) t.On = t.Id is "rarity" or "mods" or "life" or "corrupted";
            if (drawn > 1) shown.First(t => t.Id == "mods").Set(8);
            float scale = TooltipSpot.Scale(picture.Height);
            foreach (StashPanel view in spot.IsMaps ? new StashPanel[] { new StashBarView(shown, picture.Size, font), new StashListView(shown, picture.Size, font, false) } : [new StashListView(shown, picture.Size, font, spot.Place == StashPlace.Shop)])
                using (view)
                {
                    view.Draw(0, out _).Dispose();
                    if (view is StashListView && drawn == 2) { view.Click(new((int)(286 * scale), (int)(63 * scale))); if (!view.IsTyping) lines.Add("WRONG  typing"); }
                    if (view is StashListView && drawn == 3) view.Move(new((int)(120 * scale), (int)(123 * scale)));
                    using var bar = view.Draw(0, out var corner);
                    using var g = Graphics.FromImage(picture);
                    g.DrawImage(bar, new Rectangle(corner, bar.Size));
                }
            picture.Save(Path.Combine(output, $"bar{drawn}.png"));
        }
        return lines;
    }

    private static List<string> Ritual(TradeData data, string home, string shots, string output, string font)
    {
        var lines = new List<string>();
        var clock = Stopwatch.StartNew();
        var pictures = new RitualPictures(Path.Combine(home, "data", "pictures.bin"));
        lines.Add($"{pictures.Count} pictures in {clock.ElapsedMilliseconds} ms");
        var logos = new CurrencyPictures(data.Currencies, Path.Combine(Installation.Home, "currency"));
        logos.Load(Rates.Names).GetAwaiter().GetResult();
        var prices = FilterUpdater.NewestPrices();
        void Check(string what, bool good) => lines.Add((good ? "ok     " : "WRONG  ") + what);
        foreach (var path in Directory.GetFiles(shots, "*.png").Order())
        {
            using var picture = Load(path);
            var whole = new Rectangle(Point.Empty, picture.Size);
            var spot = RitualSpot.Find(picture.Size, part => picture.Clone(Rectangle.Intersect(part, whole), PixelFormat.Format32bppPArgb));
            lines.Add($"{Path.GetFileName(path)} {(spot is { } s ? $"ritual {s.Score:0.00} at {s.Corner.X:0},{s.Corner.Y:0}" : "-")}");
            if (spot is not { } found) continue;
            float scale = TooltipSpot.Scale(picture.Height);
            var around = Rectangle.Intersect(RitualSpot.Around(found.Corner, scale), whole);
            var board = new RitualBoard(pictures);
            bool Look(Bitmap screen)
            {
                using var grid = screen.Clone(around, PixelFormat.Format32bppPArgb);
                return board.Look(RitualSpot.Pixels(grid), grid.Width, found.Corner.X - around.X, found.Corner.Y - around.Y, scale);
            }
            var tags = new RitualTagsView(picture.Size, logos, font, prices) { From = RitualStops.Exalted(RitualStops.Usual, prices.Divine) };
            using var slider = new PriceSliderView(picture.Size, logos, font, new(found.Corner.X / scale + RitualSpot.Across * RitualSpot.Cell / 2, 1212), RitualStops.Usual);
            // As on the screen, with the prices over the game.
            Bitmap Shown(Bitmap game)
            {
                var screen = (Bitmap)game.Clone();
                using var g = Graphics.FromImage(screen);
                tags.Items = [.. board.Shown];
                using var prices = tags.Draw(0, out _);
                g.DrawImage(prices, new Rectangle(Point.Round(found.Corner), prices.Size));
                slider.Note = tags.AnyToCheck ? "Could be a cheaper one: hover it" : null;
                using var bar = slider.Draw(0, out var corner);
                g.DrawImage(bar, new Rectangle(corner, bar.Size));
                return screen;
            }
            string Now() => string.Join(", ", board.Shown.Select(i => i.Names[0]).Order());
            Look(picture);
            clock.Restart();
            Look(picture);
            long took = clock.ElapsedMilliseconds;
            foreach (var item in board.Shown.OrderBy(i => i.Cells.Y).ThenBy(i => i.Cells.X))
                lines.Add($"    {item.Cells.X},{item.Cells.Y} {item.Cells.Width}x{item.Cells.Height} {item.Likeness:0.00} {string.Join(" / ", item.Names.Take(3))}: {(tags.PriceOf(item) is { } p ? $"{p.Least} to {p.Most} ex" : "no price")}");
            var all = Now();
            using (var shown = Shown(picture))
            {
                shown.Save(Path.Combine(output, Path.GetFileName(path)));
                clock.Restart();
                bool changed = false;
                for (int i = 0; i < 10; i++) changed |= Look(shown);
                lines.Add($"    all of them known in {took} ms, a look after that takes {clock.ElapsedMilliseconds / 10.0:0.0} ms");
                Check("stays the same with the prices on the screen", !changed && Now() == all);
            }
            // The game's tooltip over the upper half; our prices still on the first of the looks.
            using var covered = (Bitmap)picture.Clone();
            using (var g = Graphics.FromImage(covered))
            using (var dark = new SolidBrush(Color.FromArgb(235, 8, 8, 10)))
                g.FillRectangle(dark, found.Corner.X + 20 * scale, 0, 700 * scale, found.Corner.Y + 4.4f * RitualSpot.Cell * scale);
            int hidden = board.Shown.Count(i => i.Cells.Y < 5), lower = board.Shown.Count(i => i.Cells.Y > 4), before = board.Shown.Count();
            using (var first = Shown(covered)) Look(first);
            for (int i = 0; i < 3; i++) using (var next = Shown(covered)) Look(next);
            Check($"hides {hidden} of {before} under a tooltip, still shown: {Now()}", board.Shown.All(i => i.Cells.Y >= 4 || i.Cells.X > 9) && board.Shown.Count(i => i.Cells.Y > 4) == lower);
            for (int i = 0; i < 3; i++) using (var next = Shown(picture)) Look(next);
            Check($"has all of them again after it{string.Concat(all.Split(", ").Except(Now().Split(", ")).Select(n => ", without " + n))}{string.Concat(Now().Split(", ").Except(all.Split(", ")).Select(n => ", and " + n))}", Now() == all);
            // One item leaves: it was bought or deferred.
            var deferred = new DeferredList(null);
            deferred.Update(board.All, prices.League);
            if (board.All.FirstOrDefault(i => i.IsDeferred) is { } marked && marked.Cells.Width == 1)
            {
                Check($"knows what was deferred: {string.Join(", ", deferred.Of(prices.League).Select(d => d.Names[0]))}", deferred.Of(prices.League).Count == board.All.Count(i => i.IsDeferred));
                Rectangle CellAt(int x, int y) => Rectangle.Round(new RectangleF(found.Corner.X + x * RitualSpot.Cell * scale, found.Corner.Y + y * RitualSpot.Cell * scale, RitualSpot.Cell * scale, RitualSpot.Cell * scale));
                using var without = (Bitmap)picture.Clone();
                using (var g = Graphics.FromImage(without)) g.DrawImage(picture, CellAt(marked.Cells.X, marked.Cells.Y), CellAt(11, 5), GraphicsUnit.Pixel);
                int times = 0;
                for (int i = 0; i < 9; i++)
                    using (var next = Shown(without))
                    {
                        Look(next);
                        deferred.Update(board.All, prices.League);
                        if (board.Left is { } left) { times++; deferred.Left(left, prices.League); }
                    }
                var asked = deferred.Of(prices.League).Where(d => d.Asked is not null).ToList();
                Check($"asks about it once when it leaves: {string.Join(", ", asked.Select(d => d.Names[0]))}", times == 1 && asked.Count == 1 && asked[0].Names[0] == marked.Names[0]);
                // It gets the sign while its price is on it: the same item without the sign first.
                using var plain = (Bitmap)picture.Clone();
                using (var g = Graphics.FromImage(plain))
                {
                    var cell = CellAt(marked.Cells.X, marked.Cells.Y);
                    using var empty = picture.Clone(CellAt(11, 5), PixelFormat.Format32bppPArgb);
                    using var item = picture.Clone(cell, PixelFormat.Format32bppPArgb);
                    using var night = new SolidBrush(Color.FromArgb(4, 4, 30));
                    g.FillRectangle(night, cell);
                    float edge = 8 * scale, sign = 27 * scale;
                    var inside = new RectangleF(edge, edge, cell.Width - 2 * edge, cell.Height - 2 * edge);
                    g.DrawImage(item, new RectangleF(cell.X + edge, cell.Y + edge, inside.Width, inside.Height), inside, GraphicsUnit.Pixel);
                    g.FillRectangle(night, cell.Right - sign, cell.Bottom - sign, sign, sign);
                }
                board = new(pictures);
                for (int i = 0; i < 4; i++) using (var next = Shown(plain)) Look(next);
                bool before1 = board.All.Any(i => i.Cells == marked.Cells && !i.IsDeferred);
                for (int i = 0; i < 6; i++) using (var next = Shown(picture)) Look(next);
                Check("sees that it gets deferred", before1 && board.All.Any(i => i.Cells == marked.Cells && i.IsDeferred) && Now() == all);
                deferred.Update(board.All, prices.League);
                // The list, with more in it.
                foreach (var name in new[] { "Omen of Whittling", "Omen of Sinistral Annulment", "Omen of Chaotic Effectiveness", "Omen of Bartering" }) deferred.Update([.. board.All, new([name], false, new(20, 0, 1, 1), 1, true)], prices.League);
                deferred.Left(new(["Omen of the Hunt", "Omen of Reinforcements"], false, new(9, 9, 1, 1), 1), prices.League);
                using var view = new DeferredView(picture.Size, logos, font, prices, deferred, found.Corner);
                using var panel = view.Draw(0, out var at);
                using var whole1 = Shown(picture);
                using (var g = Graphics.FromImage(whole1)) g.DrawImage(panel, new Rectangle(at, panel.Size));
                whole1.Save(Path.Combine(output, Path.GetFileNameWithoutExtension(path) + "_deferred.png"));
                int rows = deferred.Of(prices.League).Count(d => d.Asked is null);
                void ClickRow(double row) => view.Click(new((int)(100 * scale), (int)((42 + 27 * row) * scale)));
                ClickRow(rows + 34.0 / 27 + 0.5);
                Check("a click keeps the one it asks about", deferred.Of(prices.League).Count(d => d.Asked is null) == rows + 1);
                view.Draw(0, out _).Dispose();
                ClickRow(0.5);
                Check("a click takes one off", deferred.Of(prices.League).Count == rows);
            }
            // Other items, as after a reroll: the same ones two cells further, when there is room for that.
            if (board.Shown.Any(i => i.Cells.Right > 2)) { tags.Dispose(); continue; }
            using var rerolled = (Bitmap)picture.Clone();
            using (var g = Graphics.FromImage(rerolled))
            {
                float two = 2 * RitualSpot.Cell * scale, high = RitualSpot.Down * RitualSpot.Cell * scale;
                var old = Rectangle.Round(new RectangleF(found.Corner.X, found.Corner.Y, two, high));
                g.DrawImage(picture, old with { X = (int)MathF.Round(old.X + two) }, old, GraphicsUnit.Pixel);
                g.DrawImage(picture, old, old with { X = (int)MathF.Round(old.X + 3 * two) }, GraphicsUnit.Pixel);
            }
            bool alone = false;
            for (int i = 0; i < 9; i++) using (var next = Shown(rerolled)) { Look(next); alone |= board.Left is not null; }
            Check("finds them two cells further after a reroll", !alone && Now() == all && board.Shown.All(i => i.Cells.X >= 2));
            tags.Dispose();
        }
        return lines;
    }

    private static List<string> Runes(TradeData data, string shots, string output, string font)
    {
        var lines = new List<string>();
        var logos = new CurrencyPictures(data.Currencies, Path.Combine(Installation.Home, "currency"));
        logos.Load(Rates.Names).GetAwaiter().GetResult();
        var prices = FilterUpdater.NewestPrices();
        void Check(string what, bool good) => lines.Add((good ? "ok     " : "WRONG  ") + what);
        foreach (var path in Directory.GetFiles(shots, "*.png").Order())
        {
            using var picture = Load(path);
            var spot = RuneSpot.Find(picture.Size, part => picture.Clone(part, PixelFormat.Format32bppPArgb));
            lines.Add($"{Path.GetFileName(path)} {(spot is { } s ? $"runeshapes {s.Score:0.00} at {s.Corner.X:0},{s.Corner.Y:0}" : "-")}");
            if (spot is not { } found) continue;
            float scale = TooltipSpot.Scale(picture.Height);
            var board = new RuneBoard();
            bool Look(Bitmap screen)
            {
                using var page = screen.Clone(RuneSpot.PageIn(found.Corner, scale), PixelFormat.Format32bppPArgb);
                return board.Look(page, scale, () => prices);
            }
            string Now() => string.Join(", ", board.Rewards.Select(r => $"{r.Count}x {r.Name}"));
            for (int i = 0; i < 3; i++) Look(picture);
            var clock = Stopwatch.StartNew();
            Look(picture);
            lines.Add($"    read in {clock.ElapsedMilliseconds} ms");
            lines.AddRange(board.Rewards.Select(r => $"    {r.Middle:0} ({r.Top:0} to {r.Bottom:0}) {r.Count}x {r.Name}: {(r.Each is null ? "no price" : $"{r.Whole:0.##}{(r.Varies ? "+" : "")} ex")}"));
            var all = Now();
            // With a frame around every one, the worst for reading it again.
            foreach (int stop in new[] { 1, RitualStops.Usual })
            {
                using var screen = (Bitmap)picture.Clone();
                using var tags = new RuneTagsView(picture.Size, logos, font, prices) { Paper = board.Paper, Rewards = board.Rewards, From = stop == 1 ? 0 : RitualStops.Exalted(stop, prices.Divine) };
                using var slider = new PriceSliderView(picture.Size, logos, font, new(found.Corner.X / scale + RuneSpot.SliderTop.X, found.Corner.Y / scale + RuneSpot.SliderTop.Y), stop);
                using (var g = Graphics.FromImage(screen))
                {
                    using var shown = tags.DrawAt(99);
                    g.DrawImage(shown, new Rectangle(Point.Round(found.Corner), shown.Size));
                    using var bar = slider.Draw(0, out var corner);
                    g.DrawImage(bar, new Rectangle(corner, bar.Size));
                }
                bool other = Look(screen);
                for (int i = 0; i < 5; i++) other |= Look(screen);
                Check("stays the same with our prices on it", !other && Now() == all);
                clock.Restart();
                for (int i = 0; i < 10; i++) Look(screen);
                lines.Add($"    a look after that takes {clock.ElapsedMilliseconds / 10.0:0.0} ms");
                screen.Save(Path.Combine(output, Path.GetFileName(path)));
            }
            // Scrolled by one line, with the prices of before on the first look.
            using var scrolled = (Bitmap)picture.Clone();
            var area = RuneSpot.PageIn(found.Corner, scale);
            int line = (int)MathF.Round(63 * scale);
            using (var g = Graphics.FromImage(scrolled)) g.DrawImage(picture, area with { Height = area.Height - line }, new Rectangle(area.X, area.Y + line, area.Width, area.Height - line), GraphicsUnit.Pixel);
            Bitmap With(Bitmap game)
            {
                var screen = (Bitmap)game.Clone();
                using var tags = new RuneTagsView(picture.Size, logos, font, prices) { Paper = board.Paper, Rewards = board.Rewards };
                using var shown = tags.DrawAt(99);
                using var g = Graphics.FromImage(screen);
                g.DrawImage(shown, new Rectangle(Point.Round(found.Corner), shown.Size));
                return screen;
            }
            // A line lights up under the mouse.
            using (var lit = (Bitmap)picture.Clone())
            {
                var first = board.Rewards[0];
                using (var g = Graphics.FromImage(lit))
                using (var light = new SolidBrush(Color.FromArgb(60, 255, 250, 230)))
                    g.FillRectangle(light, found.Corner.X + RuneSpot.LineLeft * scale, found.Corner.Y + first.Top * scale, (RuneSpot.LineRight - RuneSpot.LineLeft) * scale, (first.Bottom - first.Top) * scale);
                bool other = false;
                for (int i = 0; i < 6; i++) using (var screen = With(lit)) other |= Look(screen);
                for (int i = 0; i < 6; i++) using (var screen = With(picture)) other |= Look(screen);
                Check("stays when a line lights up", !other && Now() == all);
            }
            // While they appear, once every tenth of a second.
            using (var tags = new RuneTagsView(picture.Size, logos, font, prices) { Paper = board.Paper, Rewards = board.Rewards, From = 1 })
            {
                bool other = false;
                clock.Restart();
                for (int i = 0; i < 10; i++) tags.DrawAt(0.4).Dispose();
                lines.Add($"    a picture while they appear takes {clock.ElapsedMilliseconds / 10.0:0.0} ms");
                for (double at = 0; at < 1.5; at += 0.1)
                {
                    using var screen = (Bitmap)picture.Clone();
                    using (var shown = tags.DrawAt(at)) using (var g = Graphics.FromImage(screen)) g.DrawImage(shown, new Rectangle(Point.Round(found.Corner), shown.Size));
                    other |= Look(screen);
                    using var part = screen.Clone(Rectangle.Intersect(RuneSpot.PageIn(found.Corner, scale), new(Point.Empty, screen.Size)), PixelFormat.Format32bppPArgb);
                    part.Save(Path.Combine(output, $"{Path.GetFileNameWithoutExtension(path)}_{at * 10:00}.png"));
                }
                Check("stays while they appear", !other && Now() == all);
            }
            using (var screen = With(scrolled)) Check("goes away at once when scrolled", Look(screen) && board.Rewards.Count == 0);
            for (int i = 0; i < 8; i++) using (var screen = With(scrolled)) Look(screen);
            string moved = Now(), expected = string.Join(", ", all.Split(", ").Skip(1));
            Check($"scrolled: {moved}", moved.StartsWith(expected));
            for (int i = 0; i < 8; i++) using (var screen = With(picture)) Look(screen);
            Check("and back", Now() == all);
        }
        return lines;
    }

    private static Prices Known => Prices.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "data", "prices.json"))) with { League = "Test League" };

    private static Bitmap Load(string path)
    {
        using var file = new Bitmap(path);
        var picture = new Bitmap(file.Width, file.Height, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(picture);
        g.DrawImage(file, new Rectangle(0, 0, file.Width, file.Height));
        return picture;
    }

    private static List<string> SoundTest(string wave, string folder, string font)
    {
        var log = new List<string>();
        void Check(string what, bool right) => log.Add((right ? "ok    " : "WRONG ") + what);
        FilterUpdater.GameFolder = folder;
        var settings = new Settings();
        var filter = new FilterUpdater(settings);
        string[] Filters() => [.. Enumerable.Range(0, FilterUpdater.Levels.Length).Select(l => FilterUpdater.Read(l)!)];
        filter.TurnOn();
        Check("filters without sounds: " + filter.Status, !filter.Failed);
        var plain = Filters();
        // On another thread, as the one with the windows waits here.
        var own = Task.Run(() => Sounds.Add(wave)).GetAwaiter().GetResult();
        Check($"{Path.GetFileName(wave)} became {own}, {new FileInfo(Sounds.PathOf(own)).Length} bytes", Sounds.IsFile(own));
        Check("the same one again is not a second file", Task.Run(() => Sounds.Add(Sounds.PathOf(own))).GetAwaiter().GetResult() is var again && Sounds.IsFile(again));
        var broken = Path.Combine(folder, "broken.wav");
        File.WriteAllText(broken, "this is no sound");
        try { Task.Run(() => Sounds.Add(broken)).GetAwaiter().GetResult(); Check("a broken file is refused", false); }
        catch (InvalidDataException e) { Check("a broken file is refused: " + e.Message, true); }

        filter.SetSound("currency b", own);
        Check("filters with a sound: " + filter.Status, !filter.Failed);
        Check("the sound is beside the filters", File.Exists(Path.Combine(folder, own)));
        string mine = $"\tCustomAlertSound \"{own}\" 300";
        static string[] Lines(string text) => text.Replace("\r", "").Split('\n');
        // What stands in the place of the lines that changed, and the block each is in.
        List<(string Block, string Was, string Now)> Changed(int level)
        {
            var (before, after) = (Lines(plain[level]), Lines(FilterUpdater.Read(level)!));
            if (before.Length != after.Length) return [("", "", "")];
            return [.. before.Zip(after).Select((l, i) => (l, i)).Where(l => l.l.First != l.l.Second).Select(l => (string.Join("\n", before[Array.FindLastIndex(before, l.i, b => b.StartsWith("Show"))..Math.Min(before.Length, l.i + 2)]), l.l.First, l.l.Second))];
        }
        for (int l = 0; l < plain.Length; l++)
        {
            var name = FilterUpdater.Levels[l].Name;
            var changed = Changed(l);
            Check($"{name}: {changed.Count} blocks sound new, all black on red with a yellow beam", changed.Count > 0 && changed.All(c => c.Was.StartsWith("\tPlayAlertSound ") && c.Now == mine && c.Block.Contains("\tSetBackgroundColor 245 105 90 255") && c.Block.EndsWith("\tPlayEffect Yellow")));
            Check($"{name}: and no such look is left out", Lines(FilterUpdater.Read(l)!).Zip(Lines(FilterUpdater.Read(l)!).Skip(1)).Zip(Lines(FilterUpdater.Read(l)!).Skip(2)).All(x => !(x.First.First == "\tSetBackgroundColor 245 105 90 255" && x.Second == "\tPlayEffect Yellow" && x.First.Second != mine)));
            var samples = LootFilter.Samples(plain[l]);
            log.Add($"      {name}: {string.Join(", ", samples.Select(s => $"{s.Key} {s.Value.Items.Count}"))}; Chaos is {samples.First(s => s.Value.Items.Contains("Chaos Orb")).Key}, Greater Chaos {samples.First(s => s.Value.Items.Contains("Greater Chaos Orb")).Key}");
        }
        filter.LoudJackpots = true;
        for (int l = 0; l < plain.Length; l++)
        {
            // Its block, without the head, the names and the rarity, is that of a Divine Orb.
            var blocks = FilterUpdater.Read(l)!.Replace("\r", "").Split("\n\n").Where(b => b.StartsWith("Show")).ToList();
            static string LookOf(string block) => string.Join("\n", block.Split('\n').Where(x => x.StartsWith("\tSet") || x.StartsWith("\tPlay") || x.StartsWith("\tMinimap") || x.StartsWith("\tCustom")));
            var belt = blocks.First(b => b.Contains("\"Utility Belt\"") && b.Contains("\tRarity Unique") && !b.Contains("Corrupted") && !b.Contains("Quality") && !b.Contains("Sockets"));
            var orb = blocks.First(b => b.Contains("\"Divine Orb\"") && !b.Contains("StackSize"));
            Check($"{FilterUpdater.Levels[l].Name}: Utility Belt looks and sounds like a Divine Orb", LookOf(belt) == LookOf(orb) && LookOf(belt).Contains("SetBackgroundColor 255 255 255 255") && LookOf(belt).Contains("PlayAlertSound 6 300"));
            Check($"{FilterUpdater.Levels[l].Name}: nothing else changed with that", Changed(l).Where(c => c.Now != mine).All(c => c.Block.Contains("$tier->multispecialhigh ")));
        }
        filter.SetSound(Sounds.Best, own);
        Check("and with another sound for the best, like that", Enumerable.Range(0, plain.Length).All(l => Changed(l).Any(c => c.Now == mine && c.Block.Contains("\"Heavy Belt\"") && c.Block.Contains("Rarity Unique"))));

        var updater = new Updater();
        using (var window = new SettingsWindow([(Hotkey.ForCraft(settings), App.CraftLabel), (Hotkey.ForPrices(settings), App.PriceLabel), (Hotkey.ForMarket(settings), App.MarketLabel)], Hotkey.ForJewels(settings), settings, filter, updater, new TradeBrowser(), font) { Hidden = true })
        {
            window.ShowSounds(true);
            Program.Photograph(window, Path.Combine(folder, "panel.png"));
            var panel = window.Controls.OfType<SoundsPanel>().First();
            for (int row = 0, lists = 0; row < panel.RowCount; row++)
            {
                panel.ShowDrops(row);
                if (panel.Drops is not { } list) continue;
                var names = list.Names.ToList();
                Check($"list {++lists} of what drops: {names.Count}, {list.Width}x{list.Height}, each once", names.Count > 0 && names.Distinct().Count() == names.Count && list.Height < 800);
                Program.Photograph(list, Path.Combine(folder, $"drops{lists}.png"));
            }
            panel.ShowDrops(-1);
            Check("the list closes", panel.Drops is null);

            panel.PressReset("currency b");
            Check("the arrow in a row returns only that one to default", filter.SoundOf("currency b") is null && filter.SoundOf(Sounds.Best) == own && filter.LoudJackpots);
            filter.SetSound("currency b", own);

            var (chosen, had) = (filter.Chosen, Filters().ToList());
            panel.Reset();
            Check("return to default: the filters are what they were, and nothing is chosen", filter.Chosen.IsDefault && Filters().SequenceEqual(plain));
            Program.Photograph(window, Path.Combine(folder, "default.png"));
            panel.Reset();
            Check("undo: everything is back", !chosen.IsDefault && filter.Chosen.LoudJackpots == chosen.LoudJackpots && filter.Chosen.Sounds.OrderBy(x => x.Key).SequenceEqual(chosen.Sounds.OrderBy(x => x.Key)) && Filters().SequenceEqual(had));
        }

        File.Delete(Path.Combine(folder, own));
        filter.HideUniques(false, 10);
        Check("a sound missing from the game's folder comes back", File.Exists(Path.Combine(folder, own)));
        File.Delete(Path.Combine(folder, own));
        File.Delete(Sounds.PathOf(own));
        filter.HideUniques(false, 10);
        Check("a sound that is gone is left out of the filters", !filter.Failed && Filters().All(f => !f.Contains("CustomAlertSound")));
        filter.SetSound("currency b", null);
        filter.SetSound(Sounds.Best, null);
        filter.LoudJackpots = false;
        Check("without them the filters are what they were", Filters().SequenceEqual(plain));
        return log;
    }

    /// The list of currency prices and the button beside the exchange, on pictures of the game. "x,y.bmp" is a part of a 2560x1440
    /// screen with the exchange open, "no-….png" a whole one without it. `saved` is an answer of poe.ninja, or "live" for a real one.
    private static async Task<List<string>> MarketTest(TradeData data, string saved, string shots, string folder, string font)
    {
        var log = new List<string>();
        void Check(string what, bool right) => log.Add((right ? "ok    " : "WRONG ") + what);
        Bitmap? first = null;
        foreach (var path in Directory.GetFiles(shots))
        {
            var name = Path.GetFileNameWithoutExtension(path);
            using var part = Load(path);
            if (name.StartsWith("no-"))
            {
                double none = ExchangeSpot.Score(part.Size, r => part.Clone(r, PixelFormat.Format32bppPArgb));
                Check($"{name}: not there, {none:0.00}", none < 0.5);
                continue;
            }
            var at = name.Split(',').Select(int.Parse).ToArray();
            var whole = new Bitmap(2560, 1440, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(whole)) { g.Clear(Color.FromArgb(20, 18, 16)); g.DrawImage(part, new Rectangle(at[0], at[1], part.Width, part.Height)); }
            foreach (int high in new[] { 1440, 1080, 900, 2160 })
            {
                using var other = new Bitmap(high * 16 / 9, high, PixelFormat.Format32bppPArgb);
                using (var g = Graphics.FromImage(other)) { g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic; g.DrawImage(whole, new Rectangle(0, 0, other.Width, high)); }
                double score = ExchangeSpot.Score(other.Size, r => other.Clone(r, PixelFormat.Format32bppPArgb));
                Check($"{name} at {high}: there, {score:0.00}", score > 0.88);
            }
            if (first is null) first = whole; else whole.Dispose();
        }

        bool live = saved == "live";
        var answer = live ? "" : File.ReadAllText(saved);
        int asked = 0;
        var economy = new Economy(data);
        if (live) asked = 1;
        else economy.Get = address => { asked++; return address.EndsWith("type=Currency") ? Task.FromResult(answer) : throw new HttpRequestException(); };
        var settings = new Settings();
        var logos = new CurrencyPictures(data.Currencies, Path.Combine(Installation.Home, "currency"));
        var market = new Market(data, economy, live ? FilterUpdater.NewestPrices() : Known);
        using var view = new MarketView(market, settings, first!.Size, new(StashSpot.ShopMiddle(first.Size) + ExchangeSpot.Side + 14, ExchangeSpot.WindowTop), logos, font);
        using var button = new ExchangeButton(first.Size, font, () => Hotkey.Name(Hotkey.MarketDefault));
        int number = 0;
        void Save(string name)
        {
            using var all = (Bitmap)first.Clone();
            using (var g = Graphics.FromImage(all))
                foreach (var v in new PanelView[] { view, button })
                {
                    using var picture = v.Draw(0.3, out var corner);
                    g.DrawImage(picture, new Rectangle(corner, picture.Size));
                }
            all.Save(Path.Combine(folder, $"{number++:00}-{name}.png"));
        }
        Save("before");
        await view.Search();
        await view.Pictures;
        Save("list");
        await view.Search();
        Check($"asked once while the prices are new ({asked})", asked == 1);
        Check("every usual one is known", Market.Usual.All(n => market.Names.Contains(n) && market.Icon(n) is not null && market.Price(n) is > 0));
        foreach (var unit in new[] { "exalted", "chaos", "divine" })
            log.Add("      in " + unit + ": " + string.Join(", ", Market.Usual.Select(n => market.Week(n, unit) is { } w ? $"{n} {(w[^1] - 1) * 100:0}%" : n + " ?")));
        Check("alchemy up in exalted, down in chaos", market.Week("Orb of Alchemy", "exalted")?[^1] > 1 && market.Week("Orb of Alchemy", "chaos")?[^1] < 1);
        double Last(string name, string unit) => market.Week(name, unit)![^1];
        Check("the units agree with each other", Math.Abs(Last("Vaal Orb", "chaos") * Last("Chaos Orb", "exalted") / Last("Vaal Orb", "exalted") - 1) < 1e-6 && Math.Abs(Last("Exalted Orb", "chaos") * Last("Chaos Orb", "exalted") - 1) < 1e-6);

        view.Move(new(300, 200));
        button.Draw(0, out _).Dispose();
        button.Move(new(30, 30));
        Save("hover");
        bool pressed = false;
        button.Pressed += () => pressed = true;
        button.Click(new(button.Inset.X + 150, 80));
        Check("the button works with its name showing", pressed);

        view.Click(new(300, 64));
        Check("the box takes letters", view.IsTyping);
        foreach (var c in "omen") view.Type(c);
        view.LoadPictures();
        await view.Pictures;
        Save("search");
        Check("omens are found", market.Find("omen").Count > 10);
        view.FinishTyping(false);
        Check("Esc empties it", !view.IsTyping);
        // Each heading sorts by its column, and the other way around when it is clicked again.
        double Changed(string n) => market.Week(n, MarketView.Unit)?[^1] ?? double.NaN;
        bool Sorted<T>(Func<string, T> by, bool down)
        {
            var values = view.Names.Select(by).Where(v => v is not double.NaN).ToList();
            return values.Count > 10 && values.SequenceEqual(down ? values.OrderDescending() : values.Order());
        }
        foreach (var (x, what, right) in new (int, string, Func<bool>)[]
        {
            (100, "name", () => Sorted(n => n, false)), (100, "name back", () => Sorted(n => n, true)),
            (410, "dearest", () => Sorted(n => market.Price(n)!.Value, true)), (410, "cheapest", () => Sorted(n => market.Price(n)!.Value, false)),
            (540, "rising", () => Sorted(Changed, true)), (540, "falling", () => Sorted(Changed, false)),
        })
        {
            view.Draw(0, out _).Dispose();
            var heading = new Point(view.Inset.X + x, view.Inset.Y + 117);
            view.Move(heading);
            view.Click(heading);
            Check("sorted by a click: " + what, right());
            Save(what.Replace(' ', '-'));
        }
        settings.MarketOrder = MarketOrder.Price;
        view.Move(new(-50, -50));
        view.IsPinned = true;
        Save("pinned");
        settings.MarketItems = [.. Market.Usual.Skip(1)];
        Save("own-list");
        log.Add($"      longest name: {market.Names.MaxBy(n => n.Length)}, {market.Names.Count()} in all");
        first.Dispose();
        return log;
    }

    private static async Task Panel(TradeData data, string itemPath, string answers, string folder, string[] steps, string font)
    {
        using var screen = Load(Path.ChangeExtension(itemPath, ".png"));
        var text = File.ReadAllText(itemPath);
        var middle = new Point(screen.Width / 2, screen.Height / 2);
        if (Goods.Read(text, data, Known) is { } goods)
        {
            using var pile = new GoodsView(goods, data, screen.Size, middle, new Economy(data), new CurrencyPictures(data.Currencies, Path.Combine(answers, "currency")), Known with { League = FilterUpdater.NewestPrices().League }, font);
            if (steps.Contains("live")) await pile.Search();
            else await pile.Pictures;
            using var small = pile.Draw(0.3, out var at);
            using (var g = Graphics.FromImage(screen)) g.DrawImage(small, new Rectangle(at, small.Size));
            screen.Save(Path.Combine(folder, "goods.png"));
            return;
        }
        var item = TradeItem.Parse(text, data);
        var spot = Array.IndexOf(steps, "lost") >= 0 ? null : TooltipSpot.Find(screen, item, new(screen.Width / 2, screen.Height / 2));
        // For "clean": another part of the picture shines through the tooltip, as the game does it.
        using var behind = steps.Contains("clean") ? screen.Clone(new Rectangle(new((screen.Width - spot!.Area.Width) / 4, 0), spot.Area.Size), PixelFormat.Format32bppPArgb) : null;
        if (behind is not null)
            for (int y = spot!.Head; y < behind.Height; y++)
                for (int x = 0; x < behind.Width; x++)
                {
                    var (own, through) = (screen.GetPixel(spot.Area.X + x, spot.Area.Y + y), behind.GetPixel(x, y));
                    screen.SetPixel(spot.Area.X + x, spot.Area.Y + y, Color.FromArgb(Math.Min(255, own.R + through.R / 4), Math.Min(255, own.G + through.G / 4), Math.Min(255, own.B + through.B / 4)));
                }
        using var site = new TradeSite(data, new Pretend(answers)) { Login = steps.Contains("login") ? new PretendLogin(null) : null };
        using var view = new PriceView(item, data, screen, spot, new(screen.Width / 2, screen.Height / 2), site, new CurrencyPictures(data.Currencies, Path.Combine(answers, "currency")), steps.Contains("live") ? Known with { League = FilterUpdater.NewestPrices().League } : Known, font);
        float scale = TooltipSpot.Scale(screen.Height);
        var keywords = Keywords.Load(Path.Combine(AppContext.BaseDirectory, "data", "keywords.json"));
        view.Explain(keywords);
        File.WriteAllLines(Path.Combine(folder, "keywords.txt"), view.Explained);
        File.WriteAllLines(Path.Combine(folder, "bare.txt"), view.BareLines);
        File.WriteAllLines(Path.Combine(folder, "rows.txt"), view.RowTexts);
        view.OpenWanted += link => File.WriteAllText(Path.Combine(folder, "link.txt"), link);
        int number = 0;
        void Save(string name)
        {
            using var picture = view.Draw(0.3, out var corner);
            using var whole = (Bitmap)screen.Clone();
            using (var g = Graphics.FromImage(whole)) g.DrawImage(picture, new Rectangle(corner, picture.Size));
            whole.Save(Path.Combine(folder, $"{number++:00}-{name}.png"));
        }
        await view.Pictures;
        Save("start");
        if (steps.Contains("live")) { await view.Follow(new Economy(data)); Save("live"); }
        foreach (var step in steps)
        {
            var at = step.Contains(':') && !step.StartsWith("type:") && !step.StartsWith("word:") ? step[(step.IndexOf(':') + 1)..].Split(',').Select(int.Parse).ToArray() : [];
            Point Spot() => new((int)(at[0] * scale), (int)(at[1] * scale));
            switch (step.Split(':')[0])
            {
                case "busy": var going = view.Search(); Save("busy"); await going; break;
                case "search": await view.Search(); await view.Pictures; break;
                case "click": view.Click(Spot()); await Task.Delay(700); break;
                // A | is the Enter key.
                case "type": foreach (var c in step[5..]) if (c == '|') view.FinishTyping(); else view.Type(c); break;
                case "point": view.Move(Spot()); break;
                // word:Bleeding: its explanation, over the word when it is on the item.
                case "word":
                    var word = view.Explained.FirstOrDefault(k => k.EndsWith(" " + step[5..]));
                    using (var popup = new KeywordView(screen.Size, font, keywords, step[5..], word is null ? new(1200, 900, 60, 28) : view.AreaOf(step[5..])))
                    using (var drawn = popup.Draw(0, out var there))
                    using (var behindIt = view.Draw(0.3, out var under))
                    using (var all = (Bitmap)screen.Clone())
                    {
                        using (var g = Graphics.FromImage(all)) { g.DrawImage(behindIt, new Rectangle(under, behindIt.Size)); g.DrawImage(drawn, new Rectangle(there, drawn.Size)); }
                        all.Save(Path.Combine(folder, $"word-{step[5..]}.png"));
                    }
                    continue;
                case "clean": view.Uncover(behind!); break;
                case "pin": view.IsPinned = true; break;
                case "drag": view.DragTo(view.Corner + new Size(Spot())); break;
                case "wheel": view.Wheel(Spot(), at[2]); break;
                default: continue;
            }
            Save(step.Split(':')[0]);
        }
    }

    private static async Task<List<string>> TimelessTest(TradeData data, string home, string folder, string output, string font)
    {
        var lines = new List<string>();
        void Check(string what, bool good) => lines.Add((good ? "ok     " : "WRONG  ") + what);
        var timeless = Timeless.Load(Path.Combine(home, "data", "timeless.json"));
        foreach (var (kind, name) in timeless.Kinds.Zip(["ht.bin", "uh.bin"]))
        {
            // "TJL2", the kind, the first and the last number, the names of the replacements, the sockets with their notables, and then
            // for each of those what every number makes of it.
            var b = File.ReadAllBytes(Path.Combine(folder, name));
            int p = 4;
            int Small() => b[p++];
            int Large() { p += 2; return b[p - 2] | b[p - 1] << 8; }
            bool same = Small() == kind.Kind && Large() == kind.First && Large() == kind.Last;
            int pool = Small();
            for (int i = 0; i < pool; i++) { int length = Small(); p += length; }
            Check($"{kind.Name}: numbers {kind.First} to {kind.Last}, {pool} replacements", same && pool == kind.Pool.Length);
            var sockets = new List<(int Id, int[] Notables)>();
            for (int count = Small(); count > 0; count--) { int id = Large(), n = Small(); sockets.Add((id, [.. Enumerable.Range(0, n).Select(_ => Large())])); }
            long right = 0, wrong = 0, only = 0;
            var clock = Stopwatch.StartNew();
            foreach (var (id, notables) in sockets)
            {
                var socket = timeless.Sockets.Single(s => s.Id == id);
                var table = timeless.Table(kind, socket);
                foreach (var notable in notables)
                {
                    int at = Array.IndexOf(socket.Near, notable);
                    // Those that only an anointment gives are not on the tree.
                    if (at < 0) only++;
                    else for (int n = 0; n < kind.Count; n++) if (table[n * socket.Near.Length + at] + 1 == b[p + n]) right++; else wrong++;
                    p += kind.Count;
                }
            }
            Check($"{kind.Name}: {right:N0} results the same as Path of Building's, {wrong} different, {only} notables left out, {clock.ElapsedMilliseconds} ms", wrong == 0 && right > 4_000_000 && p == b.Length && sockets.Count == timeless.Sockets.Length);
        }

        // Written down by a player with the Heroic Tragedy 6790, in https://github.com/Eucelia/poe2-timeless-jewel-cracking.
        var heroic = timeless.Kinds[0];
        var spot = timeless.Sockets.Single(s => s.Id == 21984);
        foreach (var (old, became) in new[] { (4810, "Survival Plan"), (26563, "Steel Bastion"), (43633, "Oaken Form"), (41394, "Fiery Leadership"), (36623, "Fiery Leadership"), (35564, "Born of Middengard"), (2335, "Natural Energies"), (16466, "Fight as One"), (8831, "Wrest Control") })
            Check($"seen in the game: {old} became {became}", heroic.Pool[Timeless.Pick(heroic, old, 17962)].Name == became);
        Check("the number 6790 in that player's socket", Timeless.Hidden(heroic, 6790, spot) == 17962);

        // For another program to compare: where the extra modifiers go.
        var hate = timeless.Kinds[1];
        File.WriteAllLines(Path.Combine(output, "overrides.txt"), timeless.Sockets.Where(s => s.Sure).SelectMany(s => Enumerable.Range(0, 200).Select(i =>
        {
            uint hidden = Timeless.Hidden(hate, hate.First + i * 101, s);
            var (a, c) = (hate.Overrides[i % 25], hate.Overrides[(i * 7 + 3) % 25]);
            return $"{s.Id} {hidden} {a.Hash} {c.Hash} {string.Join(" ", Timeless.Place(s, hidden, [a, c]).Select(o => $"{o.Key}:{o.Value.Hash}"))}";
        })));

        var copied = File.ReadAllText(Path.Combine(folder, "jewel.item"));
        var read = timeless.Read(copied);
        Check($"the copied text: {read?.Kind.Name} {read?.Number} {read?.Leader?.Name}", read is { Number: 6790, Leader.Name: "Vorana", Overrides.Length: 0 } && read.Kind == heroic);
        Check("the trade data reads the number as well", Timeless.NumberOn(TradeItem.Parse(copied, data)) == 6790);
        var made = timeless.Read("Glorifying the defilement of 12000(79-30977) souls in tribute to Kurgal(Amanamu-Ulaman)\r\nPassives in radius are Conquered by the Abyssals\r\nOne Conquered Notable Passive Skill becomes Deep Venom\r\nOne Conquered Notable Passive Skill becomes Certain Hand (desecrated)");
        Check($"one with two extra modifiers: {string.Join(", ", made?.Overrides.Select(o => o.Name) ?? [])}", made is { Number: 12000, Leader.Name: "Kurgal", Overrides: [{ Name: "Deep Venom" }, { Name: "Certain Hand" }] } && made.Kind == hate);
        Check("another jewel is none", timeless.Read("Item Class: Jewels\nRarity: Rare\n+12 to maximum Life") is null);

        // Against looking at every number the slow way.
        foreach (var (kind, wanted) in new[] { (heroic, new HashSet<string> { "Steel Bastion", "Fiery Leadership", "Oaken Form" }), (hate, ["Fast Rot", "Cruel Strength"]) })
        {
            var skipped = spot.Near[2];
            var clock = Stopwatch.StartNew();
            var found = timeless.Find(kind, spot, n => n != skipped, wanted);
            var slow = Enumerable.Range(kind.First, kind.Count).Select(n => (n, Hits: spot.Near.Where(x => x != skipped).Count(x => wanted.Contains(kind.Pool[Timeless.Pick(kind, x, Timeless.Hidden(kind, n, spot))].Name)))).Where(x => x.Hits > 0).OrderByDescending(x => x.Hits).ToList();
            Check($"{kind.Name}: best is {found[0]}, {found.Count} numbers", found.Count == slow.Count && found.Zip(slow).All(f => f.First.Hits == f.Second.Hits) && slow.ToDictionary(s => s.n, s => s.Hits) is var all && found.All(f => all[f.Number] == f.Hits));
        }

        // What goes to the trade site.
        var numbers = new JewelSearch(timeless, heroic, spot, timeless.Find(heroic, spot, _ => true, new HashSet<string> { "Steel Bastion" }), spot.Near.Length, null);
        int Asked(TradePreset t) => t.Request()["query"]!["stats"]!.AsArray().Sum(g => g!["filters"]!.AsArray().Count);
        var tab = numbers.Start(login: false);
        Check($"anyone: {Asked(tab)} at once", Asked(tab) == 15 && tab.Name == "Anyone");
        Check($"one leader: {Asked(numbers.Presets[0])} at once", Asked(numbers.Presets[0]) == 15 && numbers.Presets[0].Name == "Vorana");
        string First(TradePreset t) => t.Request()["query"]!["stats"]![1]!["filters"]![0]!.ToJsonString();
        var next = numbers.Next(numbers.Presets[0]);
        Check($"the next ones start at {numbers.From + 1}: {First(next)}", numbers.From == 15 && next.Name == "Vorana" && First(next) != First(tab));
        next = numbers.Smaller(next)!;
        Check($"fewer when the site wants that: {Asked(next)}, from the same one", Asked(next) == 7 && numbers.From == 15);
        Check("more with a login", Asked(numbers.Bigger(next)) == 45);
        File.WriteAllText(Path.Combine(output, "request.json"), tab.Request().ToJsonString(new() { WriteIndented = true }));

        // And what it looks like.
        using var screen = Load(Path.Combine(folder, "screen.png"));
        var logos = new CurrencyPictures(data.Currencies, Path.Combine(folder, "currency"));
        var settings = new Settings();
        var state = new JewelState(timeless);
        JewelSearch? search = null;
        int pictures = 0;
        void Save(PanelView view, string name)
        {
            using var picture = view.Draw(0.3, out var corner);
            using var whole = (Bitmap)screen.Clone();
            using (var g = Graphics.FromImage(whole)) g.DrawImage(picture, new Rectangle(corner, picture.Size));
            whole.Save(Path.Combine(output, $"{pictures++:00}-{name}.png"));
        }
        float scale = TooltipSpot.Scale(screen.Height);
        using (var view = new TimelessView(state, settings, screen.Size, logos, font))
        {
            view.NumbersWanted += n => search = n;
            Point At(string id) { using var _ = view.Draw(0, out var __); return view.Middle(id) is var m ? new((int)(m.X * scale), (int)(m.Y * scale)) : default; }
            async Task Click(string id) { view.Click(At(id)); await view.Finding; }
            void Write(string text) { foreach (var c in text) view.Type(c); }
            Save(view, "first");
            view.Move(At("s" + spot.Id));
            Save(view, "socket");
            await Click("s" + spot.Id);
            Save(view, "picked");
            // What is under the mouse stays there while zooming; dragging stops at the edge, and all the way out is as before.
            var there = At("s" + spot.Id);
            view.Wheel(there, 5);
            var now = At("s" + spot.Id);
            Check($"zoomed in: {view.Looks}, the socket went from {there} to {now}", view.Looks.Zoom > 3 && Math.Abs(now.X - there.X) < 3 && Math.Abs(now.Y - there.Y) < 3);
            Save(view, "zoomed");
            Check("a drag on the map moves the map", view.Holds(there));
            view.Pull(new Size(-40, 60));
            var moved = At("s" + spot.Id);
            Check($"dragged: to {moved}", Math.Abs(moved.X - now.X + 40) < 3);
            view.Pull(new Size(0, 90000));
            Save(view, "edge");
            view.Wheel(there, -20);
            Check($"and out again: {view.Looks}", view.Looks is { Zoom: 1, Middle: { X: 0, Y: 0 } } && !view.Holds(there));
            foreach (var want in new[] { "Steel Bastion", "Fiery Leadership" })
            {
                await Click("boxWords");
                Write(want);
                await Click("w" + want);
            }
            await Click("boxWords");
            Write("\b");
            view.FinishTyping();
            Save(view, "found");
            int before = view.Found.Count;
            await Click("n" + spot.Near[0]);
            Check($"a notable that does not count: {before} numbers, then {view.Found.Count}", view.Found.Count < before && settings.JewelSkipped.Count == 1);
            await Click("n" + spot.Near[0]);
            await Click("boxWords");
            Write("cold");
            Save(view, "words");
            view.FinishTyping();
            var best = view.Found[0];
            await Click("f" + best.Number);
            Check($"a click on a number shows it: {state.Number}, {view.Lines.Count(l => l.EndsWith("Steel Bastion") || l.EndsWith("Fiery Leadership"))} of {best.Hits}", state is { Finding: false } && state.Number == best.Number && view.Lines.Count(l => l.EndsWith("Steel Bastion") || l.EndsWith("Fiery Leadership")) == best.Hits);
            Save(view, "check");
            await Click("boxNumber");
            Write("6790");
            view.FinishTyping();
            view.Move(At("n4810"));
            Save(view, "typed");
            lines.AddRange(view.Lines.Select(l => "       6790: " + l));
            await Click("boxNumber");
            Write("50");
            view.FinishTyping();
            Save(view, "no such number");
            // The fullest socket, the other jewel, and one with keystones.
            await Click("Undying Hate");
            await Click("s" + timeless.Sockets.MaxBy(s => s.Near.Length)!.Id);
            state.Take(made!);
            Save(view, "fullest");
            var keystone = timeless.Sockets.Where(s => s.Sure && s.Keystones.Length > 0).MaxBy(s => s.Near.Length)!;
            await Click("s" + keystone.Id);
            Save(view, "keystone");
            await Click("Kurgal");
            Save(view, "leader gone");
            view.Wheel(At("n" + keystone.Near[^1]), -3);
            Save(view, "scrolled");
            await Click("Heroic Tragedy");
            await Click("Find a jewel");
            await Click("trade");
            Check("the button asks for the search", search is not null);
            // No text over another or outside is for a person to see; that everything can be clicked is not.
            foreach (var s in timeless.Sockets)
            {
                await Click("s" + s.Id);
                if (settings.JewelSocket != s.Id) Check($"the socket {s.Id} can be clicked", false);
            }
        }
        File.Delete(Path.Combine(folder, "asked.txt"));
        using var site = new TradeSite(data, new Pretend(folder));
        using (var offers = new PriceView(search!.Item, data, screen, null, new(screen.Width / 2, screen.Height / 2), site, logos, Known, font, search))
        {
            Save(offers, "trade");
            await offers.Search();
            await offers.Pictures;
            Save(offers, "offers");
        }
        Check("one search for one click", File.ReadLines(Path.Combine(folder, "asked.txt")).Count(l => l.StartsWith("POST")) == 1);

        var item = TradeItem.Parse(copied, data);
        using (var price = new PriceView(item, data, screen, null, new(screen.Width / 2, screen.Height / 2), site, logos, Known, font) { IsTimeless = true })
        {
            bool wanted = false;
            price.JewelsWanted += () => wanted = true;
            Save(price, "price");
        }
        return lines;
    }

    private static async Task Travels(TradeData data, string folder, List<string> said)
    {
        const string Page = "https://www.pathofexile.com/trade2/search/poe2/Test?q=%7B%7D";
        var asked = new List<string>();
        string html = "";
        int answer = 200;
        using var browser = new TradeBrowser(folder)
        {
            StaysAway = true,
            Pretend = (core, e) =>
            {
                asked.Add($"{e.Request.Method} {e.Request.Uri}");
                bool post = e.Request.Method == "POST";
                var body = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(post ? answer == 200 ? "{}" : "{\"error\":{\"message\":\"Not now\"}}" : html));
                e.Response = core.Environment.CreateWebResourceResponse(body, post ? answer : 200, "-", "Content-Type: " + (post ? "application/json" : "text/html"));
            },
        };
        // Rows that come a moment after the page, as on the site, each with a button that asks for its own offer.
        static string Rows(string button, params string[] ids) => "<body><script>setTimeout(()=>{document.body.innerHTML=" + System.Text.Json.JsonSerializer.Serialize(
            string.Concat(ids.Select(i => $"<div class='row' data-id='{i}'><button onclick=\"document.cookie='seen=1;max-age=9999';fetch('/api/trade2/whisper',{{method:'POST',body:'{i}'}})\"> {button} </button></div>"))) + "},600)</script>";
        async Task Try(string what, string page, int status, int presses, bool shows)
        {
            (html, answer) = (page, status);
            asked.Clear();
            var front = Native.FrontWindow;
            var clock = Stopwatch.StartNew();
            var problem = await browser.Travel(Page, "b2");
            int posts = asked.Count(a => a.StartsWith("POST"));
            bool good = problem is null && posts == presses && browser.IsShown == shows && Native.FrontWindow == front;
            said.Add($"{(good ? "ok     " : "WRONG  ")}{what}: {posts} presses, page {(browser.IsShown ? "shown" : "away")}, {clock.ElapsedMilliseconds} ms {browser.Reason} {problem}");
            if (browser.IsShown) browser.Close();
        }
        await Try("the right one of three", Rows("Travel to Hideout", "a1", "b2", "c3"), 200, 1, false);
        await Try("a second time", Rows("Travel to Hideout", "a1", "b2", "c3"), 200, 1, false);
        await Try("the site says no", Rows("Travel to Hideout", "b2"), 403, 1, true);
        await Try("sold in the meantime", Rows("Travel to Hideout", "a1", "c3"), 200, 0, true);
        await Try("signed out", Rows("Whisper", "b2"), 200, 0, true);
        await Try("far down the list", Rows("Travel to Hideout", "a1") + "<script>addEventListener('scroll',()=>{if(!window.more){window.more=1;document.body.insertAdjacentHTML('beforeend',\"<div data-id='b2'><button onclick=\\\"fetch('/api/trade2/whisper',{method:'POST'})\\\">Travel to Hideout</button></div>\")}});setTimeout(()=>document.body.style.height='3000px',300)</script>", 200, 1, false);
        await Try("after that", Rows("Travel to Hideout", "b2"), 200, 1, false);
        said.Add((Directory.Exists(folder) ? "ok     " : "WRONG  ") + "it keeps its login");
        said.Add((await browser.SignOut() ? "ok     " : "WRONG  ") + "signing out deletes it");
        await Try("after signing out", Rows("Travel to Hideout", "b2"), 200, 1, false);
        await browser.SignOut();

        // Searches: the site refuses more than four things without the login.
        const string Complex = "{\"error\":{\"code\":2,\"message\":\"Query is too complex. Logging in will increase this limit.\"}}";
        const string Offers = "{\"result\":[{\"id\":\"o1\",\"listing\":{\"price\":{\"amount\":7,\"currency\":\"exalted\"},\"account\":{\"name\":\"a\"}},\"item\":{\"rarity\":\"Rare\",\"ilvl\":80,\"typeLine\":\"Gold Ring\",\"baseType\":\"Gold Ring\"}}]}";
        var bare = new List<string>();
        var inside = new List<string>();
        bool known = true, bigEnough = true;
        using var second = new TradeBrowser(folder)
        {
            StaysAway = true,
            Pretend = (core, e) =>
            {
                var path = new Uri(e.Request.Uri).AbsolutePath;
                bool search = path.StartsWith("/api/trade2/search"), offers = path.StartsWith("/api/trade2/fetch");
                if (search || offers) inside.Add(e.Request.Method + (search ? " search" : " offers"));
                bool no = search && !(known && bigEnough);
                var text = search ? no ? Complex : "{\"id\":\"q\",\"result\":[\"o1\"],\"total\":1}" : offers ? Offers : "<body>trade</body>";
                e.Response = core.Environment.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(text)), no ? 400 : 200, "-",
                    $"Content-Type: {(search || offers ? "application/json" : "text/html")}\r\nX-Rate-Limit-Rules: {(known ? "Account,Ip" : "Ip")}\r\nX-Rate-Limit-Ip: 50:10:60\r\nX-Rate-Limit-Ip-State: 1:10:0\r\nX-Rate-Limit-Account: 40:10:60\r\nX-Rate-Limit-Account-State: 1:10:0");
            },
        };
        var login = new PretendLogin(second);
        var ring = TradeItem.Parse("Item Class: Rings\nRarity: Rare\nTest Loop\nGold Ring\n--------\nItem Level: 80\n--------\n{ Prefix Modifier \"Test\" (Tier: 1) }\n+80(70-90) to maximum Life\n{ Suffix Modifier \"of Test\" (Tier: 1) }\n+40(36-45)% to Fire Resistance", data);
        async Task Look(string what, bool big, string without, string with, string result)
        {
            using var site = new TradeSite(data, new Refuses(bare)) { Login = login };
            bare.Clear();
            inside.Clear();
            var tab = TradePreset.For(ring, data)[0];
            foreach (var f in tab.Filters) f.On = big && f.Kind != "not";
            if (!big) foreach (var t in tab.Terms) while (t.IsOn) t.Click();
            string got;
            var clock = Stopwatch.StartNew();
            try { var found = await site.Search(tab, "Test", _ => { }, _ => { }, CancellationToken.None); got = found.Offers.Count + " offers"; }
            catch (TooComplexException e) { got = e.SignedIn ? "too big" : "sign in"; }
            catch (TradeSiteException e) { got = e.Message; }
            var (a, b) = (string.Join(",", bare), string.Join(",", inside));
            said.Add($"{(got == result && a == without && b == with && !second.IsShown ? "ok     " : "WRONG  ")}{what}: {got}; without login: {a}; with: {b}; {clock.ElapsedMilliseconds} ms");
        }
        await Look("big, login off", true, "refused,refused,refused", "", "sign in");
        login.TurnOn();
        await Look("big, login on", true, "refused", "POST search,GET offers", "1 offers");
        await Look("small, login on", false, "search,offers", "", "1 offers");
        bigEnough = false;
        await Look("too big for the login too", true, "refused", "POST search", "too big");
        known = false;
        await Look("signed out", true, "refused", "POST search", "sign in");
        await second.SignOut();
    }

    private static List<string> Live(TradeData data, string itemPath, string answers, string font)
    {
        const int KeyDown = 0x100, MouseDown = 0x201;
        var lines = new List<string>();
        void Check(string what, bool good) => lines.Add((good ? "ok     " : "WRONG  ") + what);
        void Wait(int ms) { for (var c = Stopwatch.StartNew(); c.ElapsedMilliseconds < ms; Thread.Sleep(5)) Application.DoEvents(); }
        using var screen = Load(Path.ChangeExtension(itemPath, ".png"));
        var item = TradeItem.Parse(File.ReadAllText(itemPath), data);
        var spot = TooltipSpot.Find(screen, item, new(screen.Width / 2, screen.Height / 2));
        using var site = new TradeSite(data, new Pretend(answers));
        var before = Native.FrontWindow;
        // The explanations of underlined words, with a mouse of our own.
        var known = Keywords.Load(Path.Combine(AppContext.BaseDirectory, "data", "keywords.json"));
        using (var popups = new KeywordPopups(new(-9000, 0, screen.Width, screen.Height), font, known))
        {
            var word = new RectangleF(1200, 1000, 100, 28);
            void Stay(Point mouse, bool on, int ms) { for (var c = Stopwatch.StartNew(); c.ElapsedMilliseconds < ms; Wait(20)) popups.Follow(mouse, on ? ("Bleeding", word) : null); }
            Stay(new(1250, 1010), true, 100);
            Check("a mouse that passes a word opens nothing", popups.Count == 0);
            Stay(new(1250, 1010), true, 300);
            Check("one that stays does", popups.Count == 1);
            using var view = new KeywordView(screen.Size, font, known, "Bleeding", word);
            using var drawn = view.Draw(0, out var corner);
            var link = Enumerable.Range(0, drawn.Height / 4).SelectMany(y => Enumerable.Range(0, drawn.Width / 4).Select(x => new Point(x * 4, y * 4))).First(p => view.LinkAt(p) is not null);
            var inside = new Point(corner.X + link.X, corner.Y + link.Y);
            Stay(new(1250, corner.Y + drawn.Height - 3), false, 500);
            Check("it stays with the mouse on it", popups.Count == 1);
            Stay(inside, false, 400);
            Check("a word in it opens the next", popups.Count == 2);
            Stay(new(1250, corner.Y + drawn.Height - 3), false, 500);
            Check("which goes when the mouse is back on the first", popups.Count == 1);
            Stay(new(20, 1400), false, 100);
            Check("beside them they stay for a moment", popups.Count == 1);
            Stay(new(20, 1400), false, 400);
            Check("and go", popups.Count == 0);
        }
        foreach (var way in new[] { "Esc", "the hotkey", "a click beside it" })
        {
            bool closed = false;
            var panel = new PricePanel(new PriceView(item, data, screen, spot, new(screen.Width / 2, screen.Height / 2), site, new CurrencyPictures(data.Currencies, Path.Combine(answers, "currency")), Known, font),
                new Rectangle(-9000, 0, screen.Width, screen.Height), before, Keys.Control | Keys.D);
            panel.FormClosed += (_, _) => closed = true;
            panel.Open();
            Wait(150);
            Check("opens and has the keyboard", Native.IsInFront(panel.Handle) && !closed);
            int small = WindowHeight(panel.Handle);
            PostMessage(panel.Handle, KeyDown, (nint)Keys.Enter, 0);
            Wait(500);
            Check("Enter searches and it grows with the results", !closed && WindowHeight(panel.Handle) > small);
            // The mouse stays where it is, so the panel has to as well; here an offer's card would go on its left.
            var (left, name) = (WindowLeft(panel.Handle), (nint)((40 << 16) | (panel.PanelLeft + 300)));
            PostMessage(panel.Handle, MouseDown, 1, name);
            Wait(100);
            PostMessage(panel.Handle, 0x200, 1, name);
            Wait(100);
            Check($"grabbing it does not move it ({left}, {WindowLeft(panel.Handle)}, panel {panel.PanelLeft} further)", !closed && WindowLeft(panel.Handle) == left && panel.PanelLeft > 0);
            PostMessage(panel.Handle, 0x202, 0, name);
            Wait(100);
            if (way == "Esc")
            {
                // A second one, pinned, with this one open beside it.
                var other = new PricePanel(new PriceView(item, data, screen, spot, new(screen.Width / 2, screen.Height / 2), site, new CurrencyPictures(data.Currencies, Path.Combine(answers, "currency")), Known, font),
                    new Rectangle(-9000, 0, screen.Width, screen.Height), before, Keys.Control | Keys.D);
                bool gone = false, told = false;
                other.FormClosed += (_, _) => gone = true;
                other.Pinned += () => told = true;
                other.Open();
                Wait(150);
                nint pin = (18 << 16) | (spot!.Area.Width - 14), handle = other.Handle;
                PostMessage(handle, MouseDown, 1, pin);
                PostMessage(handle, 0x202, 0, pin);
                Wait(200);
                Check("a click on the pin keeps it", told && other.IsPinned && !gone);
                PostMessage(handle, KeyDown, (nint)Keys.Escape, 0);
                Wait(150);
                Check("Esc leaves a pinned one", !gone);
                bool there = Shown(handle);
                other.Appear(false);
                Wait(50);
                bool hidden = !Shown(handle);
                other.Appear(true);
                Wait(50);
                Check($"it goes and comes with the game (there {there}, away {hidden}, back {Shown(handle)})", there && hidden && Shown(handle) && !gone);
                PostMessage(handle, MouseDown, 1, pin);
                Wait(200);
                Check("another click on the pin closes it", gone);
                Check("the one that is not pinned stayed or closed by itself: " + (closed ? "closed" : "open"), true);
                if (closed) continue;
            }
            if (way == "a click beside it") PostMessage(Application.OpenForms.Cast<Form>().First(f => f != panel).Handle, MouseDown, 1, 0x00100010);
            else if (way == "Esc") PostMessage(panel.Handle, KeyDown, (nint)Keys.Escape, 0);
            else
            {
                var pressed = Message.Create(panel.Handle, KeyDown, 0, 0);
                typeof(PricePanel).GetMethod("ProcessCmdKey", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(panel, [pressed, Keys.Control | Keys.D]);
            }
            Wait(200);
            Check($"{way} closes it", closed && Application.OpenForms.Count == 0);
            Check("the window before is in front again", Native.FrontWindow == before);
            if (Native.FrontWindow != before) lines.Add($"       but {About(Native.FrontWindow)} instead of {About(before)}");
        }
        return lines;
    }

    private static string About(nint window)
    {
        var name = new StringBuilder(200);
        GetClassName(window, name, 200);
        return $"{window:x} {name}";
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] private static extern int GetClassName(nint window, StringBuilder name, int size);
    private static int WindowHeight(nint window) => GetWindowRect(window, out var r) ? r.Bottom - r.Top : 0;
    /// By its own style: on a desktop that is not on the screen, Windows calls nothing visible.
    private static bool Shown(nint window) => (GetWindowLong(window, -16) & 0x10000000) != 0;
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern int GetWindowLong(nint window, int what);
    private static int WindowLeft(nint window) => GetWindowRect(window, out var r) ? r.Left : 0;
    private struct Edges { public int Left, Top, Right, Bottom; }
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out Edges rect);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool PostMessage(nint window, int message, nint a, nint b);

    private class PretendLogin(TradeBrowser? browser) : ITradeLogin
    {
        public bool IsOn { get; private set; }
        public bool Exists => true;
        public void TurnOn() => IsOn = true;
        public async Task<HttpResponseMessage> Send(HttpRequestMessage request, CancellationToken stop) =>
            await browser!.Send(request.Method, request.RequestUri!.PathAndQuery, request.Content is { } body ? await body.ReadAsStringAsync(stop) : null, stop);
    }

    /// The site without a login: small searches only.
    private class Refuses(List<string> asked) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken stop)
        {
            bool search = request.Method == HttpMethod.Post, no = false;
            if (search)
            {
                var query = System.Text.Json.Nodes.JsonNode.Parse(await request.Content!.ReadAsStringAsync(stop))!["query"]!;
                no = query["stats"]!.AsArray().Sum(g => g!["filters"]!.AsArray().Count) > 0;
            }
            asked.Add(no ? "refused" : search ? "search" : "offers");
            var answer = new HttpResponseMessage(no ? HttpStatusCode.BadRequest : HttpStatusCode.OK) { Content = new StringContent(no ? "{\"error\":{\"message\":\"Query is too complex.\"}}"
                : search ? "{\"id\":\"q\",\"result\":[\"o1\"],\"total\":1}" : "{\"result\":[{\"id\":\"o1\",\"listing\":{\"price\":{\"amount\":7,\"currency\":\"exalted\"}},\"item\":{\"rarity\":\"Rare\",\"ilvl\":80}}]}") };
            answer.Headers.Add("x-rate-limit-rules", "Ip");
            answer.Headers.Add("x-rate-limit-ip", "50:10:60");
            answer.Headers.Add("x-rate-limit-ip-state", "1:10:0");
            return answer;
        }
    }

    /// Answers from files, and remembers what it was asked.
    private class Pretend(string folder) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken stop)
        {
            await Task.Delay(20, stop);
            bool search = request.Method == HttpMethod.Post;
            await File.AppendAllTextAsync(Path.Combine(folder, "asked.txt"), $"{request.Method} {request.RequestUri}\n{(request.Content is { } c ? await c.ReadAsStringAsync(stop) : "")}\n", stop);
            var error = Path.Combine(folder, "error.json");
            // Refuses only searches with one of these words in them.
            if (File.Exists(Path.Combine(folder, "refuse.txt")) && !(search && File.ReadAllLines(Path.Combine(folder, "refuse.txt")).Any((await request.Content!.ReadAsStringAsync(stop)).Contains))) error = "none";
            var answer = new HttpResponseMessage(File.Exists(error) ? HttpStatusCode.BadRequest : HttpStatusCode.OK)
                { Content = new StringContent(await File.ReadAllTextAsync(File.Exists(error) ? error : Path.Combine(folder, search ? "search.json" : "fetch.json"), stop), Encoding.UTF8, "application/json") };
            answer.Headers.Add("x-rate-limit-rules", "Ip");
            answer.Headers.Add("x-rate-limit-ip", search ? "5:10:60,15:60:300" : "12:4:60");
            answer.Headers.Add("x-rate-limit-ip-state", search ? "1:10:0,1:60:0" : "1:4:0");
            return answer;
        }
    }

    private static async Task<List<string>> BuyoutTest(TradeData data, string itemPath, string answers, string folder, string font)
    {
        var lines = new List<string>();
        void Check(string what, bool good) => lines.Add($"{(good ? "ok   " : "WRONG")}  {what}");
        using var screen = Load(Path.ChangeExtension(itemPath, ".png"));
        var item = TradeItem.Parse(File.ReadAllText(itemPath), data);
        var middle = new Point(screen.Width / 2, screen.Height / 2);
        var asked = Path.Combine(answers, "asked.txt");
        File.Delete(asked);
        using var view = new PriceView(item, data, screen, TooltipSpot.Find(screen, item, middle), middle, new TradeSite(data, new Pretend(answers)), new CurrencyPictures(data.Currencies, Path.Combine(answers, "currency")), Known, font);
        float scale = TooltipSpot.Scale(screen.Height);
        int pictures = 0;
        void Save(string name)
        {
            using var picture = view.Draw(0.3, out var corner);
            using var whole = (Bitmap)screen.Clone();
            using (var g = Graphics.FromImage(whole)) g.DrawImage(picture, new Rectangle(corner, picture.Size));
            whole.Save(Path.Combine(folder, $"{pictures++:00}-{name}.png"));
        }
        Point At(string id) { using var _ = view.Draw(0, out var __); var m = view.Middle(id); return new((int)(m.X * scale) + view.Inset.X, (int)(m.Y * scale) + view.Inset.Y); }
        bool Has(string id) { using var _ = view.Draw(0, out var __); return view.Has(id); }
        void Write(string text) { foreach (var c in text) view.Type(c); }
        string Price() => view.Asked["query"]!["filters"]!["trade_filters"]!["filters"]!["price"]?.ToJsonString() ?? "none";
        void Is(string what, string expected) => Check($"{what}: {Price()}", Price() == expected);

        Is("off at first", "none");
        Save("start");
        view.Click(At("price"));
        Is("switched on without a limit", "none");
        view.Click(At("price"));
        view.Click(At("price min"));
        Check("a click on the box types into it", view.IsTyping);
        Write("10");
        Save("typing");
        view.FinishAndNext();
        Check("Tab goes on to the other one", view.IsTyping);
        Write("50");
        view.FinishAndNext();
        Check("and ends there", !view.IsTyping);
        Is("from 10 to 50, in exalted", """{"min":10,"max":50}""");
        view.Click(At("price list"));
        await Task.Delay(1500);
        Save("list");
        foreach (var (currency, name) in PriceLimit.Currencies)
        {
            if (!Has("currency " + name)) view.Click(At("price list"));
            view.Click(At("currency " + name));
            Is(name, currency is null ? """{"min":10,"max":50}""" : $$"""{"option":"{{currency}}","min":10,"max":50}""");
            Check("the list is closed again", !Has("currency " + name));
        }
        view.Click(At("price list"));
        view.Click(At("currency Divine Orb"));
        view.Wheel(At("price max"), -1);
        Is("the mouse wheel", """{"option":"divine","min":10,"max":49}""");
        view.Click(At("price min"));
        Write("60");
        view.FinishTyping();
        Is("more than the most, which gives way", """{"option":"divine","min":60}""");
        view.Click(At("price max"));
        Write("2.5-1");
        view.FinishTyping();
        Is("both in one", """{"option":"divine","min":1,"max":2.5}""");
        view.Click(At("price max"));
        Write("7-");
        view.FinishTyping();
        Is("no price stays as it was", """{"option":"divine","min":1,"max":2.5}""");
        view.Click(At("price max"));
        Write("9");
        view.FinishTyping(false);
        Is("so does Esc", """{"option":"divine","min":1,"max":2.5}""");
        await view.Search();
        await view.Pictures;
        Save("found");
        Check("the search asks for it", File.ReadAllText(asked).Contains("""price":{"option":"divine","min":1,"max":2.5}"""));
        int high = view.Place.Height;
        var button = At("price list");
        view.Click(button);
        Save("list over offers");
        Check($"the list does not move the panel: {high} and {view.Place.Height} high", Math.Abs(high - view.Place.Height) < 12 && Math.Abs(At("price list").Y - button.Y) < 12);
        view.Click(At("price list"));
        view.Click(At("price min"));
        Write("\b");
        view.FinishTyping();
        Is("nothing is any", """{"option":"divine","max":2.5}""");
        Save("changed");
        view.Click(At("price"));
        Is("switched off", "none");
        view.Click(At("price"));
        Is("and on, as it was", """{"option":"divine","max":2.5}""");
        if (Has("Similar items") && Has("This base"))
        {
            view.Click(At("This base"));
            Is("the other tab has it too", """{"option":"divine","max":2.5}""");
        }
        var page = "";
        view.OpenWanted += link => page = link;
        view.Click(At("site"));
        Check("so does the trade site's page", Uri.UnescapeDataString(page).Contains("""price":{"option":"divine","max":2.5}"""));
        return lines;
    }

    private static List<string> Limits()
    {
        var lines = new List<string>();
        var now = new DateTime(2026, 1, 1);
        var limit = new RateLimit { Now = () => now };
        void Learn(string rules, string state, int? retry = null)
        {
            using var answer = new HttpResponseMessage();
            answer.Headers.Add("X-Rate-Limit-Rules", "Ip");
            answer.Headers.Add("X-Rate-Limit-Ip", rules);
            answer.Headers.Add("X-Rate-Limit-Ip-State", state);
            if (retry is { } r) answer.Headers.Add("Retry-After", r.ToString());
            limit.Learn(answer.Headers);
        }
        void Check(string what, double expected) => lines.Add($"{(Math.Abs(limit.Wait().TotalSeconds - expected) < 0.01 ? "ok" : "WRONG")}  {what}: {limit.Wait().TotalSeconds} s, expected {expected}");
        Check("nothing sent yet", 0);
        limit.Sent();
        Check("one sent, limits unknown", 6);
        Learn("5:10:60,15:60:300", "1:10:0,1:60:0");
        Check("limits known, one of five used", 0);
        for (int i = 0; i < 4; i++) limit.Sent();
        Check("five of five used", 11);
        now += TimeSpan.FromSeconds(11);
        Check("ten seconds later", 0);
        Learn("5:10:60,15:60:300", "5:10:0,15:60:0");
        Check("the browser used up the rest, our first is 11 s old", 50);
        now += TimeSpan.FromSeconds(61);
        Check("a minute later", 0);
        limit.Sent();
        Learn("5:10:60,15:60:300", "6:10:60,6:60:0", 60);
        Check("locked out for a minute", 61);
        // What the site counts for other programs is only held against us while the site does.
        limit = new RateLimit { Now = () => now };
        limit.Sent();
        Learn("5:10:60,30:300:1800", "5:10:0,30:300:0");
        Check("others used up everything", 301);
        now += TimeSpan.FromSeconds(60);
        Learn("5:10:60,30:300:1800", "1:10:0,12:300:0");
        Check("the site has forgotten most of them", 0);
        for (int i = 0; i < 40; i++) { now += TimeSpan.FromSeconds(10.5); limit.Sent(); Learn("5:10:60,60:300:1800", $"2:10:0,{Math.Min(30, i + 2)}:300:0"); }
        Check("one every ten seconds never has to wait", 0);
        // However often it is asked for, never more than the site allows in any window.
        limit = new RateLimit { Now = () => now };
        limit.Sent();
        Learn("5:10:60,15:60:300", "1:10:0,1:60:0");
        var sent = new List<DateTime> { now };
        while (sent.Count < 200) { now += limit.Wait(); limit.Sent(); sent.Add(now); }
        int Most(int within) => sent.Max(s => sent.Count(o => o >= s && (o - s).TotalSeconds <= within));
        lines.Add($"{(Most(10) <= 5 && Most(60) <= 15 ? "ok" : "WRONG")}  200 in a row: at most {Most(10)} in 10 s and {Most(60)} in 60 s");
        return lines;
    }

    private static List<string> SumTest(TradeData data, string folder)
    {
        var lines = new List<string>();
        void Check(string what, bool right) => lines.Add((right ? "ok     " : "WRONG  ") + what);
        foreach (var sum in FilterSums.Ours)
            Check($"the site knows all of \"{sum.Text}\"{string.Concat(sum.Parts.Where(p => data.ByRef(p.Ref, "explicit", "Ring") is null).Select(p => ", not " + p.Ref))}",
                sum.Parts.All(p => data.ByRef(p.Ref, "explicit", "Ring") is not null) && sum.Of.All(o => sum.Parts.Any(p => p.Ref == o)));
        foreach (var path in Directory.GetFiles(folder, "*.txt").Order())
        {
            TradeItem item;
            try { item = TradeItem.Parse(File.ReadAllText(path), data); } catch (FormatException) { continue; }
            foreach (var tab in TradePreset.For(item, data))
            {
                var ticked = tab.Filters.Where(f => f.On).ToHashSet();
                foreach (var f in tab.Filters) f.On = f.Below;
                int full = TradePreset.Size(tab.Request()), fitted = TradePreset.Size(TradeSite.Fitted(tab).Request);
                var seller = System.Text.Json.Nodes.JsonNode.Parse(Uri.UnescapeDataString(TradeSite.SellerPage("Test", tab.Request(), "a#1").Split("?q=")[1]))!.AsObject();
                Check($"{Path.GetFileName(path)} {item.Category}, {tab.Name}: with every total {full} big, then {fitted}, for one seller {TradePreset.Size(seller)}", fitted <= TradePreset.Most && TradePreset.Size(seller) <= TradePreset.Most);
                foreach (var f in tab.Filters) f.On = ticked.Contains(f);
                int size = TradePreset.Size(tab.Request());
                Check($"{Path.GetFileName(path)} {item.Category}, {tab.Name}: the search is {size} big", size <= TradePreset.Most);
                foreach (var f in tab.Filters.Where(f => f.Below && f.Sum is not null))
                    Check($"{Path.GetFileName(path)}: {f.Text} counts nothing twice and keeps the item's own implicits", !f.Sum!.Keys.Any(i => i.StartsWith("fractured.") && f.Sum.ContainsKey("explicit." + i[10..])) &&
                        f.Sources.Where(x => x.Mod.Kind == "implicit").All(x => f.Sum.Keys.Any(i => i.StartsWith("implicit.") && !f.Spare.Contains(i))));
            }
            foreach (var tab in TradePreset.For(item, data))
                foreach (var f in tab.Filters.Where(f => f.Below))
                {
                    foreach (var other in tab.Filters) other.On = other == f;
                    var asked = tab.Request()["query"]!["stats"]!.AsArray().Last()!;
                    var (has, cheap) = (new Listing { Amount = 1, Currency = "exalted", Seller = "", Since = default, Item = item }.ValueFor(f), tab.Request(cheap: true)["query"]!["stats"]!.AsArray().Last()!);
                    Check($"{Path.GetFileName(path)} {item.Category}, {tab.Name}: {(f.Hidden ? "(more) " : "")}{f.Text} [{f.Min}] from {string.Join(" + ", f.Sources.Select(s => s.Line.Line))}", has is { } h && Math.Abs(h - f.Value) <= 1 && f.Min <= f.Value && f.Min > 0);
                    lines.Add("       " + asked.ToJsonString() + (System.Text.Json.Nodes.JsonNode.DeepEquals(asked, cheap) ? "" : "\n       without a login: " + cheap["type"] + " " + cheap["value"]!.ToJsonString()));
                }
        }
        return lines;
    }

    /// To compare with Exiled Exchange 2's.
    private static string Searches(TradeData data, string folder)
    {
        var all = new System.Text.Json.Nodes.JsonObject();
        foreach (var path in Directory.GetFiles(folder, "*.txt").Order())
        {
            try
            {
                var item = TradeItem.Parse(File.ReadAllText(path), data);
                all[Path.GetFileName(path)] = System.Text.Json.JsonSerializer.SerializeToNode(new
                {
                    category = item.Category, @base = item.Base, unknown = item.Unknown,
                    presets = TradePreset.For(item, data).Select(p => new
                    {
                        name = p.Name == TradePreset.SameUnique ? item.Unidentified ? "This base" : "Similar items" : p.Name, terms = p.Terms.Select(t => (t.IsOn ? "+ " : "- ") + t.Shown), request = p.Request(),
                        stats = p.Filters.Where(f => !f.Extra).Select(f => new { id = f.Ids, text = f.Text, on = f.On, hidden = f.Hidden, min = f.Min, max = f.Max, value = f.Value, inverted = f.Inverted, option = f.Option }),
                    }),
                });
            }
            catch (FormatException e) { all[Path.GetFileName(path)] = new System.Text.Json.Nodes.JsonObject { ["error"] = e.Message }; }
        }
        return all.ToJsonString(new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
    }
}
