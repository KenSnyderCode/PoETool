using System.Text.Json;
using System.Text.RegularExpressions;

namespace PoETool;

/// A number in a modifier line: a fixed value (High == Low) or a roll range.
/// Digits only, without decimal points, because text recognition often loses those.
/// An S in a number that was read could be a 5 or an 8.
record NumberToken(string Low, string High)
{
    public bool IsUnsure => Low.Contains('S') || High.Contains('S');

    public bool CouldBe(NumberToken tier) => CouldBe(Low, tier.Low) && CouldBe(High, tier.High);

    private static bool CouldBe(string read, string real) => read.Length == real.Length
        && read.Zip(real).All(c => c.First == c.Second || (c.First == 'S' && (c.Second is '5' or '8')));

    public bool IsRange => Low != High;
}

/// One line of text split into its letters ("TOFIRERESISTANCE") and its numbers.
partial record LineText(string Letters, List<NumberToken> Numbers)
{
    [GeneratedRegex(@"(?:\d[\d.,]*)?\s*\(\s*(?<a>[\dS][\dS.,]*)\s*-\s*(?<b>[\dS][\dS.,]*)\s*\)|(?<p>\d[\d.,]*)")]
    private static partial Regex NumberPattern();

    [GeneratedRegex(@"\([^()]{3,14}\)")]
    private static partial Regex Parenthesised();

    public static LineText Parse(string text)
    {
        text = Regex.Replace(text, "[\u2010-\u2015\u2212~]", "-");
        // Inside (a-b) there are only digits, so letters there are misread digits.
        // Spaces between them are not real either.
        text = Parenthesised().Replace(text, m => m.Value.Contains('-') ? FixDigits(m.Value.Replace(" ", "").Replace('S', '\0')).Replace('\0', 'S') : m.Value);
        // "1 5(13-16)" is one roll, 15.
        text = Regex.Replace(text, @"(?<=\d) (?=\d+ ?\()", "");
        var numbers = new List<NumberToken>();
        foreach (Match m in NumberPattern().Matches(text))
        {
            if (m.Groups["p"].Success)
            {
                var p = Digits(m.Groups["p"].Value);
                numbers.Add(new(p, p));
            }
            else
            {
                numbers.Add(new(Digits(m.Groups["a"].Value), Digits(m.Groups["b"].Value)));
            }
        }
        var letters = new string(NumberPattern().Replace(text, "").ToUpperInvariant().Where(c => c is >= 'A' and <= 'Z').ToArray());
        return new(letters, numbers);
    }

    public static string FixDigits(string s) =>
        s.Replace('O', '0').Replace('o', '0').Replace('I', '1').Replace('l', '1').Replace('|', '1').Replace('S', '5').Replace('Z', '2').Replace('B', '8');

    private static string Digits(string s) => new(s.Where(c => char.IsDigit(c) || c == 'S').ToArray());

    public static double Similarity(string a, string b)
    {
        int longest = Math.Max(a.Length, b.Length);
        return longest == 0 ? 0 : 1 - (double)Distance(a, b) / longest;
    }

    public static int Distance(string a, string b)
    {
        var row = Enumerable.Range(0, b.Length + 1).ToArray();
        for (int i = 1; i <= a.Length; i++)
        {
            int diagonal = row[0];
            row[0] = i;
            for (int j = 1; j <= b.Length; j++)
            {
                int above = row[j];
                row[j] = Math.Min(Math.Min(row[j] + 1, row[j - 1] + 1), diagonal + (a[i - 1] == b[j - 1] ? 0 : 1));
                diagonal = above;
            }
        }
        return row[b.Length];
    }
}

/// One tier of one modifier.
class Mod
{
    public required string Side { get; init; }
    public required string Family { get; init; }
    public required int Level { get; init; }
    public required int Weight { get; init; }
    /// Borrowed from another kind of item.
    public required bool Estimated { get; init; }
    /// Nobody publishes a weight for it.
    public required bool Unknown { get; init; }
    public required string[] Text { get; init; }
    public required LineText[] Lines { get; init; }
    /// Same for every tier of the same modifier.
    public string Group => Side + ":" + Family + ":" + string.Join("/", Lines.Select(l => l.Letters));
    public int Tier { get; set; }
}

class Weights
{
    private readonly Dictionary<string, List<Mod>> pages = [];
    /// The different lines of a page, by their letters.
    private readonly Dictionary<string, List<string>> letters = [];

    /// Bases with a page of their own, such as "Volatile Wand".
    public Dictionary<string, string> BasePages { get; } = [];

    public static Weights Load(string path)
    {
        var result = new Weights();
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        foreach (var b in doc.RootElement.GetProperty("bases").EnumerateObject()) result.BasePages[b.Name] = b.Value.GetString()!;
        foreach (var page in doc.RootElement.GetProperty("pages").EnumerateObject())
        {
            var mods = page.Value.EnumerateArray().Select(m =>
            {
                var text = m.GetProperty("lines").EnumerateArray().Select(x => x.GetString()!).ToArray();
                return new Mod
                {
                    Side = m.GetProperty("side").GetString()!,
                    Family = m.GetProperty("family").GetString()!,
                    Level = m.GetProperty("level").GetInt32(),
                    Weight = m.GetProperty("weight").GetInt32(),
                    Estimated = m.TryGetProperty("est", out _),
                    Unknown = m.TryGetProperty("unknown", out _),
                    Text = text,
                    Lines = text.Select(LineText.Parse).ToArray(),
                };
            }).ToList();
            foreach (var group in mods.GroupBy(m => m.Group))
            {
                int tier = 1;
                foreach (var m in group.OrderByDescending(m => m.Level)) m.Tier = tier++;
            }
            result.pages[page.Name] = mods;
            result.letters[page.Name] = mods.SelectMany(m => m.Lines).Select(l => l.Letters).Distinct().ToList();
        }
        return result;
    }

    public IEnumerable<string> Pages => pages.Keys;

    public IReadOnlyList<Mod> Page(string name) => pages.TryGetValue(name, out var p) ? p : [];

    /// Chance that a random prefix (or suffix) on this item is this modifier at this tier or better.
    public double Chance(string page, Mod mod, int itemLevel)
    {
        // Counting the modifier itself keeps the answer sane if the item level was misread.
        var pool = Page(page).Where(m => m.Side == mod.Side && (m.Level <= itemLevel || m == mod)).ToList();
        double good = pool.Where(m => m.Group == mod.Group && m.Level >= mod.Level).Sum(m => m.Weight);
        return good / pool.Sum(m => m.Weight);
    }

    /// Whether a line that matched nothing looks like a misread modifier.
    public bool LooksMisread(string page, LineText line)
    {
        // Right words and complete numbers: probably read fine, just not a tier (a rune or an implicit).
        return HasModifierWords(page, line) && !IsComplete(page, line);
    }

    public bool HasModifierWords(string page, LineText line) =>
        WordScore(page, line) >= 0.75;

    /// How close the words are to the closest modifier's, 0 to 1.
    public double WordScore(string page, LineText line) =>
        line.Letters.Length < 6 || !letters.TryGetValue(page, out var all) ? 0 : all.Max(l => LineText.Similarity(l, line.Letters));

    /// Exactly a modifier's words with as many numbers as it has.
    public bool IsComplete(string page, LineText line) =>
        Page(page).Any(m => m.Lines.Any(l => l.Letters == line.Letters && l.Numbers.Count == line.Numbers.Count));

    /// Exactly a modifier's words, but with fewer numbers than it has.
    public bool MissesNumbers(string page, LineText line)
    {
        var same = Page(page).SelectMany(m => m.Lines).Where(l => l.Letters == line.Letters).ToList();
        return same.Count > 0 && same.All(l => l.Numbers.Count > line.Numbers.Count);
    }

    /// The modifier with these words at this tier, if only one modifier has these words.
    public Mod? MatchTier(string page, LineText line, int tier)
    {
        var groups = Page(page).Where(m => m.Lines.Any(l => LineText.Similarity(l.Letters, line.Letters) >= 0.88)).GroupBy(m => m.Group).ToList();
        return groups.Count == 1 && groups[0].First().Lines.Length == 1 ? groups[0].FirstOrDefault(m => m.Tier == tier) : null;
    }

    /// The modifier with exactly these words and one range that ends in this number, if there is only one.
    public Mod? MatchEnd(string page, string words, string end)
    {
        var found = Page(page).Where(m => m.Lines.Length == 1 && m.Lines[0].Letters == words && m.Lines[0].Numbers is [var n] && n.IsRange && n.High == end).ToList();
        return found.Count == 1 ? found[0] : null;
    }

    /// Every tier this line could belong to, with which of the tier's lines it is.
    public List<(Mod Mod, int Line)> Match(string page, LineText line)
    {
        if (line.Letters.Length < 6 || !letters.TryGetValue(page, out var all)) return [];
        var words = all.MinBy(l => LineText.Distance(l, line.Letters))!;
        // At most three letters wrong, because "Fire" and "Cold" are only four apart.
        int wrong = LineText.Distance(words, line.Letters);
        if (wrong > 3 || LineText.Similarity(words, line.Letters) < 0.88) return [];
        var same = Page(page).SelectMany(m => m.Lines.Select((l, i) => (Mod: m, Line: i, Text: l)))
            .Where(x => x.Text.Letters == words && x.Text.Numbers.Count == line.Numbers.Count).ToList();

        var found = same.Where(x => Fits(x.Text.Numbers, line.Numbers)).Select(x => (x.Mod, x.Line)).ToList();
        return line.Numbers.Any(n => n.IsUnsure) && found.Count > 1 ? [] : found;
    }

    /// The range has to be exactly a tier's range. Runes and implicits have close ones: a rune's
    /// 20-25% fire resistance is not the 21-25% tier, and a plain "+12" is not a tier at all.
    private static bool Fits(List<NumberToken> tier, List<NumberToken> read) =>
        tier.Zip(read).All(x => x.Second.CouldBe(x.First));
}
