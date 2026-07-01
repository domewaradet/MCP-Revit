import json, urllib.request
PORT = "53460"
BASE = f"http://localhost:{PORT}"

def call(p, b=None):
    r = urllib.request.Request(BASE + p, data=json.dumps(b or {}).encode(),
                               headers={"Content-Type": "application/json"})
    return json.loads(urllib.request.urlopen(r, timeout=60).read().decode())

t = next(t for t in call("/annotation/tags")["tags"] if t["id"] == 1615939)
call("/annotation/tag/orientation", {"id": 1615939, "orientation": "Horizontal"})
t2 = next(t for t in call("/annotation/tags")["tags"] if t["id"] == 1615939)
bb = t2["bbox"]
print("head:", t2["x_mm"], t2["y_mm"])
print("bbox:", bb, "w", round(bb["maxX"]-bb["minX"],1), "h", round(bb["maxY"]-bb["minY"],1))
print("offset center-head:", round((bb["minX"]+bb["maxX"])/2 - t2["x_mm"], 1),
      round((bb["minY"]+bb["maxY"])/2 - t2["y_mm"], 1))
