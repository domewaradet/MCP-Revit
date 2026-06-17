import json, urllib.request
PORT = open(r"C:/Users/VRC101/AppData/Local/RevitMCP/port.txt").read().strip()
BASE = f"http://localhost:{PORT}"

def call(p, b=None):
    r = urllib.request.Request(BASE + p, data=json.dumps(b or {}).encode(),
                               headers={"Content-Type": "application/json"})
    return json.loads(urllib.request.urlopen(r, timeout=60).read().decode())

call("/annotation/tag/orientation", {"id": 1615939, "orientation": "Horizontal"})
for t in call("/annotation/tags")["tags"]:
    if t["id"] == 1615939:
        bb = t["bbox"]
        print(json.dumps(t, indent=1))
        print("w", round(bb["maxX"] - bb["minX"], 1), "h", round(bb["maxY"] - bb["minY"], 1))
