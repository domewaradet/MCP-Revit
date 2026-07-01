"""Move Tendon tags: place TAG HEAD past arrow tip at live end.
Reference: live end curve endpoint + arrow head length + GAP_AFTER_ARROW.
Arrow head param: BOT end = 'BOT_Arrow Head', Top end = 'Top_Arrow Head'.
Type naming is BOT→Top, e.g. 'Dead To Live' means BOT=dead, Top=live."""
import json
import urllib.request

PORT = "53460"
BASE = f'http://localhost:{PORT}'

GAP_AFTER_ARROW = 1000  # mm clearance past the arrow tip (need >473mm to clear bbox bottom)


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
        # live at right (Top) or left (BOT)?
        if second == 'live' or (second == 'none' and first != 'live'):
            return right[0], right[1], +1, True, 'top'
        return left[0], left[1], -1, True, 'bot'
    else:
        if c['y0_mm'] <= c['y1_mm']:
            bot, top = (c['x0_mm'], c['y0_mm']), (c['x1_mm'], c['y1_mm'])
        else:
            bot, top = (c['x1_mm'], c['y1_mm']), (c['x0_mm'], c['y0_mm'])
        if second == 'live' or (second == 'none' and first != 'live'):
            return top[0], top[1], +1, False, 'top'
        return bot[0], bot[1], -1, False, 'bot'


def arrow_len(params, end):
    """Return arrow head length in mm for 'top' or 'bot' end."""
    key = 'Top_Arrow Head' if end == 'top' else 'BOT_Arrow Head'
    for p in params:
        if p['name'] == key:
            try:
                return float(p['value'])
            except (TypeError, ValueError):
                pass
    return 0.0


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

done = 0
for eid, tag_id in tag_by_elem.items():
    c = curve_by_id.get(eid)
    if not c:
        continue
    ax, ay, sign, horiz, end = live_anchor(c, name_by_id[eid])
    params = call('/element/parameters', {'id': eid}).get('parameters', [])
    arrow = arrow_len(params, end)
    gap = arrow + GAP_AFTER_ARROW
    if horiz:
        call('/annotation/tag/move', {'id': tag_id, 'x': ax + sign * gap, 'y': ay})
        call('/annotation/tag/orientation', {'id': tag_id, 'orientation': 'Horizontal'})
    else:
        call('/annotation/tag/move', {'id': tag_id, 'x': ax, 'y': ay + sign * gap})
        call('/annotation/tag/orientation', {'id': tag_id, 'orientation': 'Vertical'})
    done += 1
print(f'done: {done}')
