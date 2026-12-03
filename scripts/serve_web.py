#!/usr/bin/env python3
"""Local server for the browser build: build output at /, the repo's assets at /assets (plus a generated manifest of what the web game needs).
Usage: serve_web.py [port] [wwwroot]"""
import http.server, json, os, sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
PORT = int(sys.argv[1]) if len(sys.argv) > 1 else 8780
WWW = sys.argv[2] if len(sys.argv) > 2 else os.path.join(ROOT, 'src/Battleship.Web/bin/Debug/net10.0/wwwroot')
ASSETS = os.path.join(ROOT, 'assets')
SRC = os.path.join(ROOT, 'src/Battleship.Web/wwwroot')   # page files are served from source (the build only keeps them in a manifest)
BASE = ['cruiser', 'carrier', 'jet', 'torpedo', 'missile', 'icbm', 'satellite']

def manifest():
    m = []
    def add(rel, **k):
        p = os.path.join(ASSETS, rel)
        m.append({'path': rel, 'size': os.path.getsize(p) if os.path.exists(p) else 0, **k})
    for d in ('fx', 'ui', 'audio'):
        for f in sorted(os.listdir(os.path.join(ASSETS, d))):
            if f.endswith(('.png', '.bin', '.wav')): add(f'{d}/{f}')
    for n in BASE: m.append({'path': f'models/mobile/{n}.glb', 'empty': True})   # placeholders: the loader only needs them to exist and be older than the cache
    for f in sorted(os.listdir(os.path.join(ASSETS, 'cache'))):
        if '.mobile.' in f and f.endswith('.t1024.bsm') and f.split('.')[0] in BASE: add(f'cache/{f}')
    return m

class H(http.server.SimpleHTTPRequestHandler):
    def translate_path(self, path):
        p = path.split('?')[0]
        if p.startswith('/assets/'): return os.path.join(ASSETS, p[len('/assets/'):])
        if p in ('', '/'): p = '/index.html'
        src = os.path.join(SRC, p.lstrip('/'))
        return src if os.path.isfile(src) else os.path.join(WWW, p.lstrip('/'))
    def do_GET(self):
        if self.path.split('?')[0] == '/assets/manifest.json':
            b = json.dumps(manifest()).encode(); self.send_response(200); self.send_header('Content-Type', 'application/json'); self.send_header('Content-Length', str(len(b))); self.end_headers(); self.wfile.write(b); return
        super().do_GET()
    def end_headers(self):
        self.send_header('Cache-Control', 'no-store'); super().end_headers()
    def log_message(self, *a): pass

http.server.ThreadingHTTPServer(('127.0.0.1', PORT), H).serve_forever()
