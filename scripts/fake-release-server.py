#!/usr/bin/env python3
"""Serves a GitHub-style "latest release" feed for testing auto-update without publishing anything.
Usage: fake-release-server.py --dir D --installer CopyVista-Setup-9.9.9.exe --tag v9.9.9 --host 192.168.193.1 --port 8765
Open the feed at http://HOST:PORT/latest.json and point CopyVista at it with COPYVISTA_UPDATE_URL."""
import argparse, hashlib, http.server, json, os, shutil, socketserver

ap = argparse.ArgumentParser()
ap.add_argument('--dir', required=True); ap.add_argument('--installer', required=True); ap.add_argument('--tag', default='v9.9.9')
ap.add_argument('--host', default='127.0.0.1'); ap.add_argument('--port', type=int, default=8765)
a = ap.parse_args()
os.makedirs(a.dir, exist_ok=True)
name = os.path.basename(a.installer)
shutil.copy(a.installer, os.path.join(a.dir, name))
digest = hashlib.sha256(open(a.installer, 'rb').read()).hexdigest()
open(os.path.join(a.dir, 'SHA256SUMS.txt'), 'w').write(f'{digest}  {name}\n')
base = f'http://{a.host}:{a.port}'
json.dump({'tag_name': a.tag, 'html_url': base, 'body': 'Test release', 'assets': [
    {'name': name, 'browser_download_url': f'{base}/{name}'},
    {'name': 'SHA256SUMS.txt', 'browser_download_url': f'{base}/SHA256SUMS.txt'}]}, open(os.path.join(a.dir, 'latest.json'), 'w'))
os.chdir(a.dir)
class H(http.server.SimpleHTTPRequestHandler):
    def log_message(self, *args): pass
socketserver.ThreadingTCPServer.allow_reuse_address = True
print(f'serving {a.dir} at {base}/latest.json', flush=True)
socketserver.ThreadingTCPServer(('0.0.0.0', a.port), H).serve_forever()
