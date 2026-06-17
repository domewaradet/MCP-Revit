import ezdxf, json, sys
from collections import Counter

dwg_path = r"C:\Users\VRC101\OD-Dome\OneDrive - VR Digital\DATA VRC's files - 20260316_UW_NueCoastNobleKhuKhot (ph.3)\01_Incoming\20260315_VR\2025-04-30_FOR CON\2025-04-30_FOR CON\W0364-S5-51_C.dwg"

print("Opening DWG...", file=sys.stderr)
doc = ezdxf.readfile(dwg_path)
msp = doc.modelspace()

# 1) Circles to compute transform
dwg_circles = []
for e in msp:
    if e.dxftype() == "CIRCLE":
        try:
            c = e.dxf.center
            dwg_circles.append({"x": float(c.x), "y": float(c.y), "r": float(e.dxf.radius), "layer": e.dxf.layer})
        except: pass

layers_c = Counter(c["layer"] for c in dwg_circles)
print(f"DWG circles: {len(dwg_circles)}", file=sys.stderr)
print(f"Circle layers: {dict(layers_c.most_common(10))}", file=sys.stderr)

# 2) INSERT entities
inserts = []
for e in msp:
    if e.dxftype() == "INSERT":
        try:
            ins = e.dxf.insert
            inserts.append({"x": float(ins.x), "y": float(ins.y), "layer": e.dxf.layer, "name": e.dxf.name})
        except: pass

insert_layers = Counter(i["layer"] for i in inserts)
print(f"INSERT layers: {dict(insert_layers.most_common(20))}", file=sys.stderr)

# 3) Filter s-steel 6
steel6 = [i for i in inserts if i["layer"].lower() in ("s-steel 6", "s-steel6", "ssteel6") or "s-steel 6" in i["layer"]]
print(f"s-steel 6 inserts: {len(steel6)}", file=sys.stderr)

result = {
    "circle_layers": dict(layers_c.most_common(15)),
    "insert_layers": dict(insert_layers.most_common(20)),
    "steel6_count": len(steel6),
    "steel6_sample": steel6[:10],
    "circles_sample": dwg_circles[:5],
}
print(json.dumps(result))
