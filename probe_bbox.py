import json, urllib.request
PORT = "53460"
BASE = f"http://localhost:{PORT}"

def call(p, b=None):
    r = urllib.request.Request(BASE+p, data=json.dumps(b or {}).encode(), headers={"Content-Type":"application/json"})
    return json.loads(urllib.request.urlopen(r, timeout=60).read().decode())

tags = call("/annotation/tags")["tags"]
for t in tags[:8]:
    bb = t.get("bbox")
    if not bb:
        continue
    hx, hy = t["x_mm"], t["y_mm"]
    w = round(bb["maxX"]-bb["minX"], 1)
    h = round(bb["maxY"]-bb["minY"], 1)
    below = round(hy - bb["minY"], 1)   # how far bbox bottom is below head
    above = round(bb["maxY"] - hy, 1)   # how far bbox top is above head
    print(f"id={t['id']}  head=({hx:.0f},{hy:.0f})  w={w}  h={h}  below={below}  above={above}  name={t.get('taggedName','')}")
