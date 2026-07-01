# RevitMCP — Project Memory

## What This Is
Revit 2024/2025 MCP addin. HTTP bridge (localhost) lets Claude drive Revit API.
Architecture: **Claude → MCP server (Python) → HTTP → Revit addin (C#) → Revit API**

## Architecture
| Layer | File | Notes |
|-------|------|-------|
| MCP server | `server/server.py` (~1200 lines) | Python FastMCP, exposes `@mcp.tool()` functions |
| Addin router | `addin/RevitMcpAddin/RevitCommandRouter.cs` (~2750 lines) | Switch on endpoint path → private method |
| Bridge exe | `dist/RevitMCP-v1.0/server/server.py` | Packaged copy (NOT the live one) |
| Live config | `claude_mcp_config.json` | points to `server/server.py` |

## Multi-framework Build
`addin/RevitMcpAddin/RevitMcpAddin.csproj`: `<TargetFrameworks>net48;net8.0-windows</TargetFrameworks>`
- **net48** → Revit 2024 → deploy to `%AppData%/Autodesk/Revit/Addins/2024/RevitMcpAddin.dll`
- **net8.0-windows** → Revit 2025 → deploy to `.../Addins/2025/RevitMcpAddin.dll`

**Build:** `cd addin/RevitMcpAddin && dotnet build -c Debug --no-restore`
**Deploy:** `cp bin/Debug/net48/RevitMcpAddin.dll <2024 path>` and net8.0-windows → 2025.
⚠️ Revit MUST be closed to overwrite its DLL ("Device or resource busy" = still running).

## Revit 2025 API Gotchas
- `.IntegerValue` → **`.Value`** (deprecated). ElementId.Value returns **long**, not int.
  → Use `List<long>` not `List<int>` for collected IDs.
- `Dictionary.GetValueOrDefault()` does NOT exist in net48 → use `TryGetValue`.

## Current Task: Tendon Detail Items (IN PROGRESS)
Place line-based "Tendon" detail items from CAD blocks onto floor plan views.

**Tendon family types (family "Tendon", all line-based):**
| Symbol ID | Type |
|-----------|------|
| 1570727 | Dead To Live (Diamond) |
| 1570779 | Dead To Live (Triangle) |
| 1575413 | Live To Dead (Diamond) |
| 1574587 | Live To Dead (Triangle) |
| 1570881 | Live To Live (Diamond) |
| 1570830 | Live To Live (Triangle) |

Naming: **[start-end style] To [end style] (inner symbol shape)**.
Type params confirmed: each type has BOT_Dead End / BOT_Live End / TOP_Dead End /
TOP_Live End / Diamond Top/Bottom / Triangle Top/Bottom integer flags (0/1).

### Symbol semantics (from user)
- **Dead end** = perpendicular bar (`|`)  →  **Live end** = arrow (`>`)
- **Diamond** = 4-vertex closed polyline  →  **Triangle** = 3-vertex closed polyline
- **Placement point = RIGHTMOST point of the diamond/triangle symbol** (start = left/bottom symbol, end = right/top symbol). Works for both H and V tendons.

### CAD reality (from user screenshots)
- Everything in **ONE block, Layer 0** — no layer separation. Tendon body line is the blue 3D-polyline.
- Must analyze geometry INSIDE each block to classify each tendon.

### DONE ✅
1. `/detail/item/place-line` endpoint added to RevitCommandRouter.cs (`PlaceDetailItemLine`).
   Takes `family_symbol_id` + `lines:[{x0,y0,x1,y1}]` (mm), uses `Line.CreateBound` +
   `NewFamilyInstance(line, symbol, view)`.
2. `place_detail_item_line` MCP tool added to `server/server.py`.
3. Build succeeded. **Revit 2024 DLL deployed.** ⚠️ 2025 DLL NOT YET (Revit was open).

### TODO ⏳
1. Deploy net8.0-windows DLL to Revit 2025 (after Revit closed).
2. Build `/cad/tendons` analyzer endpoint:
   - Find longest line in block = tendon body → H or V orientation.
   - Split symbols into left/right (or bot/top) by body midpoint.
   - Count polygon vertices → 4=Diamond, 3=Triangle.
   - Classify outer symbol → bar=Dead, arrow=Live.
   - Return `{x0,y0,x1,y1, type, family_symbol_id}` (rightmost point of each inner symbol).
3. Call `place_detail_item_line` with results.

## Prior completed work (this codebase)
- Circular rebar (DB25, symbol 1481933) placement from S-Steel_3 CAD blocks — done earlier.
- Code cleanup: removed dead `ParseQuery()`, `GetCadLayer()`; merged duplicate `/elements`
  cases; typed tuple instead of dynamic in layerSummary.

## Reference paths
- CAD reader (manual): `read_dwg.py`
- Existing MCP tools: `read_cad_geometry`, `read_cad_text`, `get_detail_item_types`,
  `place_detail_item` (point-based), `place_detail_item_line` (NEW, line-based).
