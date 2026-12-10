#!/usr/bin/env python3
"""Build YgoMaster Data = upstream v1.81 Data + vngudu/YgoMaster-TCG campaign data.

usage: merge-tcg.py <upstream Data dir> <TCG Data dir> <output Data dir>

Rules (see PLAN.md):
- campaign content (solo, shop, ban lists, structure decks, movies, custom duel) comes from TCG as a whole
- Settings.json / ClientSettings.json: upstream file + only the keys TCG changed, except game-build
  specific offsets (MultiplayerPvpClient*Offset) which must match the 2.9.0 client
- CardList.json: upstream cards, TCG rarities override; CardCraftableList: union; YdkIds: union
- TCG ClientData additions (pack art, gate backgrounds, ...) are added; TCG text wins
- Players/ is never written
"""
import json, os, shutil, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import jsonc

up, tcg, out = sys.argv[1:4]
TCG_WHOLE = ['Solo.json', 'SoloDuels', 'SoloMovies', 'StructureDecks', 'Shop.json', 'ShopPackOdds.json',
             'Regulation.json', 'RegulationInfo.json', 'RegulationIcon.json', 'CustomDuel.json', 'Regulation.d']
# Missing from TCG on purpose (the fork deleted every Master Duel structure deck). Anything else the
# older fork lacks (Regulation.d Goat/Edison formats, SoloMovies for the official gates) is kept from v1.81.
TCG_REMOVED = ['StructureDecks']
SETTINGS_KEYS = ['Craft', 'DefaultItems', 'DisableBanList', 'DuelRewards', 'DuelRoomRewards', 'ProgressiveCardList',
                 'ProgressiveCardRarities', 'SoloRewardsInDuelResult', 'SoloShowGateClearForAllSecretPacks']
CLIENT_KEYS = ['CustomBackgroundEnabled', 'SoloRemoveDuelTutorials']

def copy(src, dst):
    if os.path.isdir(src):
        shutil.rmtree(dst, ignore_errors=True); shutil.copytree(src, dst)
    else:
        os.makedirs(os.path.dirname(dst), exist_ok=True); shutil.copy2(src, dst)

def dump(obj, path):
    with open(path, 'w', encoding='utf-8') as f:
        json.dump(obj, f, indent=4, ensure_ascii=False)

if os.path.exists(out):
    shutil.rmtree(out)
shutil.copytree(up, out, ignore=shutil.ignore_patterns('Players'))

for name in TCG_WHOLE:
    src = os.path.join(tcg, name)
    if os.path.exists(src):
        copy(src, os.path.join(out, name))
    elif name in TCG_REMOVED and os.path.exists(os.path.join(out, name)):
        p = os.path.join(out, name)
        shutil.rmtree(p) if os.path.isdir(p) else os.remove(p)

for rel, keys in [('Settings.json', SETTINGS_KEYS), ('ClientData/ClientSettings.json', CLIENT_KEYS)]:
    merged = jsonc.load(os.path.join(up, rel))
    t = jsonc.load(os.path.join(tcg, rel))
    for k in keys:
        if k in t:
            merged[k] = t[k]
    dump(merged, os.path.join(out, rel))

cards = jsonc.load(os.path.join(up, 'CardList.json'))
cards.update(jsonc.load(os.path.join(tcg, 'CardList.json')))
dump(cards, os.path.join(out, 'CardList.json'))

craft = jsonc.load(os.path.join(up, 'CardCraftableList.json'))
seen = set(craft)
craft += [c for c in jsonc.load(os.path.join(tcg, 'CardCraftableList.json')) if c not in seen]
dump(craft, os.path.join(out, 'CardCraftableList.json'))

def lines(p):
    with open(p, encoding='utf-8-sig') as f:
        return [l for l in f.read().split('\n') if l.strip()]
ydk = lines(os.path.join(up, 'YdkIds.txt'))
have = {l.split()[0] for l in ydk if l.split()}
ydk += [l for l in lines(os.path.join(tcg, 'YdkIds.txt')) if l.split() and l.split()[0] not in have]
with open(os.path.join(out, 'YdkIds.txt'), 'w', encoding='utf-8') as f:
    f.write('\n'.join(ydk) + '\n')

tcd = os.path.join(tcg, 'ClientData')
for root, dirs, files in os.walk(tcd):
    for fn in files:
        rel = os.path.relpath(os.path.join(root, fn), tcd)
        if rel == 'ClientSettings.json':
            continue
        copy(os.path.join(root, fn), os.path.join(out, 'ClientData', rel))

print('merged Data ->', out)
