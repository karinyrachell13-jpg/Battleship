#!/usr/bin/env python3
"""Assemble the GitHub Pages site: website/ at the root and the browser game under /play/.
Usage: make_site.py <published wwwroot> <output dir>"""
import json, os, shutil, sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
pub, out = sys.argv[1], sys.argv[2]
ASSETS = os.path.join(ROOT, 'assets')
CACHE = os.path.join(ASSETS, 'web-cache') if os.path.isdir(os.path.join(ASSETS, 'web-cache')) else os.path.join(ASSETS, 'cache')
BASE = ['cruiser', 'carrier', 'jet', 'torpedo', 'missile', 'icbm', 'satellite']

shutil.rmtree(out, ignore_errors=True)
shutil.copytree(os.path.join(ROOT, 'website'), out)
play = os.path.join(out, 'play')
shutil.copytree(pub, play)
for f in os.listdir(os.path.join(ROOT, 'src/Battleship.Web/wwwroot')):   # page files (the publish step keeps only the framework + main.js)
    src = os.path.join(ROOT, 'src/Battleship.Web/wwwroot', f)
    if os.path.isfile(src): shutil.copy(src, os.path.join(play, f))

manifest = []
def add(rel, src):
    dst = os.path.join(play, 'assets', rel); os.makedirs(os.path.dirname(dst), exist_ok=True); shutil.copy(src, dst)
    manifest.append({'path': rel, 'size': os.path.getsize(src)})
for d in ('fx', 'ui', 'audio'):
    for f in sorted(os.listdir(os.path.join(ASSETS, d))):
        if f.endswith(('.png', '.bin', '.wav')): add(f'{d}/{f}', os.path.join(ASSETS, d, f))
for n in BASE: manifest.append({'path': f'models/mobile/{n}.glb', 'empty': True})
found = 0
for f in sorted(os.listdir(CACHE)):
    if '.mobile.' in f and f.endswith('.t1024.bsm') and f.split('.')[0] in BASE: add(f'cache/{f}', os.path.join(CACHE, f)); found += 1
if found < len(BASE): print(f'WARNING: only {found}/{len(BASE)} model caches found in {CACHE}: the game will not start', file=sys.stderr)
json.dump(manifest, open(os.path.join(play, 'assets', 'manifest.json'), 'w'))
open(os.path.join(out, '.nojekyll'), 'w').close()
print('site ready:', out)
