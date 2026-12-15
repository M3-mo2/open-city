#!/usr/bin/env bash
# Downloads every asset pinned in tools/assets.json into Assets/ThirdParty (gitignored), verifying sha256.
set -euo pipefail
cd "$(dirname "$0")/.."
python3 - <<'PY'
import hashlib, json, os, sys, urllib.request
m = json.load(open('tools/assets.json'))
for a in m.get('assets', []):
    dest = os.path.join('Assets/ThirdParty', a['dest'])
    os.makedirs(os.path.dirname(dest), exist_ok=True)
    if os.path.exists(dest):
        h = hashlib.sha256(open(dest, 'rb').read()).hexdigest()
        if h == a['sha256']:
            print('ok   ', a['id']); continue
    print('fetch', a['id'], a['url'])
    urllib.request.urlretrieve(a['url'], dest)
    h = hashlib.sha256(open(dest, 'rb').read()).hexdigest()
    if h != a['sha256']:
        sys.exit(f"sha256 mismatch for {a['id']}: {h} != {a['sha256']}")
    print('ok   ', a['id'])
PY
