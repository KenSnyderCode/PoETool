"""python tests/check_filter.py original.filter made.filter [10]

Checks a filter made by PoETool against the one it came from: only item lists and switched-off blocks differ,
no item is lost or new, and the first block that matches each priced item is the one its price asks for. With a number: every unique worth less is hidden, and no other is hidden by it.
"""
import collections
import json
import pathlib
import re
import sys

read = lambda p: open(p, encoding="utf-8").read().replace("\r\n", "\n").split("\n")
least = float(sys.argv[3]) if len(sys.argv) > 3 else 0
old, new = read(sys.argv[1]), read(sys.argv[2])[4:]
problems = []
names = lambda line: re.findall(r'"([^"]+)"', line)

# What the new league drops looks and sounds like ordinary currency of the same tier. The original is changed the same way
# here, so the comparison further down finds any other difference. Stacks of Verisium go by price, and what is left is quiet.
is_look = lambda line: re.match(r"\t(Set|Play|Minimap|Custom|Disable|Enable)", line)


def block_at(lines, i):
    return lines[i:next(j for j in range(i, len(lines)) if not lines[j].strip())]


looks = {}
for i, line in enumerate(old):
    if t := re.match(r"(Show|Hide)\b.*\$type->currency \$tier->(\S+)", line):
        looks[t[2]] = [l for l in block_at(old, i) if is_look(l)]
i = 0
while i < len(old):
    if t := re.match(r"Show\b.*\$type->(\S+) \$tier->\S+ !xeno_([a-e])$", old[i]):
        block = block_at(old, i)
        old[i:i + len(block)] = [l for l in block if not is_look(l)] + looks["e" if t[1] == "verisium" else t[2]]
    i += 1
if any("!xeno_" in l and l.startswith("Show") and "SetBackgroundColor 28 55 135 255" in "".join(block_at(new, i)) for i, l in enumerate(new)):
    problems.append("something still has the blue look")

# The blocks for valuable normal bases: switched on with a list of names. Checked, then put back as they were.
known, base_blocks, i = {n for line in old for n in names(line)}, {}, 0
while i < len(new):
    if re.match(r"Show\b.*\$type->endgame->normalcraft->economy ", new[i]) and "#" + new[i] in old:
        end = next(j for j in range(i, len(new)) if not new[j].strip())
        block = new[i:end]
        listed = [line for line in block if line.startswith("\tBaseType == ")]
        level = next(line for line in block if "ItemLevel" in line).split()[-1]
        if len(listed) != 1 or not names(listed[0]) or set(names(listed[0])) - known or "\tRarity Normal" not in block:
            problems.append(f"bad block for normal bases: {new[i]}")
        base_blocks[level + (" loud" if "group1t1" in new[i] or "group2t1" in new[i] else "")] = sorted(n for l in listed for n in names(l))
        new[i:end] = ["#" + line for line in block if line not in listed]
    i += 1
# The blocks for stacks: each a copy of a block of the original with a stack size and other names. Taken out here, and
# tried further down. The splinters have such blocks in the original too, which go back in its place.
whole, stacks, i = list(new), 0, 0
while i < len(new):
    if re.match(r"(Show|Hide)\b.* stack\d+$", new[i]):
        end = next(j for j in range(i, len(new)) if not new[j].strip())
        head, body = new[i].rsplit(" ", 1)[0], new[i + 1:end]
        size, start = int(new[i].rsplit("stack", 1)[1]), old.index(head) if head in old else old.index("#" + head) if "#" + head in old else -1
        like = old[start + 1:next(j for j in range(start, len(old)) if not old[j].strip())] if start >= 0 else []
        like = [l.lstrip("#") for l in like]
        if "$type->verisium " in head:
            start, like = 0, looks[head[-1]]
        plain = lambda ls: [l for l in ls if "StackSize" not in l and "BaseType" not in l]
        listed = [n for l in body if l.startswith("\tBaseType == ") for n in names(l)]
        if start < 0 or plain(body) != plain(like) or body[0] != f"\tStackSize >= {size}" or sum("StackSize" in l for l in body) != 1 or not listed or set(listed) - known:
            problems.append(f"bad block for stacks: {new[i]}")
        stacks += 1
        new[i:end + 1] = [head, *like, ""] if "->splinter " in head and head not in new[:i] else []
        continue
    i += 1
# Lineage gems worth an exalted or less: hidden by a block of their own, in the filters that hide such currency.
prices = json.loads((pathlib.Path(__file__).parent.parent / "data" / "prices.json").read_text(encoding="utf-8"))
gems, strict = [], any(re.match(r"Hide\b.*\$type->currency \$tier->e\b", l) for l in old)
if any("$type->gems->lineage $tier->cheap" in l for l in new):
    i = next(i for i, l in enumerate(new) if "$type->gems->lineage $tier->cheap" in l)
    gems = names(new[i + 2])
    if not new[i].startswith("Hide") or new[i + 3].strip() or not set(gems) <= known:
        problems.append("bad block for cheap gems")
    del new[i:i + 4]
lineage = {n: t for i, l in enumerate(old) if (m := re.match(r"Show\b.*\$type->gems->lineage \$tier->(\w+)", l)) for t in [m[1]] for n in names(old[i + 2])}
due = {n for n, t in lineage.items() if strict and n in prices["items"] and prices["items"][n][0] <= 1 and prices["items"][n][1] >= (3 if t == "c" else 20)}
if set(gems) != due:
    problems.append(f"cheap gems hidden: {sorted(gems)}, should be {sorted(due)}")
print("Lineage gems hidden:", sorted(gems), "of", len(lineage))
print(stacks, "blocks for stacks,", len(whole), "lines")
if len(old) != len(new):
    sys.exit(f"WRONG: {len(old)} lines became {len(new)}")

off = 0
for number, (a, b) in enumerate(zip(old, new), 1):
    if a == b:
        continue
    if b == "#" + a:
        off += 1
    elif least and "$type->uniques $tier->hideable" in a and b == "Hide" + a[4:]:
        pass
    elif not (a.lstrip().startswith("BaseType == ") and b.lstrip().startswith("BaseType == ") and names(b)):
        problems.append(f"line {number} changed: {a!r} -> {b!r}")


def blocks(lines):
    """(shown, type, tier, conditions) of every active block, in order."""
    found = []
    for line in lines:
        if re.match(r"(Show|Hide)\b", line):
            t = re.search(r"\$type->(\S+) \$tier->(\S+)", line)
            found.append((line.startswith("Show"), t and t[1], t and t[2], []))
        elif line[:1] in "\t " and line.strip() and found and not re.match(r"\s+(#|Set|Play|Minimap|Custom|Disable|Enable)", line):
            found[-1][3].append(line.strip())
    return found


before, after, real = blocks(old), blocks(new), blocks(whole)
count = lambda bs: {(t, n) for _, t, _, c in bs for l in c if l.startswith("BaseType ==") for n in names(l)}
if count(before) - {("gems->lineage", g) for g in gems} != count(after):
    problems.append(f"items lost or new: {sorted(count(before) ^ count(after))[:10]}")


def first(bs, item, unique, stack=1):
    """The block a dropped item, or a stack of it, ends up in, in an endgame area. Class is not known here, so it is ignored."""
    for shown, kind, tier, conditions in bs:
        fits = True
        for c in conditions:
            if c.startswith("BaseType =="):
                fits &= item in names(c)
            elif c.startswith("BaseType"):
                fits &= any(n in item for n in names(c))
            elif c.startswith("Rarity"):
                fits &= unique and "Unique" in c and "!" not in c
            elif c.startswith("StackSize >= "):
                fits &= stack >= int(c.split()[-1])
            elif not c.startswith("Class"):
                fits = False
        if fits and any(c.startswith("BaseType") for c in conditions):
            return shown, kind, tier
    return None


prices = json.loads((pathlib.Path(__file__).parent.parent / "data" / "prices.json").read_text(encoding="utf-8"))
wanted = {k: sorted(v) for k, v in prices.get("bases", {}).items()}
if base_blocks != wanted:
    problems.append(f"normal bases differ from the list: {base_blocks}")
print("Normal bases:", {k: len(v) for k, v in base_blocks.items()})
hidden, tiers = [], collections.defaultdict(list)
for item, (value, trades) in prices["items"].items():
    where = first(after, item, False)
    if where:
        tiers[where[2]].append(value)
        if not where[0] and value >= 1 and where[1] != "gems->uncut":  # Those go by gem level, which is not modelled here.
            hidden.append((value, trades, item, where[1:]))
if least:
    if any(kind == "uniques" and tier == "loreweaverecipe" for _, kind, tier, _ in after):
        problems.append("the recipe block still shows every unique ring")
    # NeverSink's strictest filter hides more uniques by itself.
    shows_t3 = any(shown and kind == "uniques" and tier == "t3" for shown, kind, tier, _ in after)
    counts = collections.Counter()
    for base, uniques in prices["uniques"].items():
        where, best = first(after, base, True), max(u[1] for u in uniques)
        if not where or where[1] != "uniques":
            counts["not in the filter by name"] += 1
            continue
        counts["shown" if where[0] else "hidden"] += 1
        if where[0] and best < least:
            problems.append(f"unique {base} is worth {best} at most but shows: {where}")
        if not where[0] and best >= least and (shows_t3 or where[2] == "hideable"):
            problems.append(f"unique {base} can be worth {best} but is hidden: {where}")
    print("Uniques:", dict(counts))
# A larger stack is never quieter than a smaller one, and gets what one thing of that price would.
divine = prices["divine"]
best = [0.1, 0.2, 0.3, 0.5, 0.75, 1, 1][int(pathlib.Path(sys.argv[1]).name[0])]
top = max(divine * best, 10)
steps = [top, max(top * 0.11, 5), max(top * 0.037, 3), 2, 1]
ladder = "sabcd"
tried = 0
for item, (value, trades) in prices["items"].items():
    where = first(real, item, False)
    if trades < 20 or not where or not where[1] or where[1].startswith("gems") or where[2] not in ("s", "a", "b", "c", "d", "e", "supplylow", "supplymagic", "supplieslow", "exhide", "t3", "t4", "t5", "t2", "t1"):
        continue
    rank = lambda w: 9 if not w[0] else int(w[2][1]) if w[2][0] == "t" else ladder.find(w[2]) if w[2] in ladder else 8
    last = rank(where)
    for n in (1, 2, 3, 4, 5, 6, 8, 10, 15, 20, 30, 50, 131, 400):
        now = first(real, item, False, n)
        tried += 1
        if rank(now) > last:
            problems.append(f"{n} {item} is quieter than fewer: {now}")
        last = rank(now)
        has = [t for t in range(5) if any(b[0] and b[1] == now[1] and b[2] == ladder[t] for b in after)]
        due = 0 if item == "Divine Orb" else next((t for t in range(5) if value * n >= steps[t]), None)
        if n > 1 and n <= 50 and due is not None and "Splinter" != item.split()[-1] and any(t >= due for t in has) and last > min(t for t in has if t >= due):
            problems.append(f"{n} {item}, worth {value * n:.4g}, is only {now}")
        if due == 0 and n <= 50 and last != 0:
            problems.append(f"{n} {item}, worth {value * n:.4g}, does not get the best sound: {now}")
        if item.split()[-1] == "Splinter" and last != (5 if due is None else due):
            problems.append(f"{n} {item}, worth {value * n:.4g}, is {now}")
verisium, seen = prices["items"]["Verisium"][0], {}
shown_looks = {b[2] for b in before if b[0] and b[1] == "currency"}
for n in (1, 10, 30, 53, 54, 107, 108, 150, 500, 1000, 3000, 10000, 20000, 60000):
    due, now = next((t for t in range(5) if verisium * n >= steps[t] and steps[t] / verisium <= 5000), None), first(real, "Verisium", False, n)
    seen[n] = now[2]
    if (now[2] in ladder) != (due is not None and ladder[due] in shown_looks) or (now[2] in ladder and now[2] != ladder[due]):
        problems.append(f"{n} Verisium, worth {verisium * n:.4g}, is {now}")
    if first(before, "Verisium", False, n)[0] and not now[0]:
        problems.append(f"{n} Verisium is hidden now")
print("Verisium:", seen)
if any(int(l.split()[-1]) > 5000 for l in whole if l.startswith("\tStackSize >= ")):
    problems.append("a stack size larger than any in the original")
print(tried, "stacks tried. Simulacrum Splinter:", {n: first(real, "Simulacrum Splinter", False, n)[2] for n in (1, 2, 5, 10, 11, 40)})
print("Exalted Orb:", first(before, "Exalted Orb", False), "->", first(after, "Exalted Orb", False))
for item in ("Heavy Belt", "Utility Belt", "Silk Robe", "Ring"):
    print(f"Unique {item}:", first(before, item, True), "->", first(after, item, True))
print("Values per tier:", {t: (min(v), max(v), len(v)) for t, v in tiers.items()})
print("Worth 1 exalted or more but hidden:", sorted(hidden, reverse=True))
print(f"{off} lines switched off, {len(problems)} problems")
print("\n".join("WRONG: " + p for p in problems))
sys.exit(bool(problems))
