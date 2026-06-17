"""Tag every Tendon detail item in the active view with the Tendon tag type."""
import json
import urllib.request

PORT = "53460"
BASE = f'http://localhost:{PORT}'
TAG_TYPE_ID = 1628986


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
print(f'tendons: {len(elems)}')

# skip already-tagged
tags = call('/annotation/tags')['tags']
tagged = {t.get('taggedElementId') for t in tags}

ok, fail = 0, 0
for e in elems:
    if e['id'] in tagged:
        continue
    try:
        call('/tag/element', {'id': e['id'], 'tagTypeId': TAG_TYPE_ID,
                              'hasLeader': False})
        ok += 1
    except Exception as ex:
        fail += 1
        print(f"  fail {e['id']}: {ex}")

print(f'tagged: {ok}, failed: {fail}, already tagged: {len(elems) - ok - fail}')
