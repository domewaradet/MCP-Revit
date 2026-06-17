"""Untangle overlapping tags in the active view (any category).

Reads every tag's bbox, finds overlapping pairs, and iteratively pushes
them apart along the axis of least overlap until nothing collides.
Tags keep their leader to the host element, so pushing them is safe.
"""
import json
import urllib.request

PORT = "53460"
BASE = f"http://localhost:{PORT}"

PAD_MM = 200       # minimum clear space between tag boxes
MAX_PASSES = 25    # iteration cap


def call(path, body=None):
    data = json.dumps(body or {}).encode()
    req = urllib.request.Request(BASE + path, data=data,
                                 headers={"Content-Type": "application/json"})
    with urllib.request.urlopen(req, timeout=120) as r:
        return json.loads(r.read().decode())


def overlap(a, b):
    """Return (dx, dy) overlap depth between two padded bboxes, or None."""
    ox = min(a["maxX"], b["maxX"]) - max(a["minX"], b["minX"]) + PAD_MM
    oy = min(a["maxY"], b["maxY"]) - max(a["minY"], b["minY"]) + PAD_MM
    if ox <= 0 or oy <= 0:
        return None
    return ox, oy


tags = [t for t in call("/annotation/tags")["tags"] if t.get("bbox")]
print(f"tags in view: {len(tags)}")

boxes = {t["id"]: dict(t["bbox"]) for t in tags}
moved = {t["id"]: [0.0, 0.0] for t in tags}

ids = list(boxes)
for p in range(MAX_PASSES):
    collisions = 0
    for i in range(len(ids)):
        for j in range(i + 1, len(ids)):
            a, b = boxes[ids[i]], boxes[ids[j]]
            ov = overlap(a, b)
            if not ov:
                continue
            collisions += 1
            ox, oy = ov
            # push apart along the axis needing the smaller shift
            if ox <= oy:
                shift = ox / 2
                if (a["minX"] + a["maxX"]) <= (b["minX"] + b["maxX"]):
                    da, db = -shift, shift
                else:
                    da, db = shift, -shift
                for box, d, tid in ((a, da, ids[i]), (b, db, ids[j])):
                    box["minX"] += d; box["maxX"] += d
                    moved[tid][0] += d
            else:
                shift = oy / 2
                if (a["minY"] + a["maxY"]) <= (b["minY"] + b["maxY"]):
                    da, db = -shift, shift
                else:
                    da, db = shift, -shift
                for box, d, tid in ((a, da, ids[i]), (b, db, ids[j])):
                    box["minY"] += d; box["maxY"] += d
                    moved[tid][1] += d
    print(f"pass {p + 1}: {collisions} collisions")
    if collisions == 0:
        break

applied = 0
for tid, (dx, dy) in moved.items():
    if abs(dx) < 1 and abs(dy) < 1:
        continue
    body = {"id": tid}
    if abs(dx) >= 1:
        body["dx"] = dx
    if abs(dy) >= 1:
        body["dy"] = dy
    call("/annotation/tag/move", body)
    applied += 1
print(f"moved: {applied}")
