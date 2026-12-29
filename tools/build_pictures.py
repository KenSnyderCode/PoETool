"""Writes data/pictures.bin: what every item with a market price looks like in the game's grid, for the prices at a ritual.

python tools/build_pictures.py folder       folder: keeps the downloaded pictures; needs Pillow

Each picture is made very small, 12 dots for a cell. The file is gzip: for each picture a byte that is 1 for uniques, its
width and height in cells, the length of its names (2 bytes), the names with | between them, and four bytes for each dot:
red, green and blue as they are on black, and how much of what is behind it a dot covers. Run it again when a league brings new items.
"""
import concurrent.futures
import gzip
import hashlib
import io
import json
import pathlib
import sys
import time
import urllib.parse
import urllib.request

from PIL import Image

DATA = pathlib.Path(__file__).resolve().parent.parent / "data"
KEPT = pathlib.Path(sys.argv[1])
API = "https://poe.ninja/poe2/api/economy/"
EXCHANGE = ("Currency Fragments Abyss UncutGems LineageSupportGems Essences SoulCores Idols Runes Ritual "
            "Expedition Delirium Breach Verisium Forgemarks").split()
UNIQUES = ("UniqueWeapons UniqueArmours UniqueAccessories UniqueFlasks UniqueCharms UniqueJewels "
           "UniqueSanctumRelics UniqueTablets").split()
DOTS = 12


def fetch(url):
    request = urllib.request.Request(url, headers={"User-Agent": "PoETool-prices/1.0"})
    with urllib.request.urlopen(request, timeout=30) as answer:
        return answer.read()


def listed(path, league, kind):
    time.sleep(0.5)
    return json.loads(fetch(API + path + "?" + urllib.parse.urlencode({"league": league, "type": kind})))


def picture(url):
    path = KEPT / (hashlib.md5(url.encode()).hexdigest()[:12] + ".png")
    if not path.exists():
        path.write_bytes(fetch(url))
    return Image.open(io.BytesIO(path.read_bytes())).convert("RGBA")


def main():
    KEPT.mkdir(parents=True, exist_ok=True)
    trade = json.loads((DATA / "trade.json").read_text(encoding="utf-8"))
    league = json.loads((DATA / "prices.json").read_text(encoding="utf-8"))["league"]
    goods = {name: icon for name, (icon, _) in trade["goods"].items() if icon}
    uniques = {}
    for kinds in trade["uniques"].values():
        for unique in kinds:
            if unique["icon"]:
                uniques.setdefault(unique["name"], unique["icon"])
    for kind in UNIQUES:
        for line in listed("stash/current/item/overview", league, kind)["lines"]:
            if line.get("icon"):
                uniques.setdefault(line["name"], line["icon"])
    for kind in EXCHANGE:
        for item in listed("exchange/current/overview", league, kind)["items"]:
            if item.get("image"):
                goods.setdefault(item["name"], item["image"])

    names = {}
    for unique, known in enumerate((goods, uniques)):
        for name, url in known.items():
            names.setdefault((url, unique), []).append(name)
    with concurrent.futures.ThreadPoolExecutor(6) as pool:
        pictures = list(pool.map(picture, [url for url, _ in names]))

    out = io.BytesIO()
    for ((_, unique), called), image in zip(names.items(), pictures):
        # The site's pictures of uniques have 47 pixels for a cell; all else takes one cell.
        wide, high = (max(1, round(image.width / 47)), max(1, round(image.height / 47))) if unique else (1, 1)
        whole = image.convert("RGBa").resize((wide * DOTS, high * DOTS), Image.Resampling.BOX if image.width >= wide * DOTS * 3 else Image.Resampling.LANCZOS)
        text = "|".join(sorted(called)).encode()
        out.write(bytes([unique, wide, high]) + len(text).to_bytes(2, "little") + text)
        out.write(whole.tobytes())
    packed = gzip.compress(out.getvalue(), 9, mtime=0)
    (DATA / "pictures.bin").write_bytes(packed)
    print(len(pictures), "pictures,", len(packed) // 1024, "KB")


main()
