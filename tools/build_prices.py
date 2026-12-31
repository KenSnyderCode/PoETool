"""Writes data/prices.json: what currency and uniques are worth today, for the loot filter.

python tools/build_prices.py [--if-old]     --if-old: only when the file is more than 20 hours old

Nobody publishes prices of normal bases, so those are a list kept by hand in data/bases.json, which is put in as it is.
Prices come from poe.ninja's public PoE2 economy API, for the current trade league, in Exalted Orbs.
"""
import datetime
import json
import pathlib
import sys
import time
import urllib.parse
import urllib.request

API = "https://poe.ninja/poe2/api/economy/"
OUT = pathlib.Path(__file__).resolve().parent.parent / "data" / "prices.json"
EXCHANGE = ("Currency Fragments Abyss UncutGems LineageSupportGems Essences SoulCores Idols Runes Ritual "
            "Expedition Delirium Breach Verisium Forgemarks").split()
UNIQUES = ("UniqueWeapons UniqueArmours UniqueAccessories UniqueFlasks UniqueCharms UniqueJewels "
           "UniqueSanctumRelics UniqueTablets").split()


def get(path, **query):
    url = API + path + ("?" + urllib.parse.urlencode(query) if query else "")
    request = urllib.request.Request(url, headers={"User-Agent": "PoETool-prices/1.0"})
    for attempt in range(3):
        try:
            with urllib.request.urlopen(request, timeout=30) as answer:
                return json.load(answer)
        except OSError:
            if attempt == 2:
                raise
            time.sleep(5)


def main():
    now = datetime.datetime.now(datetime.timezone.utc)
    if "--if-old" in sys.argv and OUT.exists():
        made = datetime.datetime.fromisoformat(json.loads(OUT.read_text(encoding="utf-8"))["date"])
        if now - made < datetime.timedelta(hours=20):
            return

    leagues = get("leagues")
    leagues = leagues if isinstance(leagues, list) else next(v for v in leagues.values() if isinstance(v, list))
    league = leagues[0]
    league = league if isinstance(league, str) else league.get("name") or league["id"]

    items, uniques, divine = {}, {}, 0
    for kind in EXCHANGE:
        data = get("exchange/current/overview", league=league, type=kind)
        rate = data["core"]["rates"]["exalted"]
        divine = divine or rate
        names = {i["id"]: i["name"] for i in data["core"]["items"] + data["items"]}
        for line in data["lines"]:
            value = line.get("primaryValue") or 0
            if value > 0 and line["id"] in names:
                traded = (line.get("volumePrimaryValue") or 0) / value
                items[names[line["id"]]] = [float(f"{value * rate:.4g}"), round(traded)]
        time.sleep(0.5)
    for kind in UNIQUES:
        data = get("stash/current/item/overview", league=league, type=kind)
        rate = data["core"]["rates"]["exalted"]
        for line in data["lines"]:
            if line.get("primaryValue") and line.get("baseType"):
                uniques.setdefault(line["baseType"], []).append(
                    [line["name"], float(f"{line['primaryValue'] * rate:.4g}"), line.get("listingCount") or 0])
        time.sleep(0.5)

    # The same tablet is worth something else as a normal, magic or rare one, whatever its modifiers.
    tablets = {}
    data = get("stash/current/item/overview", league=league, type="PrecursorTablets")
    rate = data["core"]["rates"]["exalted"]
    for line in data["lines"]:
        if line.get("primaryValue") and line.get("baseType") and line.get("variant") in ("Normal", "Magic", "Rare"):
            tablets.setdefault(line["baseType"], {})[line["variant"]] = [float(f"{line['primaryValue'] * rate:.4g}"), line.get("listingCount") or 0]

    bases = json.loads((OUT.parent / "bases.json").read_text(encoding="utf-8"))
    # A half-empty answer must not replace a good file.
    if len(items) < 300 or len(uniques) < 200:
        sys.exit(f"Too few prices: {len(items)} items, {len(uniques)} unique bases. Kept the old file.")
    text = json.dumps({"league": league, "date": now.isoformat(timespec="seconds"), "divine": round(divine, 1),
                       "bases": {k: v for k, v in bases.items() if k != "about"},
                       "items": dict(sorted(items.items())), "uniques": dict(sorted(uniques.items())), "tablets": dict(sorted(tablets.items()))},
                      ensure_ascii=False, separators=(",", ":"))
    OUT.write_text(text, encoding="utf-8")
    print(f"{league}: {len(items)} items, {len(uniques)} unique bases, {len(tablets)} tablets, 1 divine = {divine:.0f} exalted")


main()
