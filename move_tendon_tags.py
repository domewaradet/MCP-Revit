"""Move Tendon tags so the GAP from the arrow base (curve live-end) to the
nearest tag edge is identical for every tendon.

Pass 1: move tag head to a rough position beyond the live end.
Pass 2: read the tag's bbox, then shift it so its nearest edge sits exactly
        GAP_MM away from the live-end curve point.
"""
import json
import urllib.request

PORT = open(r'C:/Users/VRC101/AppData/Local/RevitMCP/port.txt').read().strip()
BASE = f'http://localhost:{PORT}'

GAP_MM = 1800  # gap from arrow base (curve end) to nearest tag edge


def call(path, body=None):
    data = json.dumps(body or {}).encode()
    req = urllib.request.Request(BASE + path, data=data,
                                 headers={'Content-Type': 'application/json'})
    with urllib.request.urlopen(req, timeout=120) as r:
        return json.loads(r.read().decode())


def live_anchor(c, name):
    """Return (x, y, direction) of the live end. direction: +1 = right/up, -1 = left/down."""
    first = name.split('To')[0].strip().lower()
    second = name.split('To')[1].split('(')[0].strip().lower()

    dx = abs(c['x1_mm'] - c['x0_mm'])
    dy = abs(c['y1_mm'] - c['y0_mm'])
    horizontal = dx >= dy

    if horizontal:
        if c['x0_mm'] <= c['x1_mm']:
            left, right = (c['x0_mm'], c['y0_mm']), (c['x1_mm'], c['y1_mm'])
        else:
            left, right = (c['x1_mm'], c['y1_mm']), (c['x0_mm'], c['y0_mm'])
        if second == 'live' or (second == 'none' and first != 'live'):
            return right[0], right[1], +1, True
        return left[0], left[1], -1, True
    else:
        if c['y0_mm'] <= c['y1_mm']:
            bot, top = (c['x0_mm'], c['y0_mm']), (c['x1_mm'], c['y1_mm'])
        else:
            bot, top = (c['x1_mm'], c['y1_mm']), (c['x0_mm'], c['y0_mm'])
        if second == 'live' or (second == 'none' and first != 'live'):
            return top[0], top[1], +1, False
        return bot[0], bot[1], -1, False


# 1. Tendons + curves + tags
elems = call('/elements', {
    'category': 'Detail Items', 'view_only': 'true',
    'param_name': 'Family', 'param_value': 'Tendon', 'limit': '0',
})['elements']
name_by_id = {e['id']: e['name'] for e in elems}

curves = call('/element/curves', {'ids': list(name_by_id)})['curves']
curve_by_id = {c['id']: c for c in curves if 'error' not in c}

tags = call('/annotation/tags')['tags']
tag_by_elem = {t['taggedElementId']: t['id'] for t in tags
               if t['taggedElementId'] in name_by_id}
print(f'tendons {len(elems)} | curves {len(curve_by_id)} | tags {len(tag_by_elem)}')

# 2. Pass 1 — rough placement + orientation
for eid, tag_id in tag_by_elem.items():
    c = curve_by_id.get(eid)
    if not c:
        continue
    ax, ay, sign, horiz = live_anchor(c, name_by_id[eid])
    if horiz:
        call('/annotation/tag/move', {'id': tag_id, 'x': ax + sign * GAP_MM, 'y': ay})
        call('/annotation/tag/orientation', {'id': tag_id, 'orientation': 'Horizontal'})
    else:
        call('/annotation/tag/move', {'id': tag_id, 'x': ax, 'y': ay + sign * GAP_MM})
        call('/annotation/tag/orientation', {'id': tag_id, 'orientation': 'Vertical'})
print('pass 1 done')

# 3. Pass 2 — read fresh bboxes, shift so nearest edge = anchor + GAP
tags2 = call('/annotation/tags')['tags']
bbox_by_tag = {t['id']: t for t in tags2}

fixed, skipped = 0, []
for eid, tag_id in tag_by_elem.items():
    c = curve_by_id.get(eid)
    t = bbox_by_tag.get(tag_id)
    if not c or not t or not t.get('bbox'):
        skipped.append(eid)
        continue
    ax, ay, sign, horiz = live_anchor(c, name_by_id[eid])
    bb = t['bbox']

    if horiz:
        # nearest edge toward the anchor
        edge = bb['minX'] if sign > 0 else bb['maxX']
        target_edge = ax + sign * GAP_MM
        d = target_edge - edge
        if abs(d) > 1:
            call('/annotation/tag/move', {'id': tag_id, 'dx': d})
        # center vertically on the line
        cy = (bb['minY'] + bb['maxY']) / 2
        if abs(ay - cy) > 1:
            call('/annotation/tag/move', {'id': tag_id, 'dy': ay - cy})
    else:
        edge = bb['minY'] if sign > 0 else bb['maxY']
        target_edge = ay + sign * GAP_MM
        d = target_edge - edge
        if abs(d) > 1:
            call('/annotation/tag/move', {'id': tag_id, 'dy': d})
        cx = (bb['minX'] + bb['maxX']) / 2
        if abs(ax - cx) > 1:
            call('/annotation/tag/move', {'id': tag_id, 'dx': ax - cx})
    fixed += 1

print(f'pass 2 done: {fixed} adjusted, {len(skipped)} skipped')
