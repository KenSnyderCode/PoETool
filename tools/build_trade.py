"""Makes data/trade.json: how the game's modifier texts, item bases, uniques and currencies are named on the trade site,
and where poe.ninja has the price of everything that is traded by the stack.

The names were collected by Exiled Exchange 2 (MIT licence, see data/trade-LICENSE.txt). Run it again after a game
patch:  python tools/build_trade.py            takes the newest from its GitHub repository
        python tools/build_trade.py folder     uses a folder with its stats.ndjson and items.ndjson
"""
import json, os, sys, time, urllib.parse, urllib.request

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.join(HERE, '..', 'data', 'trade.json')
SOURCE = 'https://raw.githubusercontent.com/Kvan7/Exiled-Exchange-2/master/renderer/public/data/en/'
PRICES = os.path.join(HERE, '..', 'data', 'prices.json')
NINJA = 'https://poe.ninja/poe2/api/economy/exchange/current/overview?'
NINJA_KINDS = ('Currency Fragments Abyss UncutGems LineageSupportGems Essences SoulCores Idols Runes Ritual '
               'Expedition Delirium Breach Verisium Forgemarks').split()
KINDS = {'pseudo', 'explicit', 'implicit', 'fractured', 'enchant', 'rune', 'desecrated', 'crafted', 'skill'}
CATEGORIES = {
    'Body Armour', 'Helmet', 'Gloves', 'Boots', 'Shield', 'Focus', 'Buckler', 'Targe', 'CrestShield', 'Quiver', 'Ring', 'Amulet',
    'Belt', 'Jewel', 'Bow', 'Crossbow', 'Warstaff', 'Staff', 'Wand', 'Sceptre', 'Spear', 'Flail', 'Claw', 'Dagger', 'Talisman',
    'BrequelFruit', 'TowerAugment', 'Map', 'TrapTool', 'One Hand Mace', 'Two Hand Mace', 'One Hand Sword', 'Two Hand Sword', 'One Hand Axe', 'Two Hand Axe',
}
# Only their uniques can be looked up.
UNIQUES_ONLY = {'Charm', 'Flask', 'Relic'}
# The site's names for the kinds of skill gems.
GEMS = {'Active Skill Gem': 'activegem', 'Support Skill Gem': 'supportgem', 'MetaSkillGem': 'metagem'}
# The keys to the trials; others of their kind are traded by the stack or not at all.
TRIAL_KEYS = 'MiscMapItem'
# The dearest three anointment ingredients; an amulet with another one is worth no more for it.
DEAR_OILS = {'9', '11', '12'}


def lines(name):
    if len(sys.argv) > 1:
        text = open(os.path.join(sys.argv[1], name), encoding='utf-8').read()
    else:
        request = urllib.request.Request(SOURCE + name, headers={'User-Agent': 'Mozilla/5.0'})
        text = urllib.request.urlopen(request, timeout=60).read().decode('utf-8')
    return [json.loads(line) for line in text.splitlines() if line.strip()]


def matcher(m):
    out = {'text': m['string']}
    if 'value' in m: out['value'] = m['value']
    if m.get('negate'): out['negate'] = True
    if 'advanced' in m: out['advanced'] = m['advanced']
    if 'oils' in m: out['oils'] = 2 if DEAR_OILS & set(str(m['oils']).split(',')) else 1
    return out


def stat(s):
    ids = {kind: found for kind, found in (s['trade'].get('ids') or {}).items() if kind in KINDS}
    out = {'ref': s['ref'], 'better': s['better'], 'matchers': [matcher(m) for m in s['matchers']], 'ids': ids}
    if s.get('dp'): out['dp'] = True
    if s.get('dp') == 2: out['exact'] = True  # Always two places.
    if s['trade'].get('option'): out['option'] = True
    if s['trade'].get('inverted'): out['inverted'] = True
    return out


stats = []
for entry in lines('stats.ndjson'):
    group = [stat(s) for s in entry.get('stats', [entry])]
    test = entry.get('resolve', {}).get('test') or [None] * len(group)
    kept = [(s, t) for s, t in zip(group, test) if s['ids'] or s['ref'].startswith('Grants Skill')]
    if not kept: continue
    line = {'stats': [s for s, _ in kept]}
    if 'resolve' in entry:
        line['pick'] = entry['resolve']['strat']
        line['test'] = [t for _, t in kept]
    stats.append(line)

bases, currencies, uniques, icons, gems = {}, {}, {}, {}, {}
for item in lines('items.ndjson'):
    if item.get('refName', 'INCOMPLETE') == 'INCOMPLETE': continue
    icon = item.get('icon') if str(item.get('icon')).startswith('https://') else None
    if item['namespace'] == 'UNIQUE':
        same = uniques.setdefault(item['unique']['base'], [])
        # A few have an older spelling as `refName`; the game and the trade site use `name`.
        if any(u['name'] == item['name'] for u in same): continue
        same.append({'name': item['name'], 'icon': icon} | ({'fixed': item['unique']['fixedStats']} if 'fixedStats' in item['unique'] else {}))
        continue
    if icon: icons.setdefault(item['refName'], icon)
    category = item.get('craftable', {}).get('category')
    if item['namespace'] == 'GEM' and category in GEMS:
        # A few names are both a skill and a support.
        kinds = gems.get(item['refName'], '').split()
        gems[item['refName']] = ' '.join(sorted({*kinds, GEMS[category]}))
    if item['namespace'] != 'ITEM': continue
    trial = category == TRIAL_KEYS and (item['refName'].endswith(' Barya') or item['refName'] == 'Inscribed Ultimatum')
    if category in CATEGORIES | UNIQUES_ONLY or trial: bases[item['refName']] = category
    elif category == 'Currency' and 'tradeTag' in item: currencies[item['tradeTag']] = [item['refName'], item['icon']]

# Everything that is traded by the stack: its picture, and which of poe.ninja's lists has it.
league, goods = json.load(open(PRICES, encoding='utf-8'))['league'], {}
for kind in NINJA_KINDS:
    request = urllib.request.Request(NINJA + urllib.parse.urlencode({'league': league, 'type': kind}), headers={'User-Agent': 'PoETool-prices/1.0'})
    listed = json.load(urllib.request.urlopen(request, timeout=30))
    for item in listed['items']: goods.setdefault(item['name'], [icons.get(item['name']), kind])
    time.sleep(0.5)

with open(OUT, 'w', encoding='utf-8', newline='\n') as f:
    f.write('{\n"stats": [\n' + ',\n'.join(json.dumps(s, ensure_ascii=False, separators=(',', ':')) for s in stats) + '\n],\n"bases": '
            + json.dumps(bases, ensure_ascii=False, separators=(',', ':')) + ',\n"currencies": ' + json.dumps(currencies, ensure_ascii=False, separators=(',', ':'))
            + ',\n"uniques": ' + json.dumps(uniques, ensure_ascii=False, separators=(',', ':')) + ',\n"gems": ' + json.dumps(gems, ensure_ascii=False, separators=(',', ':')) + ',\n"goods": ' + json.dumps(goods, ensure_ascii=False, separators=(',', ':')) + '\n}\n')
print(len(stats), 'texts,', len(bases), 'bases,', len(currencies), 'currencies,', sum(map(len, uniques.values())), 'uniques,', len(gems), 'gems,', len(goods), 'goods,', os.path.getsize(OUT) // 1024, 'KB')
