using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PoETool;

/// What is tried out before it is for everyone. Behind one switch in the settings, which is grey when there is nothing.
static class Experimental
{
    public const bool Any = true;
    public const string About = "May still have mistakes. Now: what timeless jewels change on your tree, and which are best.";
    public const string Nothing = "Nothing to try out right now.";
}

/// A passive that a jewel puts in place of a notable.
record Replacement(string Name, int Weight, string[] Stats);
/// Whose jewel it is, which only decides what its keystones become. `Option` is its number on the trade site.
record Leader(string Name, string Keystone, string[] Stats, int Option);
/// "One Conquered Notable Passive Skill becomes ...", which some have on top.
record Override(string Name, uint Hash, string[] Stats);

/// One of the two kinds, with the numbers it can have.
record JewelKind(string Name, int Kind, int First, int Last, Replacement[] Pool, Leader[] Leaders, Override[] Overrides)
{
    public int Count => Last - First + 1;
    public bool Has(int number) => number >= First && number <= Last;
}

/// A socket on the tree, with the notables in reach of a timeless jewel. `Row` is its place in the game's own list.
/// The rest is for the overrides: the order they are counted in, what goes into the roll, and whether that is known for sure.
record JewelSocket(int Id, int Row, int X, int Y, int[] Near, string[] Keystones, int[] Order, uint Adds, uint Word, bool Sure);
record Notable(string Name, int X, int Y, string[] Stats);
record ClassStart(string Name, int X, int Y);

/// What the text of a jewel says.
record JewelText(JewelKind Kind, int Number, Leader? Leader, Override[] Overrides);

/// How many of the notables that count a number turns into something wanted, and how many different ones of those.
record NumberFound(int Number, int Hits, int Different);

/// Works out what timeless jewels do to the passive tree, the way the game does: the number on the jewel and the socket decide, by
/// way of a random number generator, what each notable becomes. Nothing is asked of any site for it.
/// The method is public knowledge; the tree, the names and the texts come from Path of Building. See tools/build_timeless.py.
partial class Timeless
{
    public string Tree { get; }
    public JewelKind[] Kinds { get; }
    public JewelSocket[] Sockets { get; }
    public Dictionary<int, Notable> Notables { get; }
    /// For the map: x, y and what it is (0 small, 1 notable, 2 keystone, 3 socket), and which are joined.
    public int[][] Dots { get; }
    public int[][] Links { get; }
    public ClassStart[] Starts { get; }

    private record File(string Tree, JewelKind[] Jewels, JewelSocket[] Sockets, ClassStart[] Starts, Dictionary<int, Notable> Notables, int[][] Dots, int[][] Links);

    private Timeless(File f) => (Tree, Kinds, Sockets, Starts, Notables, Dots, Links) = (f.Tree, f.Jewels, f.Sockets, f.Starts, f.Notables, f.Dots, f.Links);

    public static Timeless Load(string path)
    {
        using var stream = System.IO.File.OpenRead(path);
        return new(JsonSerializer.Deserialize<File>(stream, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? throw new InvalidDataException("data/timeless.json is empty"));
    }

    [GeneratedRegex(@"(?<number>\d+)(?:\([^)]*\))? (?:songworthy deeds by the line of|souls in tribute to) (?<leader>\w+)")] private static partial Regex Deeds();
    [GeneratedRegex(@"One Conquered Notable Passive Skill becomes (?<name>[^\r\n(]+)")] private static partial Regex Becomes();

    /// Null when the copied text is of no timeless jewel, or of one that is not identified.
    public JewelText? Read(string copied)
    {
        if (Deeds().Match(copied) is not { Success: true } m || !int.TryParse(m.Groups["number"].Value, out int number)) return null;
        foreach (var kind in Kinds)
            if (kind.Leaders.FirstOrDefault(l => l.Name == m.Groups["leader"].Value) is { } leader && kind.Has(number))
                return new(kind, number, leader, [.. Becomes().Matches(copied).Select(b => kind.Overrides.FirstOrDefault(o => o.Name == b.Groups["name"].Value.Trim())).OfType<Override>()]);
        return null;
    }

    /// The number on the jewel as one of its modifiers has it, such as on an offer.
    public static int? NumberOn(TradeItem item) =>
        (int?)item.Mods.SelectMany(m => m.Lines).FirstOrDefault(l => l.Stat.Ref.Contains("songworthy deeds") || l.Stat.Ref.Contains("the defilement of"))?.Roll?.Value;

    /// How players know a socket: by two of the notables closest to it.
    public string Near(JewelSocket socket) => string.Join(" and ", socket.Near.Select(i => Notables[i]).OrderBy(n => Math.Pow(n.X - socket.X, 2) + Math.Pow(n.Y - socket.Y, 2)).Take(2).Select(n => n.Name));

    // ---- The game's calculation.

    /// What the number comes to in this socket.
    public static uint Hidden(JewelKind kind, int number, JewelSocket socket) => (new Tiny((uint)number, (uint)kind.Kind, 1, (uint)socket.Row, 0).Next() & 0xffff) ^ 0x8000;

    /// Which of the replacements a notable becomes.
    public static int Pick(JewelKind kind, int notable, uint hidden)
    {
        var random = new Tiny((uint)notable, hidden, 12345);
        // Whether it is replaced at all, which it always is.
        random.Below(101);
        uint total = 0;
        int pick = 0;
        for (int i = 0; i < kind.Pool.Length; i++)
        {
            uint weight = (uint)kind.Pool[i].Weight;
            total += weight;
            if (random.Below(total) < weight) pick = i;
        }
        return pick;
    }

    /// Where the jewel's "One Conquered Notable Passive Skill becomes ..." go, by notable, in the order they are on it.
    public static Dictionary<int, Override> Place(JewelSocket socket, uint hidden, Override[] overrides)
    {
        var placed = new Dictionary<int, Override>();
        int count = socket.Order.Length;
        if (overrides.Length == 0 || count == 0) return placed;
        uint sum = overrides[0].Hash + socket.Adds;
        int first = (int)new Tiny(sum, hidden, socket.Word).Below((uint)count);
        placed[socket.Order[first]] = overrides[0];
        if (overrides.Length < 2 || count < 2) return placed;
        int further = count == 2 ? 1 : (int)((overrides[1].Hash + sum) % (uint)(count - 2)) + 1;
        placed[socket.Order[(first + further) % count]] = overrides[1];
        return placed;
    }

    /// What every number does in a socket: for each number, one place for each notable near it.
    private readonly ConcurrentDictionary<(int, int), byte[]> tables = [];

    public byte[] Table(JewelKind kind, JewelSocket socket) => tables.GetOrAdd((kind.Kind, socket.Id), _ =>
    {
        int wide = socket.Near.Length;
        var table = new byte[kind.Count * wide];
        Parallel.For(0, kind.Count, n =>
        {
            uint hidden = Hidden(kind, kind.First + n, socket);
            for (int i = 0; i < wide; i++) table[n * wide + i] = (byte)Pick(kind, socket.Near[i], hidden);
        });
        return table;
    });

    /// The numbers that give the most of what is wanted, best first. `counts` says which of the notables near the socket matter.
    public List<NumberFound> Find(JewelKind kind, JewelSocket socket, Func<int, bool> counts, IReadOnlySet<string> wanted)
    {
        var good = kind.Pool.Select(p => wanted.Contains(p.Name)).ToArray();
        var mine = Enumerable.Range(0, socket.Near.Length).Where(i => counts(socket.Near[i])).ToArray();
        var found = new List<NumberFound>();
        if (!good.Contains(true) || mine.Length == 0) return found;
        var table = Table(kind, socket);
        for (int n = 0; n < kind.Count; n++)
        {
            int hits = 0;
            ulong seen = 0;
            foreach (int i in mine)
                if (table[n * socket.Near.Length + i] is var pick && good[pick]) { hits++; seen |= 1ul << pick; }
            if (hits > 0) found.Add(new(kind.First + n, hits, System.Numerics.BitOperations.PopCount(seen)));
        }
        return [.. found.OrderByDescending(f => f.Hits).ThenByDescending(f => f.Different).ThenBy(f => f.Number)];
    }

    /// TinyMT32, a published random number generator (Saito and Matsumoto), with the small change the game has in it.
    private struct Tiny
    {
        private const uint First = 0x8F7011EE, Second = 0xFC78FF1F, Third = 0x3793FDFF;
        private uint a, b, c, d;

        public Tiny(params ReadOnlySpan<uint> key)
        {
            Span<uint> s = [0, First, Second, Third];
            static uint Mix(uint x, uint by) => (x ^ x >> 27) * by;
            uint r = Mix(s[0] ^ s[1] ^ s[3], 1664525);
            s[1] += r;
            r += (uint)key.Length;
            s[2] += r;
            s[0] = r;
            int i = 1;
            for (int j = 0; j < 7; j++, i = i + 1 & 3)
            {
                r = Mix(s[i] ^ s[i + 1 & 3] ^ s[i + 3 & 3], 1664525);
                s[i + 1 & 3] += r;
                r += (j < key.Length ? key[j] : 0) + (uint)i;
                s[i + 2 & 3] += r;
                s[i] = r;
            }
            for (int j = 0; j < 4; j++, i = i + 1 & 3)
            {
                r = Mix(s[i] + s[i + 1 & 3] + s[i + 3 & 3], 1566083941);
                s[i + 1 & 3] ^= r;
                r -= (uint)i;
                s[i + 2 & 3] ^= r;
                s[i] = r;
            }
            (a, b, c, d) = (s[0], s[1], s[2], s[3]);
            for (int j = 0; j < 8; j++) Step();
        }

        private void Step()
        {
            uint y = d, x = (a & 0x7FFFFFFF) ^ b ^ c;
            y ^= y << 1;
            x ^= x >> 1 ^ y;
            (a, b, c, d) = (b, c, y ^ x << 10, x);
            if ((x & 1) != 0) { b ^= First; c ^= Second; }
        }

        public uint Next()
        {
            Step();
            uint t = a + (c >> 8), v = d ^ t;
            return (t & 1) != 0 ? v ^ Third : v;
        }

        /// Each number below `n` as likely as the next.
        public uint Below(uint n)
        {
            ulong limit = (1UL << 32) - (1UL << 32) % n;
            uint v;
            do v = Next(); while (v >= limit);
            return v % n;
        }
    }
}
