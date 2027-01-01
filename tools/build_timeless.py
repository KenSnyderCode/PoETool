"""Makes data/timeless.json: the jewel sockets of the passive tree with the notables around them, and what timeless jewels can turn
those into.

The tree and the texts are Path of Building's (MIT licence, see data/timeless-LICENSE.txt). Run it again after a game patch:
        python tools/build_timeless.py 1_0            takes them from its GitHub repository, for that version of the tree
        python tools/build_timeless.py 1_0 folder     uses a folder with its tree.json and LegionPassives.lua
Then check it against the tables Path of Building comes with: PoETool.exe --timeless folder out (see PriceTest.cs).
"""
import json, math, os, re, struct, sys, urllib.request

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.join(HERE, '..', 'data', 'timeless.json')
SOURCE = 'https://raw.githubusercontent.com/PathOfBuildingCommunity/PathOfBuilding-PoE2/dev/src/'
# "Radius: Very Large", in the units of the tree.
RADIUS = 1260
# Kept by hand, as Path of Building's list does not have them: how often each replacement comes up, 500 and 100 if not named here.
# NEVER has those the game does not pick. Checked with its tables, as above.
WEIGHTS = {'kalguur': {1: 1000, 2: 1000, 3: 250, 4: 1000, 13: 250, 14: 1000, 15: 1000, 27: 1000, 33: 250, 35: 1000}, 'abyss': {}}
NEVER = {'abyss': {22}, 'kalguur': set()}
JEWELS = [
    {'name': 'Heroic Tragedy', 'kind': 6, 'first': 100, 'last': 8000, 'people': 'kalguur', 'usual': 500, 'leaders': ['Vorana', 'Medved', 'Olroth'], 'option': 21},
    {'name': 'Undying Hate', 'kind': 7, 'first': 79, 'last': 30977, 'people': 'abyss', 'usual': 100, 'leaders': ['Amanamu', 'Kulemak', 'Kurgal', 'Tecrod', 'Ulaman'], 'option': 24},
]


def get(version, name):
    if len(sys.argv) > 2: return open(os.path.join(sys.argv[2], name), encoding='utf-8').read()
    path = f'TreeData/{version}/tree.json' if name == 'tree.json' else 'Data/TimelessJewelData/LegionPassives.lua'
    request = urllib.request.Request(SOURCE + path, headers={'User-Agent': 'Mozilla/5.0'})
    return urllib.request.urlopen(request, timeout=60).read().decode('utf-8')


def lua(text):
    """Reads a Lua file that only returns a table."""
    tokens = re.compile(r'\s+|--[^\n]*|("(?:[^"\\]|\\.)*")|(-?\d+(?:\.\d+)?(?:e[+-]?\d+)?)|(true|false|nil|return)|([{}\[\]=,])')
    words, at = [], 0
    while at < len(text):
        m = tokens.match(text, at)
        if not m: raise ValueError('not understood: ' + text[at:at + 60])
        at = m.end()
        if m.lastindex: words.append(m.group())
    at = words.index('{')

    def value():
        nonlocal at
        word = words[at]
        at += 1
        if word != '{': return json.loads(word) if word[0] == '"' else {'true': True, 'false': False, 'nil': None}.get(word) if word.isalpha() else float(word) if '.' in word or 'e' in word else int(word)
        table, count = {}, 0
        while words[at] != '}':
            if words[at] == '[':
                at += 1
                key = value()
                at += 2
            else:
                count += 1
                key = count
            table[key] = value()
            if words[at] == ',': at += 1
        at += 1
        return table
    return value()


def every(table): return [table[i] for i in range(1, len(table) + 1)]
def single(number): return struct.unpack('f', struct.pack('f', number))[0]


def main():
    version = sys.argv[1]
    tree, legion = json.loads(get(version, 'tree.json')), lua(get(version, 'LegionPassives.lua'))
    places, nodes, hidden = {}, {}, set()
    for key, node in tree['nodes'].items():
        group = node.get('group') and tree['groups'][node['group'] - 1]
        if not group or node.get('ascendancyName'): continue
        # Notables that only an anointment gives have a place too, but nobody sees them there.
        if node.get('stringId', '').startswith('DeliriumAnoint'): hidden.add(int(key))
        angle = tree['constants']['orbitAnglesByOrbit'][node['orbit']][node['orbitIndex']]
        reach = tree['constants']['orbitRadii'][node['orbit']]
        places[int(key)] = (group['x'] + math.sin(angle) * reach, group['y'] - math.cos(angle) * reach)
        nodes[int(key)] = node
    notables = {i for i, n in nodes.items() if n.get('isNotable') and not any(n.get(k) for k in ('isKeystone', 'isJewelSocket', 'isOnlyImage'))}

    sockets, near = [], set()
    facts = {i: every(f) for i, f in legion['overrideHashInputs'].items()}
    for row, socket in enumerate(tree['jewelSlots']):
        node = nodes.get(socket)
        if not node or not node.get('isJewelSocket') or node['name'] == 'Charm Socket' or node.get('noRadius'): continue
        x, y = places[socket]
        far = lambda i: math.hypot(places[i][0] - x, places[i][1] - y)
        around = [i for i in notables if far(i) <= RADIUS]
        mine = sorted(i for i in around if i not in hidden)
        if not mine: continue
        near.update(mine)
        keystones = sorted((i for i, n in nodes.items() if n.get('isKeystone') and far(i) <= RADIUS), key=far)
        # Where "One Conquered Notable Passive Skill becomes ..." goes: the order of the candidates, and what goes into the roll besides
        # the modifier itself. As Path of Building does it, see PlaceOverrides in its TimelessJewel.lua.
        group_order = lambda i: (nodes[i]['group'], tree['groups'][nodes[i]['group'] - 1]['nodes'].index(i))
        order = sorted((i for i in around if i in facts), key=lambda i: (single(far(i)), group_order(i)))
        adds = 0
        for size, i in enumerate(order, 1):
            count, second, third, fifth = facts[i]
            adds += third
            if i % 2 == 0: adds += count
            if i % 3 == 0: adds += i // 1000
            if (count + i) % 5 < 2: adds += socket % 47 + 7
            if i + fifth > 0 and (i + fifth) % 7 > 5: adds += size + second
        # Nobody has seen in the game whether the hidden ones take part, nor which of two that are equally far away comes first.
        far_away = [round(far(i), 2) for i in order]
        sure = not hidden & set(order) and len(set(far_away)) == len(far_away)
        word = (order[-1] if order[0] % 2 == 1 else socket) if order else 0
        sockets.append({'id': socket, 'row': row, 'x': round(x), 'y': round(y), 'near': mine, 'keystones': [nodes[i]['name'] for i in keystones], 'order': order, 'adds': adds % 2 ** 32, 'word': word, 'sure': sure})

    passives = {n['id']: n for n in every(legion['nodes'])}
    text = lambda n: every(n['sd'])
    jewels = []
    for jewel in JEWELS:
        people = jewel['people']
        pool = []
        for number in range(1, 100):
            n = passives.get(f'{people}_notable{number}') or passives.get(f'{people}_notable_{number}')
            if n and number not in NEVER[people]: pool.append({'name': n['dn'], 'weight': WEIGHTS[people].get(number, jewel['usual']), 'stats': text(n)})
        leaders = []
        for number, leader in enumerate(jewel['leaders'], 1):
            n = passives[f'{people}_keystone_{number}']
            leaders.append({'name': leader, 'keystone': n['dn'], 'stats': text(n), 'option': jewel['option'] + number - 1})
        jewels.append({'name': jewel['name'], 'kind': jewel['kind'], 'first': jewel['first'], 'last': jewel['last'], 'pool': pool, 'leaders': leaders,
            'overrides': [{'name': o['dn'], 'hash': o['hash'], 'stats': text(o)} for o in every(legion['overrides'])] if people == 'abyss' else []})

    # For the map: what is where, without the ascendancies, and what is joined to what.
    shown = [i for i, n in nodes.items() if i not in hidden and not n.get('isOnlyImage') and not n.get('classesStart')]
    index = {i: k for k, i in enumerate(shown)}
    kind = lambda n: 3 if n.get('isJewelSocket') else 2 if n.get('isKeystone') else 1 if n.get('isNotable') else 0
    dots = [[round(places[i][0]), round(places[i][1]), kind(nodes[i])] for i in shown]
    links = sorted({tuple(sorted((index[i], index[c['id']]))) for i in shown for c in nodes[i].get('connections', []) if c['id'] in index})
    links = [l for l in links if math.dist(dots[l[0]][:2], dots[l[1]][:2]) < 2200]
    playable = {c['name'] for c in tree['classes']}
    starts = [{'name': ' · '.join(c for c in n['classesStart'] if c in playable), 'x': round(places[i][0]), 'y': round(places[i][1])} for i, n in nodes.items() if n.get('classesStart')]

    made = {'tree': version.replace('_', '.'), 'jewels': jewels, 'sockets': sockets, 'starts': starts,
        'notables': {str(i): {'name': nodes[i]['name'], 'x': round(places[i][0]), 'y': round(places[i][1]), 'stats': nodes[i]['stats']} for i in sorted(near)}, 'dots': dots, 'links': links}
    with open(OUT, 'w', encoding='utf-8', newline='\n') as f:
        f.write('{\n' + ',\n'.join(f'{json.dumps(k)}: {json.dumps(v, ensure_ascii=False, separators=(",", ":"))}' for k, v in made.items()) + '\n}\n')
    print(f'{len(sockets)} sockets, {sum(len(s["near"]) for s in sockets)} notables in them, {[len(j["pool"]) for j in jewels]} replacements, {len(dots)} dots, {len(links)} links, {os.path.getsize(OUT)} bytes')


main()
