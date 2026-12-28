using System.Text.RegularExpressions;

namespace PoETool;

static class SelfTest
{
    public static List<string> Run(string dataPath)
    {
        var weights = Weights.Load(dataPath);
        var report = new List<string>();
        int checkedLines = 0;
        foreach (var page in weights.Pages)
            foreach (var mod in weights.Page(page))
                for (int i = 0; i < mod.Text.Length; i++)
                {
                    checkedLines++;
                    // "+(40-59) to maximum Life" is shown in game as "+40(40-59) to maximum Life".
                    var shown = Regex.Replace(mod.Text[i], @"\(([\d.]+)-([\d.]+)\)", "$1($1-$2)").ToUpperInvariant();
                    var found = weights.Match(page, LineText.Parse(shown));
                    if (!found.Any(f => f.Mod == mod)) report.Add($"WRONG {page}: {shown} -> {string.Join(", ", found.Select(f => string.Join(" / ", f.Mod.Text)))}");
                    else if (mod.Lines.Length == 1 && found.Count(f => f.Mod.Lines.Length == 1) > 1)
                        report.Add($"AMBIGUOUS {page}: {shown} -> {string.Join(", ", found.Select(f => $"{f.Mod.Side} T{f.Mod.Tier}"))}");
                }
        report.Insert(0, $"{checkedLines} lines checked, {report.Count(r => r.StartsWith("WRONG"))} wrong, {report.Count(r => r.StartsWith("AMB"))} ambiguous");
        return report;
    }

    /// Checks item texts as the game copies them (Ctrl+C). They name each modifier's tier, so the
    /// tier found from the words and numbers alone can be compared with the game's.
    public static List<string> Items(string dataPath, string folder)
    {
        var weights = Weights.Load(dataPath);
        var report = new List<string>();
        int right = 0, wrong = 0, missing = 0;
        foreach (var file in Directory.GetFiles(folder, "*.txt").Order())
        {
            var lines = File.ReadAllLines(file).Select(l => l.Trim()).ToList();
            var type = Regex.Replace(lines[0].Replace("Item Class:", "").Trim(), "Foci$", "Focus").TrimEnd('s');
            if (type is "Boot" or "Glove") type += "s";
            int level = lines.FindIndex(l => l.StartsWith("Item Level:"));
            if (level < 0) continue;
            int names = lines.IndexOf("--------");
            var rows = lines.Skip(names + 1).Where(l => l.Length > 1).Select(l => new Row(l.Split(' ').Select(w => new Word(w, default)).ToList())).ToList();
            var page = ItemKind.Page(weights, $"{type}: Item Level", string.Join(" ", lines.Skip(2).Take(names - 2)), rows);
            report.Add($"{Path.GetFileName(file)}: {type}, {lines[names - 1]} -> {page ?? "not supported"}");
            if (page is null) continue;
            for (int i = level; i < lines.Count; i++)
            {
                var head = Regex.Match(lines[i], @"^\{ (.*)(Prefix|Suffix) Modifier ""(.*?)"" \(Tier: (\d+)\)");
                if (!head.Success) continue;
                var text = lines.Skip(i + 1).TakeWhile(l => l != "--------" && !l.StartsWith('{')).Where(l => !l.StartsWith('(')).ToList();
                var found = text.SelectMany(t => weights.Match(page, LineText.Parse(Regex.Replace(t, @" \((crafted|fractured|desecrated)\)$", "")))).Select(f => f.Mod)
                    .GroupBy(m => m).OrderByDescending(g => g.Count()).ThenBy(g => Math.Abs(g.Key.Lines.Length - text.Count)).Select(g => g.Key).FirstOrDefault();
                int tier = int.Parse(head.Groups[4].Value);
                bool ok = found is not null && found.Tier == tier && found.Side == head.Groups[2].Value.ToLowerInvariant();
                if (ok) right++; else if (found is null) missing++; else wrong++;
                if (!ok) report.Add($"    {(found is null ? "not found" : $"found {found.Side} T{found.Tier}")}, game says {head.Groups[1].Value}{head.Groups[2].Value} T{tier}: {string.Join(" / ", text)}");
            }
        }
        report.Insert(0, $"{right} right, {wrong} different tier, {missing} not found");
        return report;
    }

    /// Runs the real overlay window far off the screen, to catch Windows refusing it.
    public static void ShowOffScreen(LabelPainter painter)
    {
        using var window = new OverlayWindow(painter);
        window.ShowLabels([new Label(LabelState.Working, "", Color.Empty, 100, 20, 17)], new Point(-20000, -20000));
        for (int i = 0; i < 20; i++) { Application.DoEvents(); Thread.Sleep(15); }
        window.ShowLabels([new Label(LabelState.Done, "2.3%", Color.White, 100, 20, 17)], new Point(-20000, -20000));
        for (int i = 0; i < 20; i++) { Application.DoEvents(); Thread.Sleep(15); }
        window.HideLabels();
    }
}
