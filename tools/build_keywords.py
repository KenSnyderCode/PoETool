"""Writes data/keywords.json: what the game says about the underlined words on an item.

python tools/build_keywords.py

From RePoE's copy of the game's own texts. "terms": for each keyword its title and its explanation, where [Id|word] is a link to
another one. "words": which keyword a word on an item belongs to. Run it again after a patch.
"""
import collections
import json
import pathlib
import re
import urllib.request

SITE = "https://repoe-fork.github.io/poe2/"
OUT = pathlib.Path(__file__).resolve().parent.parent / "data" / "keywords.json"
LINK = re.compile(r"\[([^\[\]|]+)(?:\|([^\[\]]*))?\]")
# Short forms on items that no modifier has.
MORE = {"Str": "Strength", "Dex": "Dexterity", "Int": "Intelligence", "Evasion Rating": "Evasion"}


def get(name):
    request = urllib.request.Request(SITE + name, headers={"User-Agent": "PoETool/1.0"})
    with urllib.request.urlopen(request, timeout=120) as answer:
        return json.load(answer)


def plain(text):
    """Without colours and fonts: <rgb(1,2,3)>{text} is text."""
    text = text.replace("\r\n", "\n")
    while (less := re.sub(r"<[^<>]*>", "", text)) != text:
        text = less
    return re.sub(r"\n{3,}", "\n\n", text.replace("{", "").replace("}", "")).strip()


def main():
    known = {i: (v["term"].strip(), plain(v["definition"])) for i, v in get("keywords.min.json").items()}
    known = {i: v for i, v in known.items() if v[0] and v[1] and "DNT" not in v[0]}

    def link(match):
        shown = match[2] or match[1]
        return f"[{match[1]}|{shown}]" if match[1] in known else shown

    terms = {i: [term, LINK.sub(link, text)] for i, (term, text) in known.items()}
    seen = collections.defaultdict(collections.Counter)
    for mod in get("mods.min.json").values():
        for i, shown in LINK.findall(mod.get("text") or ""):
            if i in terms:
                seen[shown or i][i] += 1
    for i, shown in LINK.findall(json.dumps(get("stat_translations/stat_descriptions.min.json"), ensure_ascii=False)):
        if i in terms:
            seen[shown or i][i] += 1
    words = {shown: ids.most_common(1)[0][0] for shown, ids in seen.items() if len(shown) > 1}
    for i, (term, _) in terms.items():
        words.setdefault(term, i)
        if term.endswith("s"):
            words.setdefault(term[:-1], i)
    for shown, i in MORE.items():
        words.setdefault(shown, i)
    OUT.write_text(json.dumps({"terms": terms, "words": dict(sorted(words.items()))}, ensure_ascii=False, separators=(",", ":")), encoding="utf-8")
    print(len(terms), "keywords,", len(words), "words,", OUT.stat().st_size, "bytes")
    print("odd:", [i for i, (_, text) in terms.items() if re.search(r"[<>{}]", text)][:20])


main()
