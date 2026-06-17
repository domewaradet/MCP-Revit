"""Correction pass: this tag family draws its text ~19095mm away from the
tag head (toward +X when horizontal, +Y when vertical). Align the bbox far
edge (where the text actually sits) next to the live end instead."""
import json
import urllib.request

PORT = "53460"
BASE = f'http://localhost:{PORT}'

GAP_MM = 1800   # arrow base -> near edge of text
L_EST = 1200    # estimated text length (text hugs the bbox max edge)


def call(path, body=None):
    data = json.dumps(body or {}).encode()
    req = urllib.request.Request(BASE + path, data=data,
                                 headers={'Content-Type': 'application/json'})
    with urllib.request.urlopen(req, timeout=120) as r:
        return json.loads(r.read().decode())


def live_anchor(c, name):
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


elems = call('/elements', {
    'category': 'Detail Items', 'view_only': 'true',
    'param_name': 'Family', 'param_value': 'Tendon', 'limit': '0',
})['elements']
name_by_id = {e['id']: e['name'] for e in elems}
curves = call('/element/curves', {'ids': list(name_by_id)})['curves']
curve_by_id = {c['id']: c for c in curves if 'error' not in c}

tags = call('/annotation/tags')['tags']
done, skipped = 0, 0
for t in tags:
    eid = t.get('taggedElementId')
    c = curve_by_id.get(eid)
    if not c or not t.get('bbox'):
        continue
    ax, ay, sign, horiz = live_anchor(c, name_by_id[eid])
    bb = t['bbox']
    if horiz:
        # text sits at the bbox max-X edge
        if sign > 0:   # live at right: text starts at anchor+GAP
            target_max = ax + GAP_MM + L_EST
        else:          # live at left: text ends at anchor-GAP
            target_max = ax - GAP_MM
        dx = target_max - bb['maxX']
        dy = ay - (bb['minY'] + bb['maxY']) / 2
    else:
        if sign > 0:   # live at top: text starts at anchor+GAP
            target_max = ay + GAP_MM + L_EST
        else:          # live at bottom: text ends at anchor-GAP
            target_max = ay - GAP_MM
        dy = target_max - bb['maxY']
        dx = ax - (bb['minX'] + bb['maxX']) / 2
    body = {'id': t['id']}
    if abs(dx) > 1:
        body['dx'] = dx
    if abs(dy) > 1:
        body['dy'] = dy
    if len(body) > 1:
        call('/annotation/tag/move', body)
        done += 1
print(f'corrected: {done}')
