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


before, after = blocks(old), blocks(new)
count = lambda bs: {(t, n) for _, t, _, c in bs for l in c if l.startswith("BaseType ==") for n in names(l)}
if count(before) != count(after):
    problems.append(f"items lost or new: {sorted(count(before) ^ count(after))[:10]}")


def first(bs, item, unique):
    """The block a single dropped item ends up in, in an endgame area. Class is not known here, so it is ignored."""
    for shown, kind, tier, conditions in bs:
        fits = True
        for c in conditions:
            if c.startswith("BaseType =="):
                fits &= item in names(c)
            elif c.startswith("BaseType"):
                fits &= any(n in item for n in names(c))
            elif c.startswith("Rarity"):
                fits &= unique and "Unique" in c and "!" not in c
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
print("Exalted Orb:", first(before, "Exalted Orb", False), "->", first(after, "Exalted Orb", False))
for item in ("Heavy Belt", "Utility Belt", "Silk Robe", "Ring"):
    print(f"Unique {item}:", first(before, item, True), "->", first(after, item, True))
print("Values per tier:", {t: (min(v), max(v), len(v)) for t, v in tiers.items()})
print("Worth 1 exalted or more but hidden:", sorted(hidden, reverse=True))
print(f"{off} lines switched off, {len(problems)} problems")
print("\n".join("WRONG: " + p for p in problems))
sys.exit(bool(problems))
