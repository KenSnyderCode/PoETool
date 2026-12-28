"""Builds data/weights.json: the modifiers each kind of item can roll, with their weights.

    python tools/build_weights.py [cache folder]

Weights come from, in this order:
  1. poe2db. It shows a numeric 1 where it does not know a weight.
  2. Craft of Exile, for the same item, family and level (also 1 where unknown).
  3. The same modifier on similar items, then on any item.
poe2db and Craft of Exile agree on over 99% of the weights they both have, so only 3 is marked
"est", shown with a * in the game. A modifier with no weight anywhere gets
weight 0 and "unknown". Wands and staves are split by base with RePoE's data, because a fire wand
can't roll cold damage.

Not included, since nobody publishes weights for them: waystones, tablets, relics and Time-Lost jewels.
With a cache folder, downloads are kept there and used again.
"""
import collections, html, json, re, sys, time, urllib.request
from pathlib import Path

ATTRIBUTES = {"str": "STR", "dex": "DEX", "int": "INT", "str_dex": "STR/DEX", "str_int": "STR/INT", "dex_int": "DEX/INT"}
ONE_HAND = ["One_Hand_Maces", "Spears", "Daggers"]
TWO_HAND = ["Two_Hand_Maces", "Quarterstaves", "Talismans"]
# poe2db page: (Craft of Exile base, similar pages to borrow from)
PAGES = {
    "Rings": ("Ring", []), "Amulets": ("Amulet", []), "Belts": ("Belt", []),
    "Quivers": ("Quiver", []), "Foci": ("Focus", []), "Sceptres": ("Sceptre", []),
    "Bows": ("Bow", []), "Crossbows": ("Crossbow", []), "Quarterstaves": ("Warstaff", []),
    "Spears": ("Spear", []), "Daggers": ("Dagger", []), "Talismans": ("Talisman", []),
    "One_Hand_Maces": ("One Hand Mace", ["Two_Hand_Maces"]), "Two_Hand_Maces": ("Two Hand Mace", ["One_Hand_Maces"]),
    "One_Hand_Swords": ("One Hand Sword", ONE_HAND), "One_Hand_Axes": ("One Hand Axe", ONE_HAND),
    "Two_Hand_Swords": ("Two Hand Sword", TWO_HAND), "Two_Hand_Axes": ("Two Hand Axe", TWO_HAND),
    "Flails": ("Flail", ONE_HAND), "Claws": ("Claw", ONE_HAND), "Traps": (None, ONE_HAND),
    "Bucklers": ("Shield (DEX)", []), "Tower_Shields": ("Shield (STR)", ["Bucklers"]),
    "Targes": ("Shield (STR/DEX)", ["Bucklers"]), "Crest_Shields": ("Shield (STR/INT)", ["Bucklers"]),
    "Life_Flasks": ("Life Flask", []), "Mana_Flasks": ("Mana Flask", ["Life_Flasks"]), "Charms": ("Charm", []),
    "Ruby": ("Ruby", []), "Emerald": ("Emerald", []), "Sapphire": ("Sapphire", []),
    "Diamond": (None, ["Ruby", "Emerald", "Sapphire"]),
    "Wands": ("Wand", ["Staves"]), "Staves": ("Staff", ["Wands"]),
    "Body_Armours_str_dex_int": ("Grasping Mail", ["Body_Armours_str_dex", "Body_Armours_str_int", "Body_Armours_dex_int"]),
}
for kind, name in (("Boots", "Boots"), ("Gloves", "Gloves"), ("Helmets", "Helmet"), ("Body_Armours", "Body Armour")):
    for page, label in ATTRIBUTES.items():
        PAGES[f"{kind}_{page}"] = (f"{name} ({label})", [])
SPLIT_BY_BASE = {"Wands": ("Wand", "Wand"), "Staves": ("Staff", "Staff")}  # page: (RePoE class, Craft of Exile word)

SIDES = {"1": "prefix", "2": "suffix"}
OUT = Path(__file__).resolve().parent.parent / "data" / "weights.json"
CACHE = Path(sys.argv[1]) if len(sys.argv) > 1 else None


def get(url, name):
    if CACHE and (CACHE / name).exists():
        return (CACHE / name).read_text(encoding="utf-8")
    req = urllib.request.Request(url, headers={"User-Agent": "Mozilla/5.0 (mod data build script)"})
    with urllib.request.urlopen(req, timeout=120) as r:
        text = r.read().decode("utf-8")
    if CACHE:
        CACHE.mkdir(parents=True, exist_ok=True)
        (CACHE / name).write_text(text, encoding="utf-8")
    time.sleep(0.6)
    return text


def poe2db(page):
    text = get(f"https://poe2db.tw/us/{page}", f"{page}.html")
    start = text.index("ModsView({") + len("ModsView(")
    mods = []
    for m in json.JSONDecoder().raw_decode(text[start:])[0]["normal"]:
        side = SIDES.get(str(m["ModGenerationTypeID"]))
        if not side:
            continue
        lines = [html.unescape(re.sub(r"<[^>]+>", "", x)).replace("\u2014", "-").strip() for x in re.split(r"<br\s*/?>", m["str"])]
        mods.append({"name": m["Name"], "side": side, "family": m["ModFamilyList"][0], "level": int(m["Level"]),
                     "weight": int(m["DropChance"]) if isinstance(m["DropChance"], str) else None,
                     "lines": [x for x in lines if x and not x.startswith("local jewel effect")]})
    if len(mods) < 40:
        raise SystemExit(f"{page}: only {len(mods)} mods, did the page layout change?")
    return mods


def craft_of_exile():
    """{base name: {(side, family, level): weight}}, without the 1s that mean unknown."""
    page = get("https://www.craftofexile.com/?game=poe2", "coe.html")
    path = re.search(r'src="(json/poe2/main/poec_data\.json[^"]*)"', page).group(1)
    text = get("https://www.craftofexile.com/" + path, "coe.js")
    data = json.JSONDecoder().raw_decode(text[text.index("{"):])[0]
    names = {b["id_base"]: b["name_base"] for b in data["bases"]["seq"]}
    weights = {name: {} for name in names.values()}
    for m in data["modifiers"]["seq"]:
        if m["id_mgroup"] != "1" or m["affix"] not in SIDES.values():
            continue
        for base, tiers in data["tiers"].get(m["id_modifier"], {}).items():
            for t in tiers:
                for family in json.loads(m["modgroups"] or "[]"):
                    if int(t["weighting"]) > 1:
                        weights[names[base]][m["affix"], family, int(t["ilvl"])] = int(t["weighting"])
    return weights


def pools_by_base(item_class):
    """[(base names, {(name, side, level)})]: bases of a class that roll the same modifiers."""
    bases = json.loads(get("https://repoe-fork.github.io/poe2/base_items.json", "repoe_bases.json"))
    mods = json.loads(get("https://repoe-fork.github.io/poe2/mods.json", "repoe_mods.json"))
    mods = [m for m in mods.values() if m["domain"] == "item" and m["generation_type"] in SIDES.values()]
    pools = collections.defaultdict(list)
    for b in bases.values():
        if b["item_class"] != item_class or b.get("release_state") == "unreleased":
            continue
        tags, pool = set(b["tags"]), set()
        for m in mods:
            # The first tag the base has decides.
            weight = next((w["weight"] for w in m["spawn_weights"] if w["tag"] in tags), 0)
            if weight:
                pool.add((m["name"], m["generation_type"], m["required_level"]))
        pools[frozenset(pool)].append(b["name"])
    return [(names, pool) for pool, names in pools.items() if pool]


def key(m):
    return m["side"], m["family"], m["level"]


def main():
    coe = craft_of_exile()
    pages = {page: poe2db(page) for page in PAGES}
    sources = {page: PAGES[page] for page in PAGES}
    bases = {}
    for page, (item_class, word) in SPLIT_BY_BASE.items():
        for names, pool in pools_by_base(item_class):
            mods = [dict(m) for m in pages[page] if (m["name"], m["side"], m["level"]) in pool]
            if len(mods) == len(pages[page]):
                continue  # Rolls everything: the page itself.
            # Craft of Exile's name for this kind ("Fire Wand") is the one with the closest pool.
            keys = {key(m) for m in mods}
            kind = max((n for n in coe if n.endswith(" " + word)), key=lambda n: len(keys & coe[n].keys()) - len(coe[n].keys() - keys))
            name = f"{page}:{kind}"
            # Some kinds have two pools; keep them apart.
            while name in pages:
                name += "'"
            print(f"{name}: {len(mods)} tiers for {', '.join(names)}")
            pages[name], sources[name] = mods, (kind, [page])
            bases.update({n: name for n in names})

    # What poe2db and Craft of Exile know, before borrowing.
    known, everywhere = {}, collections.defaultdict(collections.Counter)
    for page, mods in pages.items():
        known[page] = {}
        for m in mods:
            weight = m["weight"] if m["weight"] is not None else coe.get(sources[page][0], {}).get(key(m))
            if weight is not None:
                known[page][key(m)] = weight
                everywhere[key(m)][weight] += 1

    out = {}
    for page, mods in pages.items():
        count, result = collections.Counter(), []
        for m in mods:
            weight, k = m["weight"], key(m)
            entry = {"side": m["side"], "family": m["family"], "level": m["level"], "lines": m["lines"]}
            if weight is None:
                weight = known[page].get(k)
                source = "Craft of Exile"
                if weight is None:
                    entry["est"] = True
                    source = "similar items"
                    weight = next((known[p][k] for p in sources[page][1] if k in known[p]), None)
                if weight is None and everywhere[k]:
                    source = "other items"
                    weight = everywhere[k].most_common(1)[0][0]
                if weight is None:
                    source, weight, entry["unknown"] = "nowhere", 0, True
                count[source] += 1
            entry["weight"] = weight
            result.append(entry)
        out[page] = result
        print(f"{page}: {len(mods)} tiers" + "".join(f", {n} from {s}" for s, n in count.items()))
    OUT.write_text(json.dumps({"pages": out, "bases": bases}, indent=0, ensure_ascii=False), encoding="utf-8")
    print("wrote", OUT, OUT.stat().st_size // 1024, "KB")


if __name__ == "__main__":
    main()
