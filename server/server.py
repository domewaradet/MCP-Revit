"""
Revit MCP Server
Connects Claude to Revit via the RevitMcpAddin HTTP bridge.
Port is read dynamically from %LOCALAPPDATA%\RevitMCP\port.txt
so it always matches whatever port Revit chose on startup.
"""

import sys
import os
import json
import httpx
from mcp.server.fastmcp import FastMCP

print("revit-bridge: starting up", file=sys.stderr, flush=True)

DEFAULT_PORT = 8765
TIMEOUT = 15.0

mcp = FastMCP("Revit MCP")


def get_revit_url() -> str:
    """Resolve the Revit bridge URL.

    Priority:
      1. REVIT_MCP_PORT env var     — manual port override (connector config)
      2. REVIT_MCP_VERSION env var  — pick port_<ver>.txt, e.g. "2024" / "2025"
                                       (run two connectors to talk to both at once)
      3. port.txt                   — most-recently-started Revit (default)
      4. DEFAULT_PORT (8765)        — last-resort fallback
    """
    # 1. Manual port override
    env_port = os.environ.get("REVIT_MCP_PORT")
    if env_port:
        try:
            return f"http://localhost:{int(env_port.strip())}"
        except ValueError:
            pass

    local_app_data = os.environ.get("LOCALAPPDATA") or os.path.expandvars("%LOCALAPPDATA%")
    port_dir = os.path.join(local_app_data, "RevitMCP")

    # 2. Version-specific file (lets two Revit versions run side by side)
    env_ver = os.environ.get("REVIT_MCP_VERSION")
    if env_ver:
        try:
            with open(os.path.join(port_dir, f"port_{env_ver.strip()}.txt"), "r") as f:
                return f"http://localhost:{int(f.read().strip())}"
        except Exception:
            pass

    # 3. Most-recent port.txt
    try:
        with open(os.path.join(port_dir, "port.txt"), "r") as f:
            return f"http://localhost:{int(f.read().strip())}"
    except Exception:
        # 4. Fallback
        return f"http://localhost:{DEFAULT_PORT}"


def call_revit(path: str, body: dict | None = None, timeout: float | None = None) -> dict:
    """Send a request to the Revit addin HTTP bridge."""
    revit_url = get_revit_url()
    t = timeout if timeout is not None else TIMEOUT
    try:
        if body is not None:
            response = httpx.post(f"{revit_url}{path}", json=body, timeout=t)
        else:
            response = httpx.get(f"{revit_url}{path}", timeout=t)
        response.raise_for_status()
        return response.json()
    except httpx.ConnectError:
        return {"error": f"Cannot connect to Revit at {revit_url}. Make sure Revit is open and RevitMcpAddin is loaded."}
    except httpx.TimeoutException:
        return {"error": "Request to Revit timed out."}
    except Exception as e:
        return {"error": str(e)}


# ── Tools ─────────────────────────────────────────────────────────────────────

@mcp.tool()
def ping_revit() -> str:
    """Check if Revit is connected and responding."""
    result = call_revit("/ping")
    return json.dumps(result, ensure_ascii=False, indent=2)


@mcp.tool()
def get_active_view() -> str:
    """Get information about the currently active view in Revit."""
    result = call_revit("/active-view")
    return json.dumps(result, ensure_ascii=False, indent=2)


@mcp.tool()
def get_levels() -> str:
    """Get all levels in the Revit model with their elevations."""
    result = call_revit("/levels")
    return json.dumps(result, ensure_ascii=False, indent=2)


@mcp.tool()
def get_categories() -> str:
    """Get all element categories currently used in the Revit model."""
    result = call_revit("/categories")
    return json.dumps(result, ensure_ascii=False, indent=2)


@mcp.tool()
def get_elements(category: str = "", system: str = "", param_name: str = "",
                 param_value: str = "", limit: int = 500, offset: int = 0,
                 view_only: bool = False) -> str:
    """
    Get elements from the Revit model with optional filtering and pagination.

    SCOPE — choose the right one for the task:
      view_only=False (default) → searches the ENTIRE MODEL.
                                   Use for: counting, scheduling, data export,
                                   finding elements by parameter value.
      view_only=True            → searches only the ACTIVE VIEW.
                                   Use for: annotation tasks (tagging, dimensioning),
                                   anything where you need to know what is visible
                                   right now (e.g. "how many columns are in this view").

    Args:
        category:    Category to filter by e.g. "Pipes", "Ducts", "Walls", "Rooms",
                     "Structural Columns". Leave empty to get all elements.
        system:      MEP system filter — matches system abbreviation or name
                     e.g. "CHWS", "CHWR", "FP", "SA", "RA".
        param_name:  Filter by any parameter name (exact match).
        param_value: Value to match for param_name (partial, case-insensitive).
        limit:       Max elements to return per call. Default 500.
                     Use 0 for no limit (warning: may be very large).
        offset:      Skip first N elements — use for pagination when total > limit.
        view_only:   True = active view only. False = whole model (default).
    """
    body: dict = {"category": category}
    if system:         body["system"]      = system
    if param_name:     body["param_name"]  = param_name
    if param_value:    body["param_value"] = param_value
    if limit  != 0:    body["limit"]       = str(limit)
    if offset != 0:    body["offset"]      = str(offset)
    if view_only:      body["view_only"]   = "true"
    result = call_revit("/elements", body)
    return json.dumps(result, ensure_ascii=False, indent=2)


@mcp.tool()
def export_elements(category: str = "", system: str = "", params: str = "",
                    output_dir: str = "", format: str = "csv") -> str:
    """
    Export ALL elements to a CSV or JSON file on the user's Desktop.
    Use this when the dataset is too large to view directly in chat.

    Args:
        category:   Category to export e.g. "Pipes", "Ducts", "Walls".
                    Leave empty to export everything.
        system:     Filter by MEP system abbreviation e.g. "CHWS", "FP".
        params:     Comma-separated list of extra parameter names to include
                    e.g. "Diameter,Length,System Abbreviation".
        output_dir: Folder to save the file. Defaults to Desktop\\RevitExport.
        format:     "csv" (default, opens in Excel) or "json".

    Returns path to the exported file.
    """
    body: dict = {"category": category, "format": format}
    if system:     body["system"]      = system
    if params:     body["params"]      = params
    if output_dir: body["output_dir"]  = output_dir
    result = call_revit("/export/elements", body)
    return json.dumps(result, ensure_ascii=False, indent=2)


@mcp.tool()
def get_element_parameters(element_id: int) -> str:
    """
    Get all parameters of a specific element.

    Args:
        element_id: The integer ID of the Revit element.
    """
    result = call_revit("/element/parameters", {"id": element_id})
    return json.dumps(result, ensure_ascii=False, indent=2)


@mcp.tool()
def set_element_parameter(element_id: int, parameter: str, value: str) -> str:
    """
    Set a parameter value on a Revit element.

    Args:
        element_id: The integer ID of the Revit element.
        parameter: The parameter name (e.g. "Comments", "Mark", "Level").
        value: The new value as a string. Revit will convert to the correct type.
    """
    result = call_revit("/element/parameter/set", {
        "id": element_id,
        "parameter": parameter,
        "value": value
    })
    return json.dumps(result, ensure_ascii=False, indent=2)


@mcp.tool()
def get_selection() -> str:
    """Get the currently selected elements in Revit."""
    result = call_revit("/selection/get")
    return json.dumps(result, ensure_ascii=False, indent=2)


@mcp.tool()
def set_selection(element_ids: list[int]) -> str:
    """
    Select specific elements in Revit by their IDs.

    Args:
        element_ids: List of integer element IDs to select.
    """
    result = call_revit("/selection/set", {"ids": element_ids})
    return json.dumps(result, ensure_ascii=False, indent=2)


@mcp.tool()
def get_families() -> str:
    """Get all loaded families in the Revit model."""
    result = call_revit("/families")
    return json.dumps(result, ensure_ascii=False, indent=2)


@mcp.tool()
def get_element_curves(ids: list[int]) -> str:
    """
    Get the location-curve endpoints of line-based elements (detail items,
    pipes, ducts, walls, beams...) in millimetres.

    Args:
        ids: List of element IDs.

    Returns per element: x0_mm, y0_mm (start) and x1_mm, y1_mm (end),
    or an error note if the element has no location curve.
    """
    result = call_revit("/element/curves", {"ids": ids})
    return json.dumps(result, ensure_ascii=False, indent=2)


@mcp.tool()
def get_warnings() -> str:
    """
    Get all warnings currently present in the Revit model, grouped and categorised for analysis.

    Returns:
      - total_warnings: total count
      - summary: list of warning types sorted by frequency, each with:
          type_key       – short description of the warning type
          severity       – Error | Warning
          count          – how many instances of this warning
          total_elements – how many elements are affected
          categories     – which Revit categories are involved
      - warnings: full detail list, each with:
          description        – full warning text
          severity
          failing_elements   – list of {id, category, name}
          additional_elements – related elements
          total_elements

    Use summary first to understand the landscape, then drill into specific warnings
    using the element IDs to investigate or fix issues.
    """
    result = call_revit("/warnings")
    return json.dumps(result, ensure_ascii=False, indent=2)


# ── Write tools ───────────────────────────────────────────────────────────────

@mcp.tool()
def get_element_types(category: str) -> str:
    """
    Get available element types for a category. Use this before creating elements
    to find valid typeId/familySymbolId values.

    Args:
        category: e.g. "Walls", "Floors", "Columns", "Beams", "Roofs", "Ceilings"
    """
    result = call_revit("/types", {"category": category})
    return json.dumps(result, ensure_ascii=False, indent=2)


@mcp.tool()
def create_wall(
    start_x: float, start_y: float,
    end_x: float,   end_y: float,
    level_id: int,
    height_mm: float = 3000.0,
    wall_type_id: int | None = None,
    start_z_mm: float = 0.0,
    end_z_mm: float = 0.0,
    structural: bool = False,
) -> str:
    """
    Create a wall between two points.

    Args:
        start_x / start_y: Start point in mm (plan coordinates).
        end_x   / end_y:   End point in mm.
        level_id:          Element ID of the base Level.
        height_mm:         Wall height in mm (default 3000).
        wall_type_id:      Element ID of WallType. Uses project default if omitted.
        start_z_mm / end_z_mm: Z offset from level in mm (usually 0).
        structural:        True for structural wall.
    """
    result = call_revit("/create/wall", {
        "start": {"x": start_x, "y": start_y, "z": start_z_mm},
        "end":   {"x": end_x,   "y": end_y,   "z": end_z_mm},
        "levelId": level_id,
        "height": height_mm,
        "wallTypeId": wall_type_id,
        "structural": structural,
    })
    return json.dumps(result, ensure_ascii=False, indent=2)


@mcp.tool()
def create_floor(
    points: list[dict],
    level_id: int,
    floor_type_id: int | None = None,
    elevation_offset_mm: float = 0.0,
) -> str:
    """
    Create a floor slab from a polygon (list of XY points).

    Args:
        points: List of {"x": float, "y": float} dicts in mm, forming a closed polygon.
                Example: [{"x":0,"y":0},{"x":5000,"y":0},{"x":5000,"y":4000},{"x":0,"y":4000}]
        level_id:           Element ID of the base Level.
        floor_type_id:      Element ID of FloorType. Uses project default if omitted.
        elevation_offset_mm: Offset from level elevation in mm.
    """
    result = call_revit("/create/floor", {
        "points": points,
        "levelId": level_id,
        "floorTypeId": floor_type_id,
        "elevation": elevation_offset_mm,
    })
    return json.dumps(result, ensure_ascii=False, indent=2)


@mcp.tool()
def create_level(elevation_mm: float, name: str | None = None) -> str:
    """
    Create a new Level at the specified elevation.

    Args:
        elevation_mm: Elevation from project base point in mm.
        name:         Optional level name (e.g. "Level 3"). Auto-named if omitted.
    """
    result = call_revit("/create/level", {"elevation": elevation_mm, "name": name})
    return json.dumps(result, ensure_ascii=False, indent=2)


@mcp.tool()
def create_grid(
    start_x: float, start_y: float,
    end_x: float,   end_y: float,
    name: str | None = None,
) -> str:
    """
    Create a grid line between two points.

    Args:
        start_x / start_y: Start point in mm.
        end_x   / end_y:   End point in mm.
        name: Grid name (e.g. "A", "1"). Auto-named if omitted.
    """
    result = call_revit("/create/grid", {
        "start": {"x": start_x, "y": start_y},
        "end":   {"x": end_x,   "y": end_y},
        "name": name,
    })
    return json.dumps(result, ensure_ascii=False, indent=2)


@mcp.tool()
def place_column(
    x: float, y: float,
    level_id: int,
    family_symbol_id: int,
    height_mm: float | None = None,
    structural: bool = True,
) -> str:
    """
    Place a column family instance at a point.
    Use get_element_types("Columns") first to find valid family_symbol_id values.

    Args:
        x / y:             Position in mm (plan coordinates).
        level_id:          Element ID of the base Level.
        family_symbol_id:  Element ID of the column FamilySymbol.
        height_mm:         Column height in mm. Uses type default if omitted.
        structural:        True for structural column (default).
    """
    result = call_revit("/create/column", {
        "x": x, "y": y,
        "levelId": level_id,
        "familySymbolId": family_symbol_id,
        "height": height_mm,
        "structural": structural,
    })
    return json.dumps(result, ensure_ascii=False, indent=2)


@mcp.tool()
def create_beam(
    start_x: float, start_y: float,
    end_x: float,   end_y: float,
    level_id: int,
    family_symbol_id: int,
    start_z_mm: float | None = None,
    end_z_mm: float | None = None,
) -> str:
    """
    Create a structural beam between two points.
    Use get_element_types("Beams") first to find valid family_symbol_id values.

    Args:
        start_x / start_y: Start point in mm.
        end_x   / end_y:   End point in mm.
        level_id:          Element ID of the Level the beam sits on.
        family_symbol_id:  Element ID of the beam FamilySymbol.
        start_z_mm / end_z_mm: Z elevation in mm. Uses level elevation if omitted.
    """
    result = call_revit("/create/beam", {
        "start": {"x": start_x, "y": start_y, "z": start_z_mm},
        "end":   {"x": end_x,   "y": end_y,   "z": end_z_mm},
        "levelId": level_id,
        "familySymbolId": family_symbol_id,
    })
    return json.dumps(result, ensure_ascii=False, indent=2)


@mcp.tool()
def create_room(
    x: float, y: float,
    level_id: int,
    name: str | None = None,
    number: str | None = None,
) -> str:
    """
    Create a room at a point inside an existing room boundary (walls must already form a closed boundary).

    Args:
        x / y:    Point inside the room boundary in mm.
        level_id: Element ID of the Level.
        name:     Room name (e.g. "Bedroom").
        number:   Room number (e.g. "101").
    """
    result = call_revit("/create/room", {
        "x": x, "y": y,
        "levelId": level_id,
        "name": name,
        "number": number,
    })
    return json.dumps(result, ensure_ascii=False, indent=2)


@mcp.tool()
def delete_elements(element_ids: list[int]) -> str:
    """
    Delete elements from the Revit model by their IDs.

    Args:
        element_ids: List of integer element IDs to delete.
    """
    result = call_revit("/element/delete", {"ids": element_ids})
    return json.dumps(result, ensure_ascii=False, indent=2)


@mcp.tool()
def move_element(
    element_id: int,
    dx_mm: float = 0.0,
    dy_mm: float = 0.0,
    dz_mm: float = 0.0,
) -> str:
    """
    Move an element by an offset vector.

    Args:
        element_id: Element ID to move.
        dx_mm / dy_mm / dz_mm: Translation offset in mm.
    """
    result = call_revit("/element/move", {
        "id": element_id,
        "dx": dx_mm,
        "dy": dy_mm,
        "dz": dz_mm,
    })
    return json.dumps(result, ensure_ascii=False, indent=2)


# ── Annotation tools ──────────────────────────────────────────────────────────

@mcp.tool()
def get_tag_types() -> str:
    """
    Get all tag family types loaded in the project.
    Use the returned id as tag_type_id in tag_element / tag_category.
    """
    result = call_revit("/tag/types")
    return json.dumps(result, ensure_ascii=False, indent=2)


@mcp.tool()
def tag_element(
    element_id: int,
    tag_type_id: int | None = None,
    offset_x_mm: float = 0.0,
    offset_y_mm: float = 500.0,
    has_leader: bool = False,
) -> str:
    """
    Place a tag on a single element in the active view.

    Args:
        element_id:    ID of the element to tag.
        tag_type_id:   Tag family symbol ID. Auto-selected by category if omitted.
                       Use get_tag_types() to browse available tags.
        offset_x_mm:   Horizontal offset of the tag label from element center (mm).
        offset_y_mm:   Vertical offset of the tag label from element center (mm). Default 500.
        has_leader:    Whether to draw a leader line from tag to element.
    """
    result = call_revit("/tag/element", {
        "id": element_id,
        "tagTypeId": tag_type_id,
        "offsetX": offset_x_mm,
        "offsetY": offset_y_mm,
        "hasLeader": has_leader,
    })
    return json.dumps(result, ensure_ascii=False, indent=2)


@mcp.tool()
def tag_all_in_view(
    category: str,
    tag_type_id: int | None = None,
    offset_x_mm: float = 0.0,
    offset_y_mm: float = 500.0,
    has_leader: bool = False,
) -> str:
    """
    Tag all elements of a category visible in the active view.

    Args:
        category:      Category to tag, e.g. "Doors", "Windows", "Rooms",
                       "Walls", "Columns", "Furniture".
        tag_type_id:   Tag family symbol ID. Auto-selected if omitted.
        offset_x_mm:   Tag label X offset from element center (mm).
        offset_y_mm:   Tag label Y offset from element center (mm).
        has_leader:    Whether to draw leader lines.
    """
    result = call_revit("/tag/category", {
        "category": category,
        "tagTypeId": tag_type_id,
        "offsetX": offset_x_mm,
        "offsetY": offset_y_mm,
        "hasLeader": has_leader,
    })
    return json.dumps(result, ensure_ascii=False, indent=2)


@mcp.tool()
def dimension_chain(
    element_ids: list[int],
    direction: str,
    offset_mm: float = 1000.0,
) -> str:
    """
    Create a dimension chain across a series of walls or grid lines.

    Typical use: dimension a row of rooms, or grid-to-grid overall dimensions.

    Args:
        element_ids: Ordered list of wall or grid element IDs to dimension across.
        direction:   "x" to dimension horizontally, "y" to dimension vertically.
        offset_mm:   Distance the dimension line sits from the elements (mm). Default 1000.

    Example — dimension 3 walls along X axis:
        dimension_chain([wall1_id, wall2_id, wall3_id], direction="x", offset_mm=1200)
    """
    result = call_revit("/dimension/chain", {
        "elementIds": element_ids,
        "direction": direction,
        "offset": offset_mm,
    })
    return json.dumps(result, ensure_ascii=False, indent=2)


@mcp.tool()
def dimension_element(
    element_id: int,
    direction: str,
    offset_mm: float = 800.0,
) -> str:
    """
    Create a dimension showing the overall size of a single element (e.g. wall thickness, room width).

    Args:
        element_id:  ID of the element to dimension.
        direction:   "x" for width (horizontal), "y" for depth (vertical).
        offset_mm:   Distance the dimension line sits from the element (mm). Default 800.
    """
    result = call_revit("/dimension/element", {
        "id": element_id,
        "direction": direction,
        "offset": offset_mm,
    })
    return json.dumps(result, ensure_ascii=False, indent=2)


# ── Annotation arrange tools ──────────────────────────────────────────────────

@mcp.tool()
def get_tags_in_view() -> str:
    """
    Get all tags placed in the active view with their positions and bounding boxes.

    Returns for each tag:
      - id, taggedElementId, taggedName, category
      - x_mm / y_mm  : position of tag head in project coordinates (mm)
      - hasLeader, isOrphaned
      - bbox (minX/minY/maxX/maxY in mm) — use this for overlap detection

    Typical workflow:
      1. Place tags with tag_all_in_view or tag_element
      2. Call get_tags_in_view to see positions
      3. Call check_annotation_overlaps to find collisions
      4. Call move_tag to fix them
    """
    result = call_revit("/annotation/tags")
    return json.dumps(result, ensure_ascii=False, indent=2)


@mcp.tool()
def move_tag(
    tag_id: int,
    x_mm: float | None = None,
    y_mm: float | None = None,
    dx_mm: float = 0.0,
    dy_mm: float = 0.0,
) -> str:
    """
    Move a tag to a new position.

    Args:
        tag_id:  Element ID of the IndependentTag to move.
        x_mm:    Absolute X of tag head in mm (use together with y_mm).
        y_mm:    Absolute Y of tag head in mm (use together with x_mm).
        dx_mm:   Relative horizontal offset in mm (used when x_mm is not given).
        dy_mm:   Relative vertical offset in mm (used when y_mm is not given).

    Example — nudge tag 500 mm to the right:
        move_tag(tag_id=12345, dx_mm=500)

    Example — move tag to exact position:
        move_tag(tag_id=12345, x_mm=15000, y_mm=8000)
    """
    body: dict = {"id": tag_id}
    if x_mm is not None: body["x"] = x_mm
    if y_mm is not None: body["y"] = y_mm
    if dx_mm != 0.0: body["dx"] = dx_mm
    if dy_mm != 0.0: body["dy"] = dy_mm
    result = call_revit("/annotation/tag/move", body)
    return json.dumps(result, ensure_ascii=False, indent=2)


@mcp.tool()
def set_tag_leader(tag_id: int, has_leader: bool = True) -> str:
    """
    Show or hide the leader line on a tag.

    Args:
        tag_id:     Element ID of the IndependentTag.
        has_leader: True to show the leader line (default), False to hide it.
    """
    result = call_revit("/annotation/tag/leader", {
        "id": tag_id,
        "hasLeader": has_leader,
    })
    return json.dumps(result, ensure_ascii=False, indent=2)


@mcp.tool()
def set_tag_orientation(
    orientation: str = "Horizontal",
    category: str = "",
    tag_id: int = 0,
) -> str:
    """
    Fix tag text orientation — set tags to Horizontal or Vertical.

    Use this when pipe tags (or any tags) are showing rotated/vertical text
    and you want them all to read horizontally.

    Args:
        orientation : "Horizontal" (default) or "Vertical".
        category    : Filter by element category, e.g. "Pipes", "Ducts",
                      "Structural Columns". Leave empty to fix ALL tags in view.
        tag_id      : Fix a single specific tag by its Element ID.
                      If provided, category is ignored.

    Examples:
        Fix all pipe tags → set_tag_orientation("Horizontal", "Pipes")
        Fix everything   → set_tag_orientation("Horizontal")
        Fix one tag      → set_tag_orientation("Horizontal", tag_id=4879666)
    """
    body: dict = {"orientation": orientation}
    if tag_id:
        body["id"] = tag_id
    elif category:
        body["category"] = category
    result = call_revit("/annotation/tag/orientation", body)
    return json.dumps(result, ensure_ascii=False, indent=2)


@mcp.tool()
def get_dimensions_in_view() -> str:
    """
    Get all dimensions placed in the active view with their positions, values and bounding boxes.

    Returns for each dimension:
      - id, value (displayed text)
      - segments: list of individual segment values for multi-segment chains
      - lineStart / lineEnd: endpoints of the dimension line in mm
      - bbox (minX/minY/maxX/maxY in mm) — for overlap detection

    Typical workflow:
      1. Run Auto Dim or dimension_chain
      2. Call get_dimensions_in_view to inspect results
      3. Call check_annotation_overlaps to find overlapping dims
      4. Call move_dimension to space them out
    """
    result = call_revit("/annotation/dimensions")
    return json.dumps(result, ensure_ascii=False, indent=2)


@mcp.tool()
def move_dimension(
    dimension_id: int,
    dx_mm: float = 0.0,
    dy_mm: float = 0.0,
) -> str:
    """
    Move a dimension line by an offset vector.

    Args:
        dimension_id: Element ID of the Dimension to move.
        dx_mm:        Horizontal offset in mm.
        dy_mm:        Vertical offset in mm.
                      Use positive dy to push a horizontal dim line upward,
                      negative dy to push it downward.

    Example — push dimension line 500 mm further from the building:
        move_dimension(dimension_id=99999, dy_mm=-500)
    """
    result = call_revit("/annotation/dimension/move", {
        "id": dimension_id,
        "dx": dx_mm,
        "dy": dy_mm,
    })
    return json.dumps(result, ensure_ascii=False, indent=2)


@mcp.tool()
def check_annotation_overlaps() -> str:
    """
    Scan the active view for overlapping annotations (tags and dimensions).

    Compares the bounding boxes of every tag and dimension.
    Returns a list of overlapping pairs with overlap sizes in mm.

    Use this after placing tags or dimensions to find collisions, then
    fix them with move_tag or move_dimension.

    Returns:
        totalAnnotations: total tag + dimension count in view
        overlapCount:     number of overlapping pairs found
        overlaps:         list of { a: {id, type}, b: {id, type},
                                    overlapX_mm, overlapY_mm }
    """
    result = call_revit("/annotation/overlaps")
    return json.dumps(result, ensure_ascii=False, indent=2)


# ── Annotation style: learn / save / load / apply ────────────────────────────

@mcp.tool()
def analyze_annotation_style() -> str:
    """
    Analyse how tags and dimensions are placed in the active view and return
    per-category statistics.

    For each tagged category (e.g. "Pipes", "Structural Columns") you get:
      - offsetX_mm / offsetY_mm : average offset of tag head from element centre
      - stdDevX_mm / stdDevY_mm : spread — low = very consistent, high = mixed
      - hasLeader                : whether leader lines are typically used
      - sampleCount              : how many samples were measured

    For dimensions:
      - linePositions_mm : where the dim lines sit (along the perpendicular axis)
      - avgSpacing_mm    : typical gap between stacked dim lines

    Call this while a view with existing, correctly-placed annotations is active.
    Then call save_annotation_style() to store it for the whole team.
    """
    result = call_revit("/annotation/style/analyze")
    return json.dumps(result, ensure_ascii=False, indent=2)


@mcp.tool()
def save_annotation_style(style_name: str = "Default", notes: str = "") -> str:
    """
    Analyse the active view and save the annotation style to a JSON file
    stored NEXT TO the .rvt file — so it travels with the project and the
    whole team can use it.

    Run this once on a view that already has correctly-placed tags and dimensions.

    Args:
        style_name : A label for this style, e.g. "MEP Plan" or "Structural".
        notes      : Optional description, e.g. "Based on floor plan A-101".

    The saved file is named  <ProjectName>_mcp_style.json
    and lives in the same folder as the Revit model.
    """
    result = call_revit("/annotation/style/save", {
        "styleName": style_name,
        "notes": notes,
    })
    return json.dumps(result, ensure_ascii=False, indent=2)


@mcp.tool()
def load_annotation_style() -> str:
    """
    Load the annotation style that was previously saved for this Revit project.

    Returns the full style JSON including:
      - styleName, savedBy, savedAt
      - tagStyles per category (offsets, leader, sample count)
      - dimensionStyle (spacing)

    Use this to review the current project style before applying it,
    or to pass the offset values to other tools like tag_element.
    """
    result = call_revit("/annotation/style/load")
    return json.dumps(result, ensure_ascii=False, indent=2)


@mcp.tool()
def apply_annotation_style(
    category: str,
    only_untagged: bool = True,
) -> str:
    """
    Place tags on elements using the project's saved annotation style
    (learned from existing drawings).

    Automatically uses the correct offset and leader setting from the style file,
    so every new tag matches the project standard.

    Args:
        category     : Element category to tag, e.g. "Pipes", "Ducts",
                       "Structural Columns", "Walls", "Doors".
                       Must match a category that exists in the saved style.
        only_untagged: If True (default), skip elements that already have a tag.
                       Set False to retag everything (e.g. after style update).

    Workflow:
        1. Open a view with correctly-placed tags → analyze_annotation_style()
        2. save_annotation_style()
        3. Open any new view → apply_annotation_style("Pipes")
        → Tags land exactly where the project standard says they should be.
    """
    result = call_revit("/annotation/style/apply", {
        "category": category,
        "onlyUntagged": only_untagged,
    })
    return json.dumps(result, ensure_ascii=False, indent=2)


@mcp.tool()
def analyze_all_views_style() -> str:
    """
    Analyse annotation conventions across ALL plan, section, and elevation views
    in the currently open Revit project — not just the active view.

    This gives a much richer statistical sample than analyze_annotation_style(),
    because it aggregates data from every sheet/view in the model.

    Returns the same format as analyze_annotation_style() but with:
      - viewsAnalyzed   : how many views were included
      - totalTagCount   : total tags measured across all views
      - totalDimCount   : total dimensions measured
      - viewsIncluded   : list of view names that contributed data

    Use this when learning from a completed project:
      1. Open the finished Revit model (any view is fine — it scans all of them)
      2. analyze_all_views_style()   ← get rich statistics
      3. save_annotation_style()     ← persist to _mcp_style.json
      4. Optionally merge with other projects using merge_annotation_styles()

    Filters out outlier offsets > 5 m to avoid skewing from misplaced/detached tags.
    Only categories with ≥ 2 samples are included in the output.
    """
    result = call_revit("/annotation/style/analyze_all")
    return json.dumps(result, ensure_ascii=False, indent=2)


@mcp.tool()
def merge_annotation_styles(
    style_files: list[str],
    output_path: str,
    master_name: str = "Office Convention",
) -> str:
    """
    Merge multiple _mcp_style.json files (one per completed project) into a
    single master convention file.

    Each project's data is weighted by sample count, so larger/more annotated
    projects have more influence on the final averages.

    Args:
        style_files : Full paths to the _mcp_style.json files you want to merge.
                      Example: ["C:/Projects/A.json", "C:/Projects/B.json"]
        output_path : Where to write the master file, e.g.
                      "C:/SharedDrive/OfficeConvention/master_mcp_style.json"
        master_name : Label for this master style, e.g. "MEP Office Standard 2026".

    Returns:
        categoriesMerged : how many categories were combined
        sourceProjects   : which projects contributed
        tagStyles        : the merged per-category offsets

    Typical workflow:
        For each finished project:
            1. Open in Revit → analyze_all_views_style() → save_annotation_style()
        Then once:
            2. merge_annotation_styles(["proj1.json","proj2.json",...], "master.json")
        Then when starting a new project:
            3. Copy master.json as <NewProject>_mcp_style.json → apply_annotation_style()
    """
    result = call_revit("/annotation/style/merge", {
        "files": style_files,
        "outputPath": output_path,
        "masterName": master_name,
    })
    return json.dumps(result, ensure_ascii=False, indent=2)


# ── CAD geometry + Detail Item tools ─────────────────────────────────────────

@mcp.tool()
def read_cad_geometry() -> str:
    """
    Read all CAD import geometry from the active view.

    Returns circles and lines extracted from every ImportInstance (.dwg)
    visible in the currently active view — no need to specify which file.

    Circles (r_mm, x, y, layer) → rebar cross-section dots / symbols
    Lines  (x0,y0,x1,y1, len, layer) → rebar longitudinal bars, stirrups, outlines

    All coordinates are in mm in Revit project space.

    Typical workflow:
      1. Open the callout/detail view that contains the CAD rebar drawing
      2. read_cad_geometry()  ← get circle positions (= rebar dots)
      3. get_detail_item_types() ← find the right Detail Item family
      4. place_detail_item(familySymbolId, points=[...]) ← batch-place at circle centres
    """
    result = call_revit("/cad/geometry", timeout=90.0)
    return json.dumps(result, ensure_ascii=False, indent=2)


@mcp.tool()
def get_detail_item_types() -> str:
    """
    List all Detail Item (Detail Component) family types loaded in the project.

    Returns: id, family, type, display name.
    Use the id as familySymbolId in place_detail_item().
    """
    result = call_revit("/detail/item/types")
    return json.dumps(result, ensure_ascii=False, indent=2)


@mcp.tool()
def place_detail_item(
    family_symbol_id: int,
    points: list[dict] | None = None,
    x: float = 0.0,
    y: float = 0.0,
) -> str:
    """
    Place one or more Detail Item family instances in the active view.

    Use this after read_cad_geometry() to place rebar detail symbols
    at the positions of circles found in the CAD drawing.

    Args:
        family_symbol_id : Element ID of the FamilySymbol to place.
                           Get this from get_detail_item_types().
        points           : List of {"x": float, "y": float} dicts (mm).
                           Use this for batch placement (e.g. all rebar dots at once).
                           Example: [{"x": 12500, "y": 8300}, {"x": 12800, "y": 8300}]
        x / y            : Single point in mm — used when placing just one item
                           and points is not provided.

    Returns:
        placed : number of items successfully placed
        ids    : element IDs of the placed instances
        failed : number of failures (with error messages)

    Example — place rebar symbol at all circle centres from CAD:
        circles = read_cad_geometry()["circles"]
        pts = [{"x": c["x"], "y": c["y"]} for c in circles if c["r_mm"] < 20]
        place_detail_item(family_symbol_id=99999, points=pts)
    """
    body: dict = {"familySymbolId": family_symbol_id}
    if points:
        body["points"] = points
    else:
        body["x"] = x
        body["y"] = y
    result = call_revit("/detail/item/place", body)
    return json.dumps(result, ensure_ascii=False, indent=2)


@mcp.tool()
def place_detail_item_line(
    family_symbol_id: int,
    lines: list[dict],
) -> str:
    """
    Place one or more LINE-BASED Detail Item family instances in the active view.

    Use this for families that require a start and end point, such as Tendon families.

    Args:
        family_symbol_id : Element ID of the FamilySymbol to place.
                           Get this from get_detail_item_types().
        lines            : List of {"x0", "y0", "x1", "y1"} dicts (mm).
                           x0,y0 = start point (bottom/left)
                           x1,y1 = end point (top/right)
                           Example: [{"x0": 1000, "y0": 2000, "x1": 1000, "y1": 8000}]

    Returns:
        placed : number of items successfully placed
        ids    : element IDs of the placed instances
        failed : number of failures (with error messages)

    Example — place tendon from CAD:
        place_detail_item_line(
            family_symbol_id=1570727,
            lines=[{"x0": -411629, "y0": 18243, "x1": -411629, "y1": 23293}]
        )
    """
    result = call_revit("/detail/item/place-line", {
        "family_symbol_id": family_symbol_id,
        "lines": lines,
    })
    return json.dumps(result, ensure_ascii=False, indent=2)


# ── Tendon CAD analyzer ──────────────────────────────────────────────────────

@mcp.tool()
def read_cad_tendons() -> str:
    """
    Analyse CAD blocks in the active view and classify each block as a Tendon
    detail item (line-based).

    For every CAD block the analyzer:
      1. Finds the longest line = tendon body → H or V orientation.
      2. Splits remaining geometry at the body midpoint into start/end groups.
      3. Counts unique polygon vertices → 3 = Triangle, 4 = Diamond (inner shape).
      4. Detects end-cap style: a perpendicular bar = Dead, converging arrow = Live.
      5. Maps (startType, endType, shape) to the correct FamilySymbol ID.
      6. Returns placement endpoints = rightmost point of each end-cap symbol group.

    Family symbol IDs used (family "Tendon"):
      Dead→Live  Diamond  : 1570727
      Dead→Live  Triangle : 1570779
      Live→Dead  Diamond  : 1575413
      Live→Dead  Triangle : 1574587
      Live→Live  Diamond  : 1570881
      Live→Live  Triangle : 1570830

    Returns:
        count       : number of tendons found
        skipped     : number of blocks that could not be classified
        tendons     : list of tendon objects, each with:
                        x0,y0,x1,y1        – placement line endpoints (mm)
                        orientation         – "H" or "V"
                        body_len_mm         – body length
                        startType, endType  – "Dead" or "Live"
                        shape               – "Diamond" or "Triangle"
                        family_symbol_id    – ID to pass to place_detail_item_line()
        skipReasons : up to 20 reasons why blocks were skipped

    Typical workflow:
        1. t = read_cad_tendons()
        2. Group tendons by family_symbol_id
        3. For each group: place_detail_item_line(family_symbol_id, lines=[...])
    """
    result = call_revit("/cad/tendons")
    return json.dumps(result, ensure_ascii=False, indent=2)


# ── Schedule tools ────────────────────────────────────────────────────────────

@mcp.tool()
def list_schedules() -> str:
    """
    List all schedules (ViewSchedule) in the Revit project.

    Returns for each schedule:
      - id         : element ID (use in get_schedule / export_schedule)
      - name       : schedule name as shown in the Project Browser
      - category   : which element category the schedule is based on
      - fieldCount : number of columns currently in the schedule

    Use this first to discover existing schedules, then call get_schedule()
    to read the actual data rows.
    """
    result = call_revit("/schedule/list")
    return json.dumps(result, ensure_ascii=False, indent=2)


@mcp.tool()
def get_schedule(schedule_id: int) -> str:
    """
    Read the data from an existing Revit schedule.

    Returns:
      - name        : schedule name
      - fields      : list of column header names
      - rows        : 2-D list of cell values (strings)
      - rowCount    : number of data rows
      - columnCount : number of columns

    Args:
        schedule_id: Element ID of the ViewSchedule (from list_schedules()).

    Tip: For very large schedules, use export_schedule() to get a CSV file instead.
    """
    result = call_revit("/schedule/get", {"id": schedule_id})
    return json.dumps(result, ensure_ascii=False, indent=2)


@mcp.tool()
def get_schedulable_fields(category: str) -> str:
    """
    Get all parameter fields that can be added to a schedule for a given category.

    Use this before create_schedule() to discover the exact field names
    you can include.

    Args:
        category: Revit category name, e.g. "Pipes", "Ducts", "Walls",
                  "Doors", "Windows", "Rooms", "Structural Columns".
                  Use get_categories() if unsure of the exact name.

    Returns a list of { name, parameterId } objects.
    """
    result = call_revit("/schedule/fields", {"category": category})
    return json.dumps(result, ensure_ascii=False, indent=2)


@mcp.tool()
def create_schedule(
    category: str,
    name: str = "",
    fields: list[str] | None = None,
) -> str:
    """
    Create a new schedule (ViewSchedule) in the Revit project.

    Args:
        category : Revit category to schedule, e.g. "Pipes", "Ducts",
                   "Walls", "Doors", "Windows", "Rooms",
                   "Structural Columns", "Mechanical Equipment".
                   Use get_categories() to see all available categories.
        name     : Name for the new schedule view. Auto-named if empty.
        fields   : List of parameter names to add as columns, e.g.
                   ["Size", "Length", "System Abbreviation", "Level"].
                   Use get_schedulable_fields(category) to see valid names.
                   If omitted, the first 8 available fields are added automatically.

    Returns:
        id       : element ID of the new schedule
        name     : final schedule name (may differ if name was taken)
        fields   : list of column names that were added
        message  : summary

    Example — pipe schedule:
        create_schedule("Pipes", "Pipe Schedule",
                        ["Size", "Length", "System Abbreviation", "Comments"])
    """
    body: dict = {"category": category}
    if name:
        body["name"] = name
    if fields:
        body["fields"] = fields
    result = call_revit("/schedule/create", body)
    return json.dumps(result, ensure_ascii=False, indent=2)


@mcp.tool()
def export_schedule(
    schedule_id: int,
    output_dir: str = "",
    format: str = "csv",
) -> str:
    """
    Export an existing Revit schedule to a CSV or JSON file.

    Useful for large schedules that are too big to view in chat,
    or when you want to open the data in Excel.

    Args:
        schedule_id : Element ID of the ViewSchedule (from list_schedules()).
        output_dir  : Folder to save the file. Defaults to Desktop\\RevitExport.
        format      : "csv" (default, Excel-friendly with BOM) or "json".

    Returns:
        scheduleName : name of the exported schedule
        rows         : number of data rows exported
        columns      : number of columns
        file         : full path to the saved file
    """
    body: dict = {"id": schedule_id, "format": format}
    if output_dir:
        body["output_dir"] = output_dir
    result = call_revit("/schedule/export", body)
    return json.dumps(result, ensure_ascii=False, indent=2)


# ── CAD text reader ───────────────────────────────────────────────────────────

@mcp.tool()
def read_cad_text(file_path: str = "") -> str:
    """
    Read text labels (TEXT / MTEXT) from a DWG/DXF file.

    Uses ezdxf to parse the file directly — returns every text entity
    with its position (x, y in DWG drawing units) and content.

    Typical use: match labels like "10DB25" to nearby circle positions
    from read_cad_geometry(), so you know which circles = which rebar size.

    Args:
        file_path : Full path to the DWG or DXF file on disk.
                    If omitted, tries to find it via Revit (may be slow).

    Workflow:
      1. read_cad_geometry()       → get circle positions + cadFilePaths
      2. read_cad_text(file_path)  → get label positions + content
      3. Match labels to circle groups by proximity
      4. place_detail_item() with correct family for each group
    """
    try:
        import ezdxf
    except ImportError:
        return json.dumps({"error": "ezdxf not installed. Add --with ezdxf to claude_desktop_config.json."})

    # If no path given, ask Revit for the path (lightweight call)
    if not file_path:
        geo = call_revit("/cad/files", timeout=15.0)
        if "error" not in geo:
            paths = geo.get("cadFilePaths", {})
            file_path = next((p for p in paths.values() if p), "")
        if not file_path:
            return json.dumps({"error": "No file_path provided and could not get it from Revit. "
                                        "Pass file_path explicitly, e.g. read_cad_text('C:\\\\path\\\\to\\\\file.dwg')"})

    try:
        doc_dxf = ezdxf.readfile(file_path)
    except Exception as e:
        return json.dumps({"error": f"Cannot read file '{file_path}': {e}"})

    msp = doc_dxf.modelspace()
    all_texts = []

    for entity in msp:
        if entity.dxftype() not in ("TEXT", "MTEXT"):
            continue
        try:
            ins = entity.dxf.insert
            txt = entity.plain_mtext() if entity.dxftype() == "MTEXT" else entity.dxf.text
            if txt and txt.strip():
                all_texts.append({
                    "content": txt.strip(),
                    "x": round(float(ins.x), 1),
                    "y": round(float(ins.y), 1),
                })
        except Exception:
            continue

    return json.dumps({
        "file":      file_path,
        "textCount": len(all_texts),
        "texts":     all_texts,
        "note":      "x/y are in DWG drawing units. Compare relative positions to "
                     "circle x/y from read_cad_geometry() to match labels to groups.",
    }, ensure_ascii=False, indent=2)


# ── Entry point ───────────────────────────────────────────────────────────────

if __name__ == "__main__":
    print("revit-bridge: calling mcp.run()", file=sys.stderr, flush=True)
    mcp.run(transport="stdio")
