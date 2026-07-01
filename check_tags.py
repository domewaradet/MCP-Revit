"""Diagnose tag positions vs tendon curve ends."""
import json
import urllib.request

PORT = open(r'C:/Users/VRC101/AppData/Local/RevitMCP/port.txt').read().strip()
BASE = f'http://localhost:{PORT}'


def call(path, body=None):
    data = json.dumps(body or {}).encode()
    req = urllib.request.Request(BASE + path, data=data,
                                 headers={'Content-Type': 'application/json'})
    with urllib.request.urlopen(req, timeout=120) as r:
        return json.loads(r.read().decode())


elems = call('/elements', {
    'category': 'Detail Items', 'view_only': 'true',
    'param_name': 'Family', 'param_value': 'Tendon', 'limit': '0',
})['elements']
name_by_id = {e['id']: e['name'] for e in elems}
curves = call('/element/curves', {'ids': list(name_by_id)})['curves']
curve_by_id = {c['id']: c for c in curves if 'error' not in c}

tags = call('/annotation/tags')['tags']
n = 0
for t in tags:
    eid = t.get('taggedElementId')
    if eid not in curve_by_id:
        continue
    c = curve_by_id[eid]
    n += 1
    if n <= 8:
        print(json.dumps({'tag': {k: t.get(k) for k in
              ('id', 'headX', 'headY', 'bbox', 'orientation')},
              'curve': c, 'type': name_by_id[eid]}, indent=1))
print('total matched:', n)
