using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.UI;
using Newtonsoft.Json;

namespace RevitMcpAddin
{
    public static class RevitCommandRouter
    {
        public static string Route(UIApplication app, string method, string path, string body)
        {
            var doc = app.ActiveUIDocument?.Document;

            switch (path)
            {
                case "/ping":
                    return "{\"status\": \"ok\", \"revit\": true}";

                case "/active-view":
                    return GetActiveView(doc);

                case "/levels":
                    return GetLevels(doc);

                case "/categories":
                    return GetCategories(doc);

                case "/elements":
                    return GetElementsByCategory(doc, body);

                case "/element/parameters":
                    return GetElementParameters(doc, body);

                case "/element/curves":
                    return GetElementCurves(doc, body);

                case "/element/parameter/set":
                    return SetParameter(doc, body);

                case "/selection/get":
                    return GetSelection(app);

                case "/selection/set":
                    return SetSelection(app, doc, body);

                case "/families":
                    return GetFamilies(doc);

                case "/warnings":
                    return GetWarnings(doc);

                case "/types":
                    return GetTypes(doc, body);

                case "/create/wall":
                    return CreateWall(doc, body);

                case "/create/floor":
                    return CreateFloor(doc, body);

                case "/create/level":
                    return CreateLevel(doc, body);

                case "/create/grid":
                    return CreateGrid(doc, body);

                case "/create/column":
                    return PlaceColumn(doc, body);

                case "/create/room":
                    return CreateRoom(doc, body);

                case "/create/beam":
                    return CreateBeam(doc, body);

                case "/element/delete":
                    return DeleteElements(doc, body);

                case "/element/move":
                    return MoveElement(doc, body);

                case "/tag/element":
                    return TagElement(doc, app, body);

                case "/tag/category":
                    return TagCategory(doc, app, body);

                case "/tag/types":
                    return GetTagTypes(doc, body);

                case "/dimension/chain":
                    return CreateDimensionChain(doc, app, body);

                case "/dimension/element":
                    return DimensionElement(doc, app, body);

                case "/export/elements":
                    return ExportElements(doc, body);

                // ── Annotation read/write ────────────────────────────────
                case "/annotation/tags":
                    return GetTagsInView(doc);

                case "/annotation/tag/move":
                    return MoveTag(doc, body);

                case "/annotation/tag/leader":
                    return SetTagLeader(doc, body);

                case "/annotation/tag/orientation":
                    return SetTagOrientation(doc, body);

                case "/annotation/dimensions":
                    return GetDimensionsInView(doc);

                case "/annotation/dimension/move":
                    return MoveDimension(doc, body);

                case "/annotation/overlaps":
                    return CheckAnnotationOverlaps(doc);

                // ── Annotation style (learn / save / load / apply) ───────
                case "/annotation/style/analyze":
                    return AnnotationStyleAnalyze(doc);

                case "/annotation/style/analyze_all":
                    return AnnotationStyleAnalyzeAll(doc);

                case "/annotation/style/save":
                    return AnnotationStyleSave(doc, body);

                case "/annotation/style/merge":
                    return AnnotationStyleMerge(body);

                case "/annotation/style/load":
                    return AnnotationStyleLoad(doc);

                case "/annotation/style/apply":
                    return AnnotationStyleApply(doc, body);

                // ── CAD / Detail Items ───────────────────────────────
                case "/cad/geometry":
                    return ReadCadGeometry(doc, app);

                case "/detail/item/types":
                    return GetDetailItemTypes(doc);

                case "/detail/item/place":
                    return PlaceDetailItem(doc, app, body);

                case "/detail/item/place-line":
                    return PlaceDetailItemLine(doc, app, body);

                case "/cad/tendons":
                    return ReadCadTendons(doc, app);

                case "/cad/tendons/debug":
                    return DebugCadTendons(doc, app);

                // ── Schedules ────────────────────────────────────────
                case "/schedule/list":
                    return GetSchedules(doc);

                case "/schedule/get":
                    return GetScheduleData(doc, body);

                case "/schedule/fields":
                    return GetSchedulableFields(doc, body);

                case "/schedule/create":
                    return CreateSchedule(doc, body);

                case "/schedule/export":
                    return ExportSchedule(doc, body);

                default:
                    return $"{{\"error\": \"Unknown route: {path}\"}}";
            }
        }

        // ── Export ───────────────────────────────────────────────

        private static string ExportElements(Document doc, string body)
        {
            var req = JsonConvert.DeserializeObject<Dictionary<string, string>>(body ?? "{}");
            req.TryGetValue("category",   out var categoryName);
            req.TryGetValue("system",     out var systemFilter);
            req.TryGetValue("params",     out var extraParamsStr);  // comma-separated param names to include
            req.TryGetValue("output_dir", out var outputDir);
            req.TryGetValue("format",     out var format);          // "csv" or "json"

            format     = string.IsNullOrEmpty(format)     ? "csv"  : format.ToLower();
            outputDir  = string.IsNullOrEmpty(outputDir)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "RevitExport")
                : outputDir;

            Directory.CreateDirectory(outputDir);

            // Collect elements
            IEnumerable<Element> elements;
            if (!string.IsNullOrEmpty(categoryName))
            {
                var bic = GetBuiltInCategory(categoryName);
                elements = bic.HasValue
                    ? new FilteredElementCollector(doc).OfCategory(bic.Value).WhereElementIsNotElementType()
                    : new FilteredElementCollector(doc).WhereElementIsNotElementType()
                        .Where(e => e.Category?.Name?.Equals(categoryName, StringComparison.OrdinalIgnoreCase) == true);
            }
            else
            {
                elements = new FilteredElementCollector(doc).WhereElementIsNotElementType();
            }

            if (!string.IsNullOrEmpty(systemFilter))
            {
                elements = elements.Where(e =>
                {
                    var abbr    = e.get_Parameter(BuiltInParameter.RBS_DUCT_PIPE_SYSTEM_ABBREVIATION_PARAM)?.AsString() ?? "";
                    var sysName = e.get_Parameter(BuiltInParameter.RBS_SYSTEM_NAME_PARAM)?.AsString() ?? "";
                    return abbr.IndexOf(systemFilter,    StringComparison.OrdinalIgnoreCase) >= 0
                        || sysName.IndexOf(systemFilter, StringComparison.OrdinalIgnoreCase) >= 0;
                });
            }

            var extraParams = string.IsNullOrEmpty(extraParamsStr)
                ? new List<string>()
                : extraParamsStr.Split(',').Select(p => p.Trim()).Where(p => p.Length > 0).ToList();

            var list = elements.ToList();
            string fileName = $"{(categoryName ?? "elements").Replace(" ", "_")}_{DateTime.Now:yyyyMMdd_HHmmss}.{format}";
            string filePath = Path.Combine(outputDir, fileName);

            if (format == "json")
            {
                var rows = list.Select(e =>
                {
                    var row = new Dictionary<string, object>
                    {
                        ["id"]          = e.Id.Value,
                        ["name"]        = e.Name ?? "",
                        ["category"]    = e.Category?.Name ?? "",
                        ["familyName"]  = (e as FamilyInstance)?.Symbol?.FamilyName ?? "",
                        ["systemAbbr"]  = e.get_Parameter(BuiltInParameter.RBS_DUCT_PIPE_SYSTEM_ABBREVIATION_PARAM)?.AsString() ?? "",
                        ["systemName"]  = e.get_Parameter(BuiltInParameter.RBS_SYSTEM_NAME_PARAM)?.AsString() ?? "",
                    };
                    foreach (var p in extraParams)
                    {
                        var param = e.LookupParameter(p);
                        row[p] = param != null ? (param.AsString() ?? param.AsValueString() ?? "") : "";
                    }
                    return row;
                }).ToList();

                File.WriteAllText(filePath, JsonConvert.SerializeObject(rows, Formatting.Indented), Encoding.UTF8);
            }
            else  // CSV
            {
                var sb = new StringBuilder();
                var headers = new List<string> { "ID", "Name", "Category", "FamilyName", "SystemAbbr", "SystemName" };
                headers.AddRange(extraParams);
                sb.AppendLine(string.Join(",", headers.Select(CsvEscape)));

                foreach (var e in list)
                {
                    var row = new List<string>
                    {
                        e.Id.Value.ToString(),
                        CsvEscape(e.Name ?? ""),
                        CsvEscape(e.Category?.Name ?? ""),
                        CsvEscape((e as FamilyInstance)?.Symbol?.FamilyName ?? ""),
                        CsvEscape(e.get_Parameter(BuiltInParameter.RBS_DUCT_PIPE_SYSTEM_ABBREVIATION_PARAM)?.AsString() ?? ""),
                        CsvEscape(e.get_Parameter(BuiltInParameter.RBS_SYSTEM_NAME_PARAM)?.AsString() ?? ""),
                    };
                    foreach (var p in extraParams)
                    {
                        var param = e.LookupParameter(p);
                        row.Add(CsvEscape(param != null ? (param.AsString() ?? param.AsValueString() ?? "") : ""));
                    }
                    sb.AppendLine(string.Join(",", row));
                }

                File.WriteAllText(filePath, sb.ToString(), new UTF8Encoding(true)); // with BOM for Excel
            }

            return JsonConvert.SerializeObject(new
            {
                exported = list.Count,
                file = filePath,
                format
            });
        }

        private static string CsvEscape(string s)
        {
            if (s == null) return "\"\"";
            if (s.Contains(",") || s.Contains("\"") || s.Contains("\n"))
                return "\"" + s.Replace("\"", "\"\"") + "\"";
            return s;
        }

        // ── CAD geometry reader ────────────────────────────────────

        private static string ReadCadGeometry(Document doc, UIApplication app)
        {
            var view = doc.ActiveView;

            var imports = new FilteredElementCollector(doc, view.Id)
                .OfClass(typeof(ImportInstance))
                .Cast<ImportInstance>()
                .ToList();

            if (imports.Count == 0)
                return JsonConvert.SerializeObject(new { error = "No CAD imports found in the active view." });

            var allCircles      = new List<object>();
            var allLines        = new List<object>();
            var allBlocks       = new List<object>(); // block insertion points (all blocks, by layer)
            var circleLayerData = new List<(string layer, double r_mm)>(); // typed for groupBy (avoids dynamic)
            var filesSeen    = new List<string>();
            var filePaths    = new Dictionary<string, string>(); // catName → full path

            double FtToMm(double ft) => ft * 304.8;

            // Layer name: GraphicsStyleId → GraphicsStyle → Category.Name
            // (GraphicsStyleId ≠ Category.Id — must look up via the element)
            var gsCache = new Dictionary<int, string>();
            string LayerName(GeometryObject o)
            {
                var gsId = o.GraphicsStyleId;
                if (gsId == null || gsId == ElementId.InvalidElementId) return "0";
                int key = (int)gsId.Value;
                if (gsCache.TryGetValue(key, out var cached)) return cached;
                var name = (doc.GetElement(gsId) as GraphicsStyle)?.GraphicsStyleCategory?.Name ?? key.ToString();
                gsCache[key] = name;
                return name;
            }

            foreach (var imp in imports)
            {
                var catName = imp.Category?.Name ?? "Unknown";
                filesSeen.Add(catName);

                // Try to find the file on disk (search near the Revit project)
                if (!filePaths.ContainsKey(catName))
                {
                    var found = FindCadFilePath(doc, catName);
                    filePaths[catName] = found ?? "";
                }

                var outerGeom = imp.get_Geometry(new Options { ComputeReferences = false });
                if (outerGeom == null) continue;

                // Level 1: the file wrapper GeometryInstance
                foreach (GeometryObject l1 in outerGeom)
                {
                    if (!(l1 is GeometryInstance fileGi)) continue;
                    var fileTf = fileGi.Transform;

                    // Level 2: direct geometry OR block instances
                    foreach (GeometryObject l2 in fileGi.GetSymbolGeometry())
                    {
                        if (l2 is GeometryInstance blockGi)
                        {
                            // This is a CAD block insertion
                            var blockTf = fileTf.Multiply(blockGi.Transform);

                            // Insertion point = origin of the block transform
                            var ins = blockTf.Origin;
                            double bx = FtToMm(ins.X);
                            double by = FtToMm(ins.Y);

                            // Track ALL block insertions by layer (for non-circle blocks like U-bar stirrups)
                            if (allBlocks.Count < 5000)
                                allBlocks.Add(new { x = Math.Round(bx,1), y = Math.Round(by,1), layer = LayerName(l2), file = catName });

                            // Sample the block's geometry to detect circles
                            foreach (GeometryObject l3 in blockGi.GetSymbolGeometry())
                            {
                                if (allCircles.Count >= 2000) break;
                                if (l3 is Arc arc && IsFullCircle(arc))
                                {
                                    var cPt   = blockTf.OfPoint(arc.Center);
                                    var layer = LayerName(l3);
                                    var rMm   = Math.Round(arc.Radius * 304.8, 1);
                                    allCircles.Add(new
                                    {
                                        x      = Math.Round(FtToMm(cPt.X), 1),
                                        y      = Math.Round(FtToMm(cPt.Y), 1),
                                        r_mm   = rMm,
                                        layer,
                                        file   = catName,
                                        isBlock = true,
                                        blockOrigin = new { x = Math.Round(bx,1), y = Math.Round(by,1) },
                                    });
                                    circleLayerData.Add((layer, rMm));
                                }
                                else if (l3 is Line ln3 && allLines.Count < 3000)
                                {
                                    var p0 = blockTf.OfPoint(ln3.GetEndPoint(0));
                                    var p1 = blockTf.OfPoint(ln3.GetEndPoint(1));
                                    double lenMm = ln3.Length * 304.8;
                                    if (lenMm < 1) continue;
                                    allLines.Add(new
                                    {
                                        x0    = Math.Round(FtToMm(p0.X), 1),
                                        y0    = Math.Round(FtToMm(p0.Y), 1),
                                        x1    = Math.Round(FtToMm(p1.X), 1),
                                        y1    = Math.Round(FtToMm(p1.Y), 1),
                                        len   = Math.Round(lenMm, 1),
                                        layer = LayerName(l3),
                                        file  = catName,
                                    });
                                }
                            }
                        }
                        else if (l2 is Arc arc2 && IsFullCircle(arc2) && allCircles.Count < 2000)
                        {
                            var cPt   = fileTf.OfPoint(arc2.Center);
                            var layer = LayerName(l2);
                            var rMm   = Math.Round(arc2.Radius * 304.8, 1);
                            allCircles.Add(new
                            {
                                x      = Math.Round(FtToMm(cPt.X), 1),
                                y      = Math.Round(FtToMm(cPt.Y), 1),
                                r_mm   = rMm,
                                layer,
                                file   = catName,
                                isBlock = false,
                                blockOrigin = (object)null,
                            });
                            circleLayerData.Add((layer, rMm));
                        }
                        else if (l2 is Line ln2 && allLines.Count < 3000)
                        {
                            var p0 = fileTf.OfPoint(ln2.GetEndPoint(0));
                            var p1 = fileTf.OfPoint(ln2.GetEndPoint(1));
                            double lenMm = ln2.Length * 304.8;
                            if (lenMm < 1) continue;
                            allLines.Add(new
                            {
                                x0    = Math.Round(FtToMm(p0.X), 1),
                                y0    = Math.Round(FtToMm(p0.Y), 1),
                                x1    = Math.Round(FtToMm(p1.X), 1),
                                y1    = Math.Round(FtToMm(p1.Y), 1),
                                len   = Math.Round(lenMm, 1),
                                layer = LayerName(l2),
                                file  = catName,
                            });
                        }
                    }
                }
            }

            // Group circles by layer for summary (typed — no dynamic)
            var layerSummary = circleLayerData
                .GroupBy(c => c.layer)
                .Select(g => new { layer = g.Key, count = g.Count(),
                    radii = g.Select(c => c.r_mm).Distinct().OrderBy(r => r).Take(5).ToList() })
                .OrderByDescending(g => g.count)
                .ToList();

            return JsonConvert.SerializeObject(new
            {
                activeView    = view.Name,
                cadFiles      = filesSeen,
                cadFilePaths  = filePaths,
                circleCount   = allCircles.Count,
                lineCount     = allLines.Count,
                blockCount    = allBlocks.Count,
                layerSummary,
                circles       = allCircles,
                lines         = allLines.Take(500),
                blocks        = allBlocks,
            }, Formatting.None);
        }

        private static bool IsFullCircle(Arc arc)
        {
            try { return Math.Abs(arc.Length - 2 * Math.PI * arc.Radius) < 1e-3; }
            catch { return false; }
        }

        /// <summary>
        /// Search for a CAD file on disk near the Revit project directory.
        /// Returns the full path if found, null otherwise.
        /// </summary>
        private static string FindCadFilePath(Document doc, string fileName)
        {
            try
            {
                if (string.IsNullOrEmpty(fileName) || string.IsNullOrEmpty(doc.PathName))
                    return null;

                var cleanName = Path.GetFileName(fileName.Trim('.', ' '));
                if (string.IsNullOrEmpty(cleanName)) return null;

                var projectDir = Path.GetDirectoryName(doc.PathName);
                if (!Directory.Exists(projectDir)) return null;

                // Search in project folder and all subdirectories (limit depth via AllDirectories)
                return Directory.GetFiles(projectDir, cleanName, SearchOption.AllDirectories)
                                .FirstOrDefault();
            }
            catch { return null; }
        }

        // ── Detail Item tools ───────────────────────────────────────

        private static string GetDetailItemTypes(Document doc)
        {
            var symbols = new FilteredElementCollector(doc)
                .OfClass(typeof(FamilySymbol))
                .Cast<FamilySymbol>()
                .Where(fs => fs.Category?.Id.Value == (int)BuiltInCategory.OST_DetailComponents)
                .OrderBy(fs => fs.Family.Name).ThenBy(fs => fs.Name)
                .Select(fs => new
                {
                    id         = fs.Id.Value,
                    family     = fs.Family.Name,
                    type       = fs.Name,
                    display    = $"{fs.Family.Name} : {fs.Name}",
                })
                .ToList();

            return JsonConvert.SerializeObject(new { count = symbols.Count, types = symbols });
        }

        private static string PlaceDetailItem(Document doc, UIApplication app, string body)
        {
            var req = JsonConvert.DeserializeObject<Dictionary<string, object>>(body ?? "{}");

            if (!req.TryGetValue("familySymbolId", out var fsIdObj))
                return "{\"error\":\"familySymbolId required\"}";

            int fsId = Convert.ToInt32(fsIdObj);
            var symbol = doc.GetElement(new ElementId(fsId)) as FamilySymbol;
            if (symbol == null)
                return "{\"error\":\"FamilySymbol not found\"}";

            // Points: single or batch
            var pointsList = new List<(double x, double y)>();

            if (req.TryGetValue("points", out var ptsObj))
            {
                // Batch: [{"x":..,"y":..}, ...]
                var pts = JsonConvert.DeserializeObject<List<Dictionary<string, double>>>(ptsObj.ToString());
                foreach (var p in pts)
                    pointsList.Add((p["x"], p["y"]));
            }
            else
            {
                double x = req.TryGetValue("x", out var xo) ? Convert.ToDouble(xo) : 0;
                double y = req.TryGetValue("y", out var yo) ? Convert.ToDouble(yo) : 0;
                pointsList.Add((x, y));
            }

            double MmToFt(double mm) => mm / 304.8;

            var view    = doc.ActiveView;
            var placed  = new List<long>();
            var failed  = new List<string>();

            using (var tx = new Transaction(doc, "Place Detail Items"))
            {
                tx.Start();

                if (!symbol.IsActive) symbol.Activate();

                foreach (var (xMm, yMm) in pointsList)
                {
                    try
                    {
                        // Z from view's origin so the item sits in the view plane
                        double z = view.Origin.Z;
                        var pt  = new XYZ(MmToFt(xMm), MmToFt(yMm), z);
                        var fi  = doc.Create.NewFamilyInstance(pt, symbol, view);
                        placed.Add(fi.Id.Value);
                    }
                    catch (Exception ex)
                    {
                        failed.Add($"({xMm},{yMm}) — {ex.Message}");
                    }
                }

                tx.Commit();
            }

            return JsonConvert.SerializeObject(new
            {
                placed  = placed.Count,
                ids     = placed,
                failed  = failed.Count,
                errors  = failed.Take(5),
            });
        }

        // ── Line-based Detail Item placement (e.g. Tendon family) ──

        private static string PlaceDetailItemLine(Document doc, UIApplication app, string body)
        {
            var req = JsonConvert.DeserializeObject<Dictionary<string, object>>(body ?? "{}");

            if (!req.TryGetValue("family_symbol_id", out var fsIdObj))
                return "{\"error\":\"family_symbol_id required\"}";

            long fsId  = Convert.ToInt64(fsIdObj);
            var symbol = doc.GetElement(new ElementId(fsId)) as FamilySymbol;
            if (symbol == null)
                return $"{{\"error\":\"FamilySymbol {fsId} not found\"}}";

            // lines: [{"x0":..,"y0":..,"x1":..,"y1":..}, ...]
            if (!req.TryGetValue("lines", out var linesObj))
                return "{\"error\":\"lines array required\"}";

            var linesList = JsonConvert.DeserializeObject<List<Dictionary<string, double>>>(linesObj.ToString());

            double MmToFt(double mm) => mm / 304.8;

            var view   = doc.ActiveView;
            var placed = new List<long>();
            var failed = new List<string>();

            using (var tx = new Transaction(doc, "Place Line-Based Detail Items"))
            {
                tx.Start();
                if (!symbol.IsActive) symbol.Activate();

                // Use level elevation for Z so the line lies in the view's plane
                double viewZ = (view is ViewPlan vp && vp.GenLevel != null)
                    ? vp.GenLevel.Elevation
                    : view.Origin.Z;

                foreach (var seg in linesList)
                {
                    try
                    {
                        var start = new XYZ(MmToFt(seg["x0"]), MmToFt(seg["y0"]), viewZ);
                        var end   = new XYZ(MmToFt(seg["x1"]), MmToFt(seg["y1"]), viewZ);

                        if (start.DistanceTo(end) < 0.001)
                        {
                            failed.Add($"Line too short: ({seg["x0"]},{seg["y0"]})->({seg["x1"]},{seg["y1"]})");
                            continue;
                        }

                        var line = Line.CreateBound(start, end);
                        var fi   = doc.Create.NewFamilyInstance(line, symbol, view);
                        placed.Add(fi.Id.Value);
                    }
                    catch (Exception ex)
                    {
                        seg.TryGetValue("x0", out var ex0); seg.TryGetValue("y0", out var ey0);
                        seg.TryGetValue("x1", out var ex1); seg.TryGetValue("y1", out var ey1);
                        failed.Add($"({ex0},{ey0})->({ex1},{ey1}) — {ex.Message}");
                    }
                }

                tx.Commit();
            }

            return JsonConvert.SerializeObject(new
            {
                placed = placed.Count,
                ids    = placed,
                failed = failed.Count,
                errors = failed.Take(10).ToList(),
            });
        }

        // ── Tendon CAD analyzer ───────────────────────────────────

        private static string LayerNameFromGeom(GeometryObject obj, Document doc,
                                                 Dictionary<int, string> cache)
        {
            var gsId = obj.GraphicsStyleId;
            if (gsId == null || gsId == ElementId.InvalidElementId) return "0";
            int key = (int)gsId.Value;
            if (cache.TryGetValue(key, out var cached)) return cached;
            var name = (doc.GetElement(gsId) as GraphicsStyle)?.GraphicsStyleCategory?.Name ?? key.ToString();
            cache[key] = name;
            return name;
        }

        private static string ReadCadTendons(Document doc, UIApplication app)
        {
            var view    = doc.ActiveView;
            var gsCache = new Dictionary<int, string>();
            double FtToMm(double ft) => ft * 304.8;
            double Dist2D(double ax, double ay, double bx, double by)
                => Math.Sqrt((bx-ax)*(bx-ax) + (by-ay)*(by-ay));

            var typeMap = new Dictionary<(string s, string e, string sh), long>
            {
                { ("Dead", "Live",  "Diamond"),  1570727 },
                { ("Dead", "Live",  "Triangle"), 1570779 },
                { ("Live", "Dead",  "Diamond"),  1575413 },
                { ("Live", "Dead",  "Triangle"), 1574587 },
                { ("Live", "Live",  "Diamond"),  1570881 },
                { ("Live", "Live",  "Triangle"), 1570830 },
            };

            var imports = new FilteredElementCollector(doc, view.Id)
                .OfClass(typeof(ImportInstance))
                .Cast<ImportInstance>()
                .ToList();

            if (imports.Count == 0)
                return JsonConvert.SerializeObject(new { error = "No CAD imports found in the active view." });

            // Tendon body: each PolyLine with XY-extent > minBodyMm is one tendon
            const double minBodyMm  = 200.0;
            // Symbol Lines within this radius of a body endpoint = end-cap geometry
            const double capRadiusMm = 500.0;

            // Structures to hold all PolyLines and all Lines from S-Tendon container
            var bodies  = new List<(double x0, double y0, double x1, double y1, double xyLen)>();
            var symLines = new List<(double x0, double y0, double x1, double y1, double lenMm)>();

            foreach (var imp in imports)
            {
                var outerGeom = imp.get_Geometry(new Options { ComputeReferences = false });
                if (outerGeom == null) continue;

                foreach (GeometryObject l1 in outerGeom)
                {
                    if (!(l1 is GeometryInstance fileGi)) continue;
                    var fileTf = fileGi.Transform;

                    foreach (GeometryObject l2 in fileGi.GetSymbolGeometry())
                    {
                        if (!(l2 is GeometryInstance l2Gi)) continue;
                        if (!LayerNameFromGeom(l2, doc, gsCache).ToLower().Contains("tendon")) continue;

                        var l2Tf = fileTf.Multiply(l2Gi.Transform);

                        foreach (GeometryObject l3 in l2Gi.GetSymbolGeometry())
                        {
                            if (l3 is PolyLine pl)
                            {
                                var pts = pl.GetCoordinates();
                                if (pts.Count < 2) continue;

                                int n = pts.Count;
                                // Use raw first and last vertex directly — these are the actual
                                // visual endpoints of the tendon in the CAD drawing.
                                var pFirst = l2Tf.OfPoint(pts[0]);
                                var pLast  = l2Tf.OfPoint(pts[n - 1]);

                                double fx = FtToMm(pFirst.X), fy = FtToMm(pFirst.Y);
                                double lx = FtToMm(pLast.X),  ly = FtToMm(pLast.Y);

                                // Detect H vs V from the overall span
                                bool isH = Math.Abs(lx - fx) >= Math.Abs(ly - fy);

                                // Normalise: H → fx < lx (left→right), V → fy < ly (south→north)
                                if (isH  && fx > lx) { var t=fx; fx=lx; lx=t; t=fy; fy=ly; ly=t; }
                                if (!isH && fy > ly) { var t=fx; fx=lx; lx=t; t=fy; fy=ly; ly=t; }

                                double xyLen = Dist2D(fx, fy, lx, ly);
                                if (xyLen >= minBodyMm)
                                    bodies.Add((fx, fy, lx, ly, xyLen));
                            }
                            else if (l3 is Line ln)
                            {
                                var p0 = l2Tf.OfPoint(ln.GetEndPoint(0));
                                var p1 = l2Tf.OfPoint(ln.GetEndPoint(1));
                                double lenMm = ln.Length * 304.8;
                                if (lenMm < 1) continue;
                                symLines.Add((FtToMm(p0.X), FtToMm(p0.Y),
                                              FtToMm(p1.X), FtToMm(p1.Y), lenMm));
                            }
                        }
                    }
                }
            }

            var tendons     = new List<object>();
            var skipReasons = new List<string>();

            // Classify end-cap from Lines near a body endpoint
            // Returns "Dead" if a perpendicular bar exists, "Live" otherwise
            string ClassifyCap(double epX, double epY, bool isH,
                                IEnumerable<(double x0,double y0,double x1,double y1,double lenMm)> lines)
            {
                foreach (var ln in lines)
                {
                    double cx = (ln.x0+ln.x1)/2, cy = (ln.y0+ln.y1)/2;
                    if (Dist2D(cx, cy, epX, epY) > capRadiusMm) continue;
                    double dx = Math.Abs(ln.x1-ln.x0), dy = Math.Abs(ln.y1-ln.y0);
                    // Perpendicular bar to body direction → Dead end
                    if (isH  && dx < ln.lenMm * 0.15 && dy > 1) return "Dead";
                    if (!isH && dy < ln.lenMm * 0.15 && dx > 1) return "Dead";
                }
                return "Live";
            }

            // Detect inner shape (Diamond/Triangle) from Lines near body midpoint
            string DetectShape(double midX, double midY, double halfLen,
                               IEnumerable<(double x0,double y0,double x1,double y1,double lenMm)> lines)
            {
                const double snap = 8.0;
                var verts = new HashSet<string>();
                foreach (var ln in lines)
                {
                    double cx = (ln.x0+ln.x1)/2, cy = (ln.y0+ln.y1)/2;
                    if (Dist2D(cx, cy, midX, midY) > halfLen * 0.6) continue;
                    verts.Add($"{Math.Round(ln.x0/snap)},{Math.Round(ln.y0/snap)}");
                    verts.Add($"{Math.Round(ln.x1/snap)},{Math.Round(ln.y1/snap)}");
                }
                if (verts.Count == 3) return "Triangle";
                if (verts.Count == 4) return "Diamond";
                return "Unknown";
            }

            foreach (var body in bodies)
            {
                bool isH = Math.Abs(body.x1 - body.x0) >= Math.Abs(body.y1 - body.y0);

                // Normalise: H → x0 < x1, V → y0 < y1
                double bx0 = body.x0, by0 = body.y0, bx1 = body.x1, by1 = body.y1;
                if (isH  && bx0 > bx1) { var t=bx0; bx0=bx1; bx1=t; t=by0; by0=by1; by1=t; }
                if (!isH && by0 > by1) { var t=bx0; bx0=bx1; bx1=t; t=by0; by0=by1; by1=t; }

                double midX = (bx0+bx1)/2, midY = (by0+by1)/2;

                string startType = ClassifyCap(bx0, by0, isH, symLines);
                string endType   = ClassifyCap(bx1, by1, isH, symLines);
                string shape     = DetectShape(midX, midY, body.xyLen/2, symLines);

                // Default shape = Triangle (most common for this project per CLAUDE.md)
                string shapeKey = shape == "Unknown" ? "Triangle" : shape;

                typeMap.TryGetValue((startType, endType, shapeKey), out long symbolId);
                if (symbolId == 0)
                    skipReasons.Add($"no_type({startType},{endType},{shapeKey})");

                tendons.Add(new {
                    x0 = Math.Round(bx0, 1), y0 = Math.Round(by0, 1),
                    x1 = Math.Round(bx1, 1), y1 = Math.Round(by1, 1),
                    orientation      = isH ? "H" : "V",
                    body_len_mm      = Math.Round(body.xyLen, 0),
                    startType, endType, shape,
                    family_symbol_id = symbolId,
                });
            }

            return JsonConvert.SerializeObject(new
            {
                bodyCount   = bodies.Count,
                symLineCount = symLines.Count,
                count       = tendons.Count,
                skipped     = skipReasons.Count,
                tendons     = tendons.Take(300).ToList(),
                skipReasons = skipReasons.Take(20).ToList(),
            });
        }

        // ── Tendon CAD debug ──────────────────────────────────────

        private static string DebugCadTendons(Document doc, UIApplication app)
        {
            var view    = doc.ActiveView;
            double FtToMm(double ft) => ft * 304.8;
            var gsCache = new Dictionary<int, string>();

            var imports = new FilteredElementCollector(doc, view.Id)
                .OfClass(typeof(ImportInstance))
                .Cast<ImportInstance>()
                .ToList();

            var result = new List<object>();

            foreach (var imp in imports)
            {
                var outerGeom = imp.get_Geometry(new Options { ComputeReferences = false });
                if (outerGeom == null) continue;

                foreach (GeometryObject l1 in outerGeom)
                {
                    if (!(l1 is GeometryInstance fileGi)) continue;
                    var fileTf = fileGi.Transform;

                    foreach (GeometryObject l2 in fileGi.GetSymbolGeometry())
                    {
                        if (!(l2 is GeometryInstance l2Gi)) continue;
                        string l2Layer = LayerNameFromGeom(l2, doc, gsCache);
                        if (!l2Layer.ToLower().Contains("tendon")) continue;

                        var l2Tf = fileTf.Multiply(l2Gi.Transform);

                        // Collect per-type counts and length samples
                        int lineCount = 0, polyLineCount = 0, subBlockCount = 0;
                        var lengths = new List<double>();
                        var sample  = new List<object>(); // first 10 segs
                        var topSegs = new List<(double len, double x0, double y0, double x1, double y1, string type)>();

                        foreach (GeometryObject l3 in l2Gi.GetSymbolGeometry())
                        {
                            if (l3 is GeometryInstance gi3)
                            {
                                subBlockCount++;
                                // peek inside sub-block
                                var subTf = l2Tf.Multiply(gi3.Transform);
                                int sub_lines = 0, sub_poly = 0;
                                foreach (GeometryObject l4 in gi3.GetSymbolGeometry())
                                {
                                    if (l4 is Line) sub_lines++;
                                    if (l4 is PolyLine) sub_poly++;
                                }
                                if (sample.Count < 5)
                                    sample.Add(new { type="sub-block", sub_lines, sub_poly });
                            }
                            else if (l3 is Line ln)
                            {
                                lineCount++;
                                var p0 = l2Tf.OfPoint(ln.GetEndPoint(0));
                                var p1 = l2Tf.OfPoint(ln.GetEndPoint(1));
                                double lenMm = ln.Length * 304.8;
                                lengths.Add(lenMm);
                                if (sample.Count < 20)
                                    sample.Add(new {
                                        type = "Line",
                                        x0 = Math.Round(FtToMm(p0.X),1), y0 = Math.Round(FtToMm(p0.Y),1),
                                        x1 = Math.Round(FtToMm(p1.X),1), y1 = Math.Round(FtToMm(p1.Y),1),
                                        len = Math.Round(lenMm,2)
                                    });
                                topSegs.Add((lenMm, FtToMm(p0.X), FtToMm(p0.Y), FtToMm(p1.X), FtToMm(p1.Y), "Line"));
                            }
                            else if (l3 is PolyLine pl)
                            {
                                polyLineCount++;
                                var pts = pl.GetCoordinates();
                                double totalLen = 0;
                                for (int i = 0; i < pts.Count-1; i++)
                                {
                                    double segLen = pts[i].DistanceTo(pts[i+1]) * 304.8;
                                    totalLen += segLen;
                                }
                                lengths.Add(totalLen);
                                var first = l2Tf.OfPoint(pts[0]);
                                var last  = l2Tf.OfPoint(pts[pts.Count-1]);
                                if (sample.Count < 20)
                                    sample.Add(new {
                                        type = "PolyLine",
                                        vertexCount = pts.Count,
                                        totalLen = Math.Round(totalLen,2),
                                        x0 = Math.Round(FtToMm(first.X),1), y0 = Math.Round(FtToMm(first.Y),1),
                                        x1 = Math.Round(FtToMm(last.X),1),  y1 = Math.Round(FtToMm(last.Y),1),
                                    });
                                topSegs.Add((totalLen, FtToMm(first.X), FtToMm(first.Y), FtToMm(last.X), FtToMm(last.Y), "PolyLine"));
                            }
                        }

                        // Top 10 longest
                        var top10 = topSegs.OrderByDescending(s => s.len).Take(10)
                            .Select(s => new {
                                len = Math.Round(s.len,1),
                                x0 = Math.Round(s.x0,1), y0 = Math.Round(s.y0,1),
                                x1 = Math.Round(s.x1,1), y1 = Math.Round(s.y1,1),
                                type = s.type,
                            }).ToList();

                        double minLen = lengths.Count>0 ? lengths.Min() : 0;
                        double maxLen = lengths.Count>0 ? lengths.Max() : 0;
                        double avgLen = lengths.Count>0 ? lengths.Average() : 0;
                        lengths.Sort();
                        double medLen = lengths.Count>0 ? lengths[lengths.Count/2] : 0;

                        result.Add(new {
                            layer = l2Layer,
                            lineCount, polyLineCount, subBlockCount,
                            totalObjects = lineCount + polyLineCount + subBlockCount,
                            lengths_mm = new {
                                min  = Math.Round(minLen,2),
                                max  = Math.Round(maxLen,2),
                                avg  = Math.Round(avgLen,2),
                                med  = Math.Round(medLen,2),
                            },
                            top10longest = top10,
                            sample,
                        });
                    }
                }
            }

            return JsonConvert.SerializeObject(new { blocks = result });
        }

        // ── Schedules ─────────────────────────────────────────────

        private static string GetSchedules(Document doc)
        {
            var schedules = new FilteredElementCollector(doc)
                .OfClass(typeof(ViewSchedule))
                .Cast<ViewSchedule>()
                .Where(vs => !vs.IsInternalKeynoteSchedule)
                .OrderBy(vs => vs.Name)
                .Select(vs =>
                {
                    string catName = "Unknown";
                    try
                    {
                        var catId = vs.Definition.CategoryId;
                        if (catId != ElementId.InvalidElementId)
                            catName = Category.GetCategory(doc, catId)?.Name ?? "Unknown";
                    }
                    catch { }

                    return new
                    {
                        id          = vs.Id.Value,
                        name        = vs.Name,
                        category    = catName,
                        fieldCount  = vs.Definition.GetFieldCount(),
                    };
                })
                .ToList();

            return JsonConvert.SerializeObject(new { schedules, count = schedules.Count });
        }

        private static string GetScheduleData(Document doc, string body)
        {
            var req = JsonConvert.DeserializeObject<Dictionary<string, object>>(body ?? "{}");
            if (!req.TryGetValue("id", out var idObj))
                return "{\"error\":\"id required\"}";

            int id = Convert.ToInt32(idObj);
            var vs = doc.GetElement(new ElementId(id)) as ViewSchedule;
            if (vs == null)
                return "{\"error\":\"Schedule not found\"}";

            var def        = vs.Definition;
            int fieldCount = def.GetFieldCount();

            // Collect non-calculated, non-count fields only
            var schedFields = new List<ScheduleField>();
            var fieldNames  = new List<string>();
            for (int i = 0; i < fieldCount; i++)
            {
                var sf = def.GetField(i);
                if (sf.IsHidden) continue;
                // Skip calculated fields (FieldType.Count / .Formula)
                if (sf.FieldType == ScheduleFieldType.Count ||
                    sf.FieldType == ScheduleFieldType.Formula) continue;
                schedFields.Add(sf);
                fieldNames.Add(sf.GetName());
            }

            // Pull elements of this category directly — no active view needed
            var catId    = def.CategoryId;
            var elements = new FilteredElementCollector(doc)
                .OfCategoryId(catId)
                .WhereElementIsNotElementType()
                .ToList();

            var rows = new List<List<string>>();
            foreach (var elem in elements)
            {
                var row = new List<string>();
                foreach (var sf in schedFields)
                {
                    string val = "";
                    try
                    {
                        var paramId = sf.GetSchedulableField().ParameterId;
                        Parameter param = null;

                        if ((int)paramId.Value < 0) // BuiltInParameter
                            param = elem.get_Parameter((BuiltInParameter)(int)paramId.Value);

                        if (param == null) // shared param or fallback by name
                            param = elem.LookupParameter(sf.GetName());

                        if (param != null)
                            val = param.AsValueString() ?? param.AsString() ?? "";
                    }
                    catch { }
                    row.Add(val);
                }
                rows.Add(row);
            }

            return JsonConvert.SerializeObject(new
            {
                id          = vs.Id.Value,
                name        = vs.Name,
                fields      = fieldNames,
                rows,
                rowCount    = rows.Count,
                columnCount = fieldNames.Count,
            });
        }

        private static string GetSchedulableFields(Document doc, string body)
        {
            var req = JsonConvert.DeserializeObject<Dictionary<string, object>>(body ?? "{}");
            req.TryGetValue("category", out var catObj);
            string categoryName = catObj?.ToString() ?? "";

            ElementId catId = ElementId.InvalidElementId;
            foreach (Category cat in doc.Settings.Categories)
            {
                if (string.Equals(cat.Name, categoryName, StringComparison.OrdinalIgnoreCase))
                { catId = cat.Id; break; }
            }
            if (catId == ElementId.InvalidElementId)
                return JsonConvert.SerializeObject(new { error = $"Category '{categoryName}' not found" });

            // Create a temporary schedule to query fields (then roll back)
            List<object> fieldList;
            using (var tx = new Transaction(doc, "TempSchedule"))
            {
                tx.Start();
                var vs = ViewSchedule.CreateSchedule(doc, catId);
                var available = vs.Definition.GetSchedulableFields();
                fieldList = available
                    .Select(f => (object)new { name = f.GetName(doc), parameterId = (int)f.ParameterId.Value })
                    .ToList();
                tx.RollBack();
            }

            return JsonConvert.SerializeObject(new { category = categoryName, fields = fieldList, count = fieldList.Count });
        }

        private static string CreateSchedule(Document doc, string body)
        {
            var req = JsonConvert.DeserializeObject<Dictionary<string, object>>(body ?? "{}");
            req.TryGetValue("category",  out var catObj);
            req.TryGetValue("name",      out var nameObj);
            req.TryGetValue("fields",    out var fieldsObj);

            string categoryName    = catObj?.ToString() ?? "";
            string scheduleName    = nameObj?.ToString() ?? "";
            var requestedFields    = fieldsObj != null
                ? JsonConvert.DeserializeObject<List<string>>(fieldsObj.ToString())
                : new List<string>();

            // Find category
            ElementId catId = ElementId.InvalidElementId;
            foreach (Category cat in doc.Settings.Categories)
            {
                if (string.Equals(cat.Name, categoryName, StringComparison.OrdinalIgnoreCase))
                { catId = cat.Id; break; }
            }
            if (catId == ElementId.InvalidElementId)
                return JsonConvert.SerializeObject(new { error = $"Category '{categoryName}' not found. Use get_categories() to see available names." });

            ViewSchedule vs;
            using (var tx = new Transaction(doc, "Create Schedule"))
            {
                tx.Start();

                vs = ViewSchedule.CreateSchedule(doc, catId);
                if (!string.IsNullOrWhiteSpace(scheduleName))
                    try { vs.Name = scheduleName; } catch { }

                var def       = vs.Definition;
                var available = def.GetSchedulableFields();

                if (requestedFields != null && requestedFields.Count > 0)
                {
                    // Add only the fields the caller asked for
                    int added = 0;
                    foreach (var wantedName in requestedFields)
                    {
                        var sf = available.FirstOrDefault(f =>
                            string.Equals(f.GetName(doc), wantedName, StringComparison.OrdinalIgnoreCase));
                        if (sf != null) { def.AddField(sf); added++; }
                    }
                    // Fallback: add first 6 if none matched
                    if (added == 0)
                        foreach (var sf in available.Take(6)) def.AddField(sf);
                }
                else
                {
                    // No fields specified → add first 8 available
                    foreach (var sf in available.Take(8)) def.AddField(sf);
                }

                tx.Commit();
            }

            int fc = vs.Definition.GetFieldCount();
            var addedNames = new List<string>();
            for (int i = 0; i < fc; i++)
                addedNames.Add(vs.Definition.GetField(i).GetName());

            return JsonConvert.SerializeObject(new
            {
                id       = vs.Id.Value,
                name     = vs.Name,
                category = categoryName,
                fields   = addedNames,
                message  = $"Schedule '{vs.Name}' created with {fc} field(s).",
            });
        }

        private static string ExportSchedule(Document doc, string body)
        {
            var req = JsonConvert.DeserializeObject<Dictionary<string, object>>(body ?? "{}");
            if (!req.TryGetValue("id", out var idObj))
                return "{\"error\":\"id required\"}";

            int id = Convert.ToInt32(idObj);
            var vs = doc.GetElement(new ElementId(id)) as ViewSchedule;
            if (vs == null)
                return "{\"error\":\"Schedule not found\"}";

            req.TryGetValue("output_dir", out var dirObj);
            req.TryGetValue("format",     out var fmtObj);

            string outputDir = dirObj?.ToString();
            string format    = fmtObj?.ToString()?.ToLower() ?? "csv";
            if (string.IsNullOrEmpty(outputDir))
                outputDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "RevitExport");
            Directory.CreateDirectory(outputDir);

            // Read schedule fields (skip hidden / calculated)
            var def         = vs.Definition;
            int fc          = def.GetFieldCount();
            var schedFields = new List<ScheduleField>();
            var headers     = new List<string>();
            for (int i = 0; i < fc; i++)
            {
                var sf = def.GetField(i);
                if (sf.IsHidden) continue;
                if (sf.FieldType == ScheduleFieldType.Count ||
                    sf.FieldType == ScheduleFieldType.Formula) continue;
                schedFields.Add(sf);
                headers.Add(sf.GetName());
            }

            // Collect elements directly — no active view needed
            var catId    = def.CategoryId;
            var elements = new FilteredElementCollector(doc)
                .OfCategoryId(catId)
                .WhereElementIsNotElementType()
                .ToList();

            string safeName = vs.Name.Replace(" ", "_");
            string fileName = $"Schedule_{safeName}_{DateTime.Now:yyyyMMdd_HHmmss}.{format}";
            string filePath = Path.Combine(outputDir, fileName);

            // Helper: read one cell value
            string ReadCell(Element elem, ScheduleField sf)
            {
                try
                {
                    var paramId = sf.GetSchedulableField().ParameterId;
                    Parameter param = null;
                    if ((int)paramId.Value < 0)
                        param = elem.get_Parameter((BuiltInParameter)(int)paramId.Value);
                    if (param == null)
                        param = elem.LookupParameter(sf.GetName());
                    return param?.AsValueString() ?? param?.AsString() ?? "";
                }
                catch { return ""; }
            }

            if (format == "json")
            {
                var rows = elements.Select(elem =>
                {
                    var row = new Dictionary<string, string>();
                    for (int c = 0; c < schedFields.Count; c++)
                        row[headers[c]] = ReadCell(elem, schedFields[c]);
                    return row;
                }).ToList();
                File.WriteAllText(filePath, JsonConvert.SerializeObject(rows, Formatting.Indented), Encoding.UTF8);
            }
            else // CSV
            {
                var sb = new StringBuilder();
                sb.AppendLine(string.Join(",", headers.Select(CsvEscape)));
                foreach (var elem in elements)
                {
                    var cells = schedFields.Select(sf => CsvEscape(ReadCell(elem, sf))).ToList();
                    sb.AppendLine(string.Join(",", cells));
                }
                File.WriteAllText(filePath, sb.ToString(), new UTF8Encoding(true));
            }

            return JsonConvert.SerializeObject(new
            {
                scheduleName = vs.Name,
                rows    = elements.Count,
                columns = headers.Count,
                file    = filePath,
                format,
            });
        }

        // ── Helpers ──────────────────────────────────────────────

        private static string GetActiveView(Document doc)
        {
            var view = doc.ActiveView;
            return JsonConvert.SerializeObject(new
            {
                id = view.Id.Value,
                name = view.Name,
                type = view.ViewType.ToString(),
                level = (view as ViewPlan)?.GenLevel?.Name
            });
        }

        private static string GetLevels(Document doc)
        {
            var levels = new FilteredElementCollector(doc)
                .OfClass(typeof(Level))
                .Cast<Level>()
                .Select(l => new { id = l.Id.Value, name = l.Name, elevation = l.Elevation })
                .OrderBy(l => l.elevation)
                .ToList();
            return JsonConvert.SerializeObject(levels);
        }

        private static string GetCategories(Document doc)
        {
            var used = new FilteredElementCollector(doc)
                .WhereElementIsNotElementType()
                .Select(e => e.Category)
                .Where(c => c != null)
                .Select(c => new { id = c.Id.Value, name = c.Name })
                .Distinct()
                .OrderBy(c => c.name)
                .ToList();
            return JsonConvert.SerializeObject(used);
        }

        private static string GetElementsByCategory(Document doc, string body)
        {
            var req = JsonConvert.DeserializeObject<Dictionary<string, string>>(body ?? "{}");
            req.TryGetValue("category",  out var categoryName);
            req.TryGetValue("system",    out var systemFilter);
            req.TryGetValue("param_name",  out var paramName);
            req.TryGetValue("param_value", out var paramValue);
            bool viewOnly = req.TryGetValue("view_only", out var voStr) &&
                            voStr?.Equals("true", StringComparison.OrdinalIgnoreCase) == true;
            req.TryGetValue("view_id", out var viewIdStr);

            int limit = 0, offset = 0;
            if (req.TryGetValue("limit",  out var limitStr))  int.TryParse(limitStr,  out limit);
            if (req.TryGetValue("offset", out var offsetStr)) int.TryParse(offsetStr, out offset);

            // Scope: whole model, active view, or specific view by id
            ElementId scopeViewId = null;
            if (!string.IsNullOrEmpty(viewIdStr) && long.TryParse(viewIdStr, out var vid))
                scopeViewId = new ElementId(vid);
            else if (viewOnly)
                scopeViewId = doc.ActiveView.Id;
            FilteredElementCollector Base() => scopeViewId != null
                ? new FilteredElementCollector(doc, scopeViewId)
                : new FilteredElementCollector(doc);

            IEnumerable<Element> elements;
            if (!string.IsNullOrEmpty(categoryName))
            {
                var bic = GetBuiltInCategory(categoryName);
                elements = bic.HasValue
                    ? Base().OfCategory(bic.Value).WhereElementIsNotElementType()
                    : Base().WhereElementIsNotElementType()
                        .Where(e => e.Category?.Name?.Equals(categoryName, StringComparison.OrdinalIgnoreCase) == true);
            }
            else
            {
                elements = Base().WhereElementIsNotElementType();
            }

            // Filter by MEP system abbreviation or system name (e.g. "CHWS", "FP")
            if (!string.IsNullOrEmpty(systemFilter))
            {
                elements = elements.Where(e =>
                {
                    var abbr = e.get_Parameter(BuiltInParameter.RBS_DUCT_PIPE_SYSTEM_ABBREVIATION_PARAM)?.AsString() ?? "";
                    var sysName = e.get_Parameter(BuiltInParameter.RBS_SYSTEM_NAME_PARAM)?.AsString() ?? "";
                    return abbr.IndexOf(systemFilter, StringComparison.OrdinalIgnoreCase) >= 0
                        || sysName.IndexOf(systemFilter, StringComparison.OrdinalIgnoreCase) >= 0;
                });
            }

            // Generic parameter filter
            if (!string.IsNullOrEmpty(paramName) && !string.IsNullOrEmpty(paramValue))
            {
                elements = elements.Where(e =>
                {
                    var p = e.LookupParameter(paramName);
                    if (p == null) return false;
                    var val = p.StorageType == StorageType.Double
                        ? p.AsValueString()
                        : p.AsString() ?? p.AsValueString();
                    return val != null && val.IndexOf(paramValue, StringComparison.OrdinalIgnoreCase) >= 0;
                });
            }

            // Pagination
            var enumerated = elements.ToList();
            int total = enumerated.Count;
            if (offset > 0) enumerated = enumerated.Skip(offset).ToList();
            if (limit  > 0) enumerated = enumerated.Take(limit).ToList();

            var result = enumerated.Select(e => new
            {
                id = e.Id.Value,
                name = e.Name,
                category = e.Category?.Name,
                familyName = (e as FamilyInstance)?.Symbol?.FamilyName,
                systemAbbr = e.get_Parameter(BuiltInParameter.RBS_DUCT_PIPE_SYSTEM_ABBREVIATION_PARAM)?.AsString(),
                systemName = e.get_Parameter(BuiltInParameter.RBS_SYSTEM_NAME_PARAM)?.AsString()
            }).ToList();

            return JsonConvert.SerializeObject(new {
                scope    = scopeViewId != null ? $"view: {doc.GetElement(scopeViewId)?.Name}" : "whole model",
                total,
                offset,
                count    = result.Count,
                elements = result
            });
        }

        private static string GetElementParameters(Document doc, string body)
        {
            var req = JsonConvert.DeserializeObject<Dictionary<string, int>>(body ?? "{}");
            if (!req.TryGetValue("id", out var elemId))
                return "{\"error\": \"Missing element id\"}";

            var elem = doc.GetElement(new ElementId(elemId));
            if (elem == null) return "{\"error\": \"Element not found\"}";

            var parameters = elem.Parameters.Cast<Parameter>()
                .Where(p => p.Definition != null)
                .Select(p => new
                {
                    name = p.Definition.Name,
                    value = GetParamValue(p),
                    type = p.StorageType.ToString(),
                    isReadOnly = p.IsReadOnly
                })
                .OrderBy(p => p.name)
                .ToList();

            return JsonConvert.SerializeObject(new
            {
                id = elemId,
                name = elem.Name,
                category = elem.Category?.Name,
                parameters
            });
        }

        private static string SetParameter(Document doc, string body)
        {
            var req = JsonConvert.DeserializeObject<Dictionary<string, object>>(body ?? "{}");
            if (!req.TryGetValue("id", out var idObj) || !req.TryGetValue("parameter", out var paramName) || !req.TryGetValue("value", out var value))
                return "{\"error\": \"Required: id, parameter, value\"}";

            var elem = doc.GetElement(new ElementId(Convert.ToInt32(idObj)));
            if (elem == null) return "{\"error\": \"Element not found\"}";

            var param = elem.LookupParameter(paramName.ToString());
            if (param == null) return $"{{\"error\": \"Parameter '{paramName}' not found\"}}";
            if (param.IsReadOnly) return "{\"error\": \"Parameter is read-only\"}";

            using (var tx = new Transaction(doc, "MCP Set Parameter"))
            {
                tx.Start();
                switch (param.StorageType)
                {
                    case StorageType.String: param.Set(value.ToString()); break;
                    case StorageType.Double: param.Set(Convert.ToDouble(value)); break;
                    case StorageType.Integer: param.Set(Convert.ToInt32(value)); break;
                    case StorageType.ElementId: param.Set(new ElementId(Convert.ToInt32(value))); break;
                }
                tx.Commit();
            }

            return JsonConvert.SerializeObject(new { success = true, id = Convert.ToInt32(idObj), parameter = paramName, value });
        }

        private static string GetSelection(UIApplication app)
        {
            var ids = app.ActiveUIDocument.Selection.GetElementIds();
            var doc = app.ActiveUIDocument.Document;
            var elements = ids.Select(id =>
            {
                var e = doc.GetElement(id);
                return new { id = (int)id.Value, name = e?.Name, category = e?.Category?.Name };
            }).ToList();
            return JsonConvert.SerializeObject(new { count = elements.Count, elements });
        }

        private static string SetSelection(UIApplication app, Document doc, string body)
        {
            var req = JsonConvert.DeserializeObject<Dictionary<string, List<int>>>(body ?? "{}");
            if (!req.TryGetValue("ids", out var ids))
                return "{\"error\": \"Required: ids (list of element ids)\"}";

            var elemIds = ids.Select(i => new ElementId(i)).ToList();
            app.ActiveUIDocument.Selection.SetElementIds(elemIds);
            return JsonConvert.SerializeObject(new { success = true, selected = ids.Count });
        }

        private static string GetFamilies(Document doc)
        {
            var families = new FilteredElementCollector(doc)
                .OfClass(typeof(Family))
                .Cast<Family>()
                .Select(f => new { id = f.Id.Value, name = f.Name, category = f.FamilyCategory?.Name })
                .OrderBy(f => f.name)
                .ToList();
            return JsonConvert.SerializeObject(new { count = families.Count, families });
        }

        private static string GetElementCurves(Document doc, string body)
        {
            var req = JsonConvert.DeserializeObject<Dictionary<string, object>>(body);
            var idArray = ((Newtonsoft.Json.Linq.JArray)req["ids"]).ToObject<List<long>>();

            const double FT_TO_MM = 304.8;
            var results = new List<object>();

            foreach (var idVal in idArray)
            {
                var elem = doc.GetElement(new ElementId(idVal));
                if (elem?.Location is LocationCurve lc && lc.Curve != null)
                {
                    var p0 = lc.Curve.GetEndPoint(0);
                    var p1 = lc.Curve.GetEndPoint(1);
                    results.Add(new
                    {
                        id = idVal,
                        x0_mm = p0.X * FT_TO_MM, y0_mm = p0.Y * FT_TO_MM,
                        x1_mm = p1.X * FT_TO_MM, y1_mm = p1.Y * FT_TO_MM,
                    });
                }
                else
                {
                    results.Add(new { id = idVal, error = "no location curve" });
                }
            }

            return JsonConvert.SerializeObject(new { count = results.Count, curves = results });
        }

        private static string GetWarnings(Document doc)
        {
            var rawWarnings = doc.GetWarnings().ToList();

            var warnings = rawWarnings.Select(w =>
            {
                // Collect element IDs and their categories
                var failingIds = w.GetFailingElements()
                    .Select(id =>
                    {
                        var elem = doc.GetElement(id);
                        return new
                        {
                            id       = id.Value,
                            category = elem?.Category?.Name ?? "Unknown",
                            name     = elem?.Name ?? "",
                        };
                    }).ToList();

                var additionalIds = w.GetAdditionalElements()
                    .Select(id =>
                    {
                        var elem = doc.GetElement(id);
                        return new
                        {
                            id       = id.Value,
                            category = elem?.Category?.Name ?? "Unknown",
                            name     = elem?.Name ?? "",
                        };
                    }).ToList();

                // Build a short "type key" from first ~60 chars of description
                var desc = w.GetDescriptionText();
                var typeKey = desc.Length > 80 ? desc.Substring(0, 80).TrimEnd() + "…" : desc;

                return new
                {
                    severity        = w.GetSeverity().ToString(),
                    description     = desc,
                    type_key        = typeKey,
                    failing_elements   = failingIds,
                    additional_elements = additionalIds,
                    total_elements  = failingIds.Count + additionalIds.Count,
                };
            }).ToList();

            // Group by type_key for summary
            var groups = warnings
                .GroupBy(w => w.type_key)
                .Select(g => new
                {
                    type_key       = g.Key,
                    severity       = g.First().severity,
                    count          = g.Count(),
                    total_elements = g.Sum(w => w.total_elements),
                    categories     = g.SelectMany(w => w.failing_elements.Select(e => e.category))
                                      .Distinct().OrderBy(c => c).ToList(),
                })
                .OrderByDescending(g => g.count)
                .ToList();

            return JsonConvert.SerializeObject(new
            {
                total_warnings = warnings.Count,
                summary        = groups,
                warnings,
            });
        }

        // ── Utils ─────────────────────────────────────────────────

        private static string GetParamValue(Parameter p)
        {
            if (!p.HasValue) return null;
            return p.StorageType switch
            {
                StorageType.String => p.AsString(),
                StorageType.Double => p.AsValueString() ?? p.AsDouble().ToString("F4"),
                StorageType.Integer => p.AsInteger().ToString(),
                StorageType.ElementId => p.AsElementId()?.Value.ToString(),
                _ => null
            };
        }

        private static BuiltInCategory? GetBuiltInCategory(string name)
        {
            var map = new Dictionary<string, BuiltInCategory>(StringComparer.OrdinalIgnoreCase)
            {
                ["Walls"] = BuiltInCategory.OST_Walls,
                ["Floors"] = BuiltInCategory.OST_Floors,
                ["Doors"] = BuiltInCategory.OST_Doors,
                ["Windows"] = BuiltInCategory.OST_Windows,
                ["Columns"] = BuiltInCategory.OST_Columns,
                ["Beams"] = BuiltInCategory.OST_StructuralFraming,
                ["Rooms"] = BuiltInCategory.OST_Rooms,
                ["Roofs"] = BuiltInCategory.OST_Roofs,
                ["Stairs"] = BuiltInCategory.OST_Stairs,
                ["Ceilings"] = BuiltInCategory.OST_Ceilings,
                ["Furniture"] = BuiltInCategory.OST_Furniture,
                ["Levels"] = BuiltInCategory.OST_Levels,
                ["Grids"] = BuiltInCategory.OST_Grids,
            };
            return map.TryGetValue(name, out var bic) ? bic : (BuiltInCategory?)null;
        }

        // ── Annotation: Tags ─────────────────────────────────────

        private static string GetTagTypes(Document doc, string body)
        {
            // Returns all IndependentTag types loaded in the project
            var tagTypes = new FilteredElementCollector(doc)
                .OfClass(typeof(FamilySymbol))
                .Cast<FamilySymbol>()
                .Where(s => s.Category?.Id.Value == (int)BuiltInCategory.OST_MultiCategoryTags
                         || (s.Category?.Name?.Contains("Tag") == true))
                .Select(s => new { id = s.Id.Value, name = s.Name, family = s.FamilyName, category = s.Category?.Name })
                .OrderBy(s => s.category).ThenBy(s => s.name)
                .ToList();

            return JsonConvert.SerializeObject(new { count = tagTypes.Count, tagTypes });
        }

        private static string TagElement(Document doc, UIApplication app, string body)
        {
            /*
             * body: {
             *   id: int,               -- element to tag
             *   tagTypeId?: int,       -- specific tag family symbol (auto-selected if omitted)
             *   offsetX?: double,      -- tag position offset from element center (mm)
             *   offsetY?: double,
             *   hasLeader?: bool       -- default false
             * }
             */
            dynamic req = JsonConvert.DeserializeObject(body ?? "{}");
            var view = doc.ActiveView;
            if (view == null) return "{\"error\": \"No active view\"}";

            var elemId = new ElementId((int)req.id);
            var elem   = doc.GetElement(elemId);
            if (elem == null) return "{\"error\": \"Element not found\"}";

            // Get element center for tag placement
            var center = GetElementCenter(elem);
            if (center == null) return "{\"error\": \"Cannot determine element location\"}";

            double offX = req.offsetX != null ? MmToFeet((double)req.offsetX) : 0;
            double offY = req.offsetY != null ? MmToFeet((double)req.offsetY) : MmToFeet(500);
            bool hasLeader = req.hasLeader != null && (bool)req.hasLeader;

            var tagPoint = new XYZ(center.X + offX, center.Y + offY, center.Z);
            var reference = new Reference(elem);

            // Find appropriate tag type
            ElementId tagTypeId = null;
            if (req.tagTypeId != null)
            {
                tagTypeId = new ElementId((int)req.tagTypeId);
            }
            else
            {
                tagTypeId = FindDefaultTagType(doc, elem.Category);
                if (tagTypeId == null) return "{\"error\": \"No tag type found for this category. Use /tag/types to find one.\"}";
            }

            IndependentTag tag;
            using (var tx = new Transaction(doc, "MCP Tag Element"))
            {
                tx.Start();
                tag = IndependentTag.Create(doc, tagTypeId, view.Id, reference, hasLeader, TagOrientation.Horizontal, tagPoint);
                tx.Commit();
            }

            return JsonConvert.SerializeObject(new { success = true, tagId = tag.Id.Value, elementId = (int)req.id });
        }

        private static string TagCategory(Document doc, UIApplication app, string body)
        {
            /*
             * body: {
             *   category: string,      -- e.g. "Doors", "Windows", "Rooms"
             *   tagTypeId?: int,
             *   offsetX?: double,      -- mm
             *   offsetY?: double,      -- mm
             *   hasLeader?: bool
             * }
             */
            dynamic req = JsonConvert.DeserializeObject(body ?? "{}");
            var view = doc.ActiveView;
            string categoryName = (string)req.category;

            var bic = GetBuiltInCategory(categoryName);
            if (!bic.HasValue) return $"{{\"error\": \"Unknown category: {categoryName}\"}}";

            var elements = new FilteredElementCollector(doc, view.Id)
                .OfCategory(bic.Value)
                .WhereElementIsNotElementType()
                .ToList();

            if (elements.Count == 0)
                return JsonConvert.SerializeObject(new { success = true, tagged = 0, message = "No elements in view" });

            ElementId tagTypeId = req.tagTypeId != null
                ? new ElementId((int)req.tagTypeId)
                : FindDefaultTagType(doc, elements.First().Category);

            if (tagTypeId == null) return "{\"error\": \"No tag type found. Use /tag/types to find one.\"}";

            double offX = req.offsetX != null ? MmToFeet((double)req.offsetX) : 0;
            double offY = req.offsetY != null ? MmToFeet((double)req.offsetY) : MmToFeet(500);
            bool hasLeader = req.hasLeader != null && (bool)req.hasLeader;

            var taggedIds = new List<long>();
            using (var tx = new Transaction(doc, "MCP Tag Category"))
            {
                tx.Start();
                foreach (var elem in elements)
                {
                    try
                    {
                        var center = GetElementCenter(elem);
                        if (center == null) continue;
                        var tagPoint = new XYZ(center.X + offX, center.Y + offY, center.Z);
                        var tag = IndependentTag.Create(doc, tagTypeId, view.Id, new Reference(elem), hasLeader, TagOrientation.Horizontal, tagPoint);
                        taggedIds.Add(elem.Id.Value);
                    }
                    catch { /* skip elements that can't be tagged */ }
                }
                tx.Commit();
            }

            return JsonConvert.SerializeObject(new { success = true, tagged = taggedIds.Count, elementIds = taggedIds });
        }

        // ── Annotation: Dimensions ────────────────────────────────

        private static string CreateDimensionChain(Document doc, UIApplication app, string body)
        {
            /*
             * Dimension a chain of walls or grids along a line.
             * body: {
             *   elementIds: [int, ...],   -- walls or grids in order
             *   direction: "x" | "y",     -- dimension along X or Y axis
             *   offset?: double            -- how far the dim line sits from elements (mm, default 1000)
             * }
             */
            dynamic req = JsonConvert.DeserializeObject(body ?? "{}");
            var view = doc.ActiveView as View;
            if (view == null) return "{\"error\": \"No active view\"}";

            string dir = req.direction ?? "x";
            double offsetFt = req.offset != null ? MmToFeet((double)req.offset) : MmToFeet(1000);

            var geomOpt = new Options { ComputeReferences = true, View = view };
            var refArray = new ReferenceArray();
            var positions = new List<double>(); // for building the dim line

            foreach (int id in req.elementIds)
            {
                var elem = doc.GetElement(new ElementId(id));
                if (elem == null) continue;

                if (elem is Grid grid)
                {
                    // Grid references work directly
                    refArray.Append(new Reference(grid));
                    var curve = grid.GetCurvesInView(DatumExtentType.ViewSpecific, view).FirstOrDefault() as Line;
                    if (curve != null)
                        positions.Add(dir == "x" ? curve.GetEndPoint(0).X : curve.GetEndPoint(0).Y);
                }
                else if (elem is Wall wall)
                {
                    // Get wall faces perpendicular to dim direction
                    var geom = wall.get_Geometry(geomOpt);
                    foreach (var obj in geom)
                    {
                        if (obj is Solid solid)
                        {
                            foreach (Face face in solid.Faces)
                            {
                                if (face is PlanarFace pf)
                                {
                                    var normal = pf.FaceNormal;
                                    bool isTarget = dir == "x"
                                        ? Math.Abs(normal.X) > 0.9
                                        : Math.Abs(normal.Y) > 0.9;
                                    if (isTarget && face.Reference != null)
                                    {
                                        refArray.Append(face.Reference);
                                        positions.Add(dir == "x" ? pf.Origin.X : pf.Origin.Y);
                                    }
                                }
                            }
                            break;
                        }
                    }

                    var loc = (wall.Location as LocationCurve)?.Curve;
                    if (loc != null)
                        positions.Add(dir == "x" ? loc.GetEndPoint(0).X : loc.GetEndPoint(0).Y);
                }
            }

            if (refArray.Size < 2)
                return "{\"error\": \"Need at least 2 valid references. Ensure elements are walls or grids.\"}";

            // Build dimension line
            double minPos = positions.Min();
            double maxPos = positions.Max();
            double mid    = positions.Average();

            Line dimLine;
            if (dir == "x")
            {
                double y = GetDimensionLineOffset(doc, view, dir, offsetFt);
                dimLine = Line.CreateBound(new XYZ(minPos - MmToFeet(200), y, 0), new XYZ(maxPos + MmToFeet(200), y, 0));
            }
            else
            {
                double x = GetDimensionLineOffset(doc, view, dir, offsetFt);
                dimLine = Line.CreateBound(new XYZ(x, minPos - MmToFeet(200), 0), new XYZ(x, maxPos + MmToFeet(200), 0));
            }

            Dimension dim;
            using (var tx = new Transaction(doc, "MCP Dimension Chain"))
            {
                tx.Start();
                dim = doc.Create.NewDimension(view, dimLine, refArray);
                tx.Commit();
            }

            return JsonConvert.SerializeObject(new { success = true, dimensionId = dim.Id.Value, segmentCount = refArray.Size - 1 });
        }

        private static string DimensionElement(Document doc, UIApplication app, string body)
        {
            /*
             * Dimension the overall size of a single element (both faces).
             * body: {
             *   id: int,
             *   direction: "x" | "y",
             *   offset?: double   -- mm from element (default 800)
             * }
             */
            dynamic req = JsonConvert.DeserializeObject(body ?? "{}");
            var view = doc.ActiveView as View;

            int elemId = (int)req.id;
            string dir = req.direction ?? "x";
            double offsetFt = req.offset != null ? MmToFeet((double)req.offset) : MmToFeet(800);

            var elem = doc.GetElement(new ElementId(elemId));
            if (elem == null) return "{\"error\": \"Element not found\"}";

            var geomOpt = new Options { ComputeReferences = true, View = view };
            var refArray = new ReferenceArray();
            var positions = new List<(double pos, Reference reference)>();

            var geom = elem.get_Geometry(geomOpt);
            foreach (var obj in geom)
            {
                if (obj is Solid solid)
                {
                    foreach (Face face in solid.Faces)
                    {
                        if (face is PlanarFace pf && face.Reference != null)
                        {
                            var normal = pf.FaceNormal;
                            bool isTarget = dir == "x" ? Math.Abs(normal.X) > 0.9 : Math.Abs(normal.Y) > 0.9;
                            if (isTarget)
                                positions.Add((dir == "x" ? pf.Origin.X : pf.Origin.Y, face.Reference));
                        }
                    }
                    break;
                }
            }

            if (positions.Count < 2) return "{\"error\": \"Cannot find opposing faces for dimension\"}";

            var ordered = positions.OrderBy(p => p.pos).ToList();
            refArray.Append(ordered.First().reference);
            refArray.Append(ordered.Last().reference);

            double minPos = ordered.First().pos;
            double maxPos = ordered.Last().pos;

            Line dimLine;
            if (dir == "x")
            {
                double y = GetDimensionLineOffset(doc, view, dir, offsetFt);
                dimLine = Line.CreateBound(new XYZ(minPos - MmToFeet(100), y, 0), new XYZ(maxPos + MmToFeet(100), y, 0));
            }
            else
            {
                double x = GetDimensionLineOffset(doc, view, dir, offsetFt);
                dimLine = Line.CreateBound(new XYZ(x, minPos - MmToFeet(100), 0), new XYZ(x, maxPos + MmToFeet(100), 0));
            }

            Dimension dim;
            using (var tx = new Transaction(doc, "MCP Dimension Element"))
            {
                tx.Start();
                dim = doc.Create.NewDimension(view, dimLine, refArray);
                tx.Commit();
            }

            return JsonConvert.SerializeObject(new { success = true, dimensionId = dim.Id.Value });
        }

        // ── Annotation helpers ────────────────────────────────────

        private static XYZ GetElementCenter(Element elem)
        {
            if (elem.Location is LocationPoint lp) return lp.Point;
            if (elem.Location is LocationCurve lc)
            {
                var curve = lc.Curve;
                return (curve.GetEndPoint(0) + curve.GetEndPoint(1)) / 2;
            }
            var bb = elem.get_BoundingBox(null);
            if (bb != null) return (bb.Min + bb.Max) / 2;
            return null;
        }

        private static ElementId FindDefaultTagType(Document doc, Category category)
        {
            if (category == null) return null;

            // Map element categories to their tag categories
            var tagCategoryMap = new Dictionary<BuiltInCategory, BuiltInCategory>
            {
                [BuiltInCategory.OST_Walls]            = BuiltInCategory.OST_WallTags,
                [BuiltInCategory.OST_Doors]            = BuiltInCategory.OST_DoorTags,
                [BuiltInCategory.OST_Windows]          = BuiltInCategory.OST_WindowTags,
                [BuiltInCategory.OST_Rooms]            = BuiltInCategory.OST_RoomTags,
                [BuiltInCategory.OST_Floors]           = BuiltInCategory.OST_FloorTags,
                [BuiltInCategory.OST_Columns]          = BuiltInCategory.OST_StructuralColumnTags,
                [BuiltInCategory.OST_StructuralFraming]= BuiltInCategory.OST_StructuralFramingTags,
                [BuiltInCategory.OST_Furniture]        = BuiltInCategory.OST_MultiCategoryTags,
            };

            BuiltInCategory? tagBic = null;
            foreach (var kv in tagCategoryMap)
            {
                if (category.Id.Value == (int)kv.Key)
                {
                    tagBic = kv.Value;
                    break;
                }
            }

            var collector = tagBic.HasValue
                ? new FilteredElementCollector(doc).OfCategory(tagBic.Value)
                : new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_MultiCategoryTags);

            return collector.WhereElementIsElementType().FirstOrDefault()?.Id;
        }

        private static double GetDimensionLineOffset(Document doc, View view, string dir, double offsetFt)
        {
            // Place dimension line outside the bounding box of visible elements
            var bb = view.get_BoundingBox(view);
            if (bb == null) return offsetFt;
            return dir == "x" ? bb.Min.Y - offsetFt : bb.Min.X - offsetFt;
        }

        // ── Annotation style: learn / save / load / apply ────────

        /// <summary>Style file lives next to the .rvt, travels with the project.</summary>
        private static string StyleFilePath(Document doc)
        {
            string dir = string.IsNullOrEmpty(doc.PathName)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RevitMCP", "styles")
                : Path.GetDirectoryName(doc.PathName);
            string title = string.IsNullOrEmpty(doc.PathName)
                ? SanitizeFileName(doc.Title)
                : SanitizeFileName(Path.GetFileNameWithoutExtension(doc.PathName));
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, $"{title}_mcp_style.json");
        }

        private static string SanitizeFileName(string s) =>
            string.Concat(s.Split(Path.GetInvalidFileNameChars())).Trim();

        /// <summary>
        /// Analyse tags and dimensions in the active view.
        /// Returns per-category offset statistics + dimension spacing stats.
        /// </summary>
        private static string AnnotationStyleAnalyze(Document doc)
        {
            var view = doc.ActiveView;

            // ── Tags ─────────────────────────────────────────────────────────
            var tagOffsets = new Dictionary<string, List<(double dx, double dy, bool leader)>>();

            var allTags = new FilteredElementCollector(doc, view.Id)
                .OfClass(typeof(IndependentTag))
                .Cast<IndependentTag>()
                .Where(t => !t.IsOrphaned)
                .ToList();

            foreach (var tag in allTags)
            {
                try
                {
                    var taggedIds = tag.GetTaggedLocalElementIds();
                    if (!taggedIds.Any()) continue;

                    var elem = doc.GetElement(taggedIds.First());
                    if (elem == null) continue;

                    var center = GetElementCenter(elem);
                    if (center == null) continue;

                    var tagPos = tag.TagHeadPosition;
                    double dx = Math.Round(FeetToMm(tagPos.X - center.X), 0);
                    double dy = Math.Round(FeetToMm(tagPos.Y - center.Y), 0);

                    var cat = elem.Category?.Name ?? "Unknown";
                    if (!tagOffsets.ContainsKey(cat))
                        tagOffsets[cat] = new List<(double, double, bool)>();
                    tagOffsets[cat].Add((dx, dy, tag.HasLeader));
                }
                catch { }
            }

            var tagStyles = new Dictionary<string, object>();
            foreach (var kvp in tagOffsets)
            {
                var list = kvp.Value;
                double avgDx = list.Average(o => o.dx);
                double avgDy = list.Average(o => o.dy);
                double stdDx = Math.Sqrt(list.Average(o => Math.Pow(o.dx - avgDx, 2)));
                double stdDy = Math.Sqrt(list.Average(o => Math.Pow(o.dy - avgDy, 2)));
                int leaderPct = list.Count(o => o.leader) * 100 / list.Count;

                tagStyles[kvp.Key] = new
                {
                    offsetX_mm  = (int)Math.Round(avgDx),
                    offsetY_mm  = (int)Math.Round(avgDy),
                    stdDevX_mm  = (int)Math.Round(stdDx),
                    stdDevY_mm  = (int)Math.Round(stdDy),
                    hasLeader   = leaderPct >= 50,
                    leaderPct,
                    sampleCount = list.Count
                };
            }

            // ── Dimensions ───────────────────────────────────────────────────
            // Compute typical first-offset and stack-spacing from dim line Y positions
            var allDims = new FilteredElementCollector(doc, view.Id)
                .OfClass(typeof(Dimension))
                .Cast<Dimension>()
                .ToList();

            var dimLinePositions = new List<double>(); // positions along the minor axis (Y for horiz dims, X for vert)
            foreach (var d in allDims)
            {
                if (d.Curve is Line ln)
                {
                    var dir = ln.Direction;
                    // Horizontal dimension → use Y; Vertical → use X
                    double pos = Math.Abs(dir.X) > 0.7
                        ? FeetToMm(ln.GetEndPoint(0).Y)
                        : FeetToMm(ln.GetEndPoint(0).X);
                    dimLinePositions.Add(Math.Round(pos, 0));
                }
            }

            object dimStyle = null;
            if (dimLinePositions.Count >= 2)
            {
                var sorted  = dimLinePositions.Distinct().OrderBy(p => p).ToList();
                var spacings = sorted.Zip(sorted.Skip(1), (a, b) => Math.Abs(b - a)).ToList();
                dimStyle = new
                {
                    linePositions_mm = sorted,
                    avgSpacing_mm    = spacings.Count > 0 ? (int)spacings.Average() : 0,
                    sampleCount      = sorted.Count
                };
            }

            return JsonConvert.SerializeObject(new
            {
                viewName       = view.Name,
                analyzedAt     = DateTime.Now.ToString("yyyy-MM-dd HH:mm"),
                tagCount       = allTags.Count,
                dimensionCount = allDims.Count,
                tagStyles,
                dimensionStyle = dimStyle
            }, Formatting.Indented);
        }

        /// <summary>
        /// Analyse ALL plan/section/elevation views in the project and aggregate statistics.
        /// Returns the same format as AnnotationStyleAnalyze but with a much larger sample.
        /// </summary>
        private static string AnnotationStyleAnalyzeAll(Document doc)
        {
            // Collect views worth analysing (skip schedules, legends, 3D, project browser, etc.)
            var validTypes = new HashSet<ViewType>
            {
                ViewType.FloorPlan, ViewType.CeilingPlan, ViewType.Elevation,
                ViewType.Section, ViewType.Detail, ViewType.AreaPlan, ViewType.EngineeringPlan
            };

            var views = new FilteredElementCollector(doc)
                .OfClass(typeof(View))
                .Cast<View>()
                .Where(v => !v.IsTemplate && validTypes.Contains(v.ViewType))
                .ToList();

            // Accumulate: category → list of (dx, dy, hasLeader)
            var tagOffsets  = new Dictionary<string, List<(double dx, double dy, bool leader)>>();
            var dimSpacings = new List<double>();
            int totalTags   = 0;
            int totalDims   = 0;
            var viewNames   = new List<string>();

            foreach (var view in views)
            {
                try
                {
                    var tags = new FilteredElementCollector(doc, view.Id)
                        .OfClass(typeof(IndependentTag))
                        .Cast<IndependentTag>()
                        .Where(t => !t.IsOrphaned)
                        .ToList();

                    if (tags.Count == 0) continue;  // skip empty views

                    viewNames.Add(view.Name);
                    totalTags += tags.Count;

                    foreach (var tag in tags)
                    {
                        try
                        {
                            var taggedIds = tag.GetTaggedLocalElementIds();
                            if (!taggedIds.Any()) continue;

                            var elem = doc.GetElement(taggedIds.First());
                            if (elem == null) continue;

                            var center = GetElementCenter(elem);
                            if (center == null) continue;

                            var tagPos = tag.TagHeadPosition;
                            double dx = Math.Round(FeetToMm(tagPos.X - center.X), 0);
                            double dy = Math.Round(FeetToMm(tagPos.Y - center.Y), 0);

                            // Ignore implausible outliers (> 5 m offset — probably detached)
                            if (Math.Abs(dx) > 5000 || Math.Abs(dy) > 5000) continue;

                            var cat = elem.Category?.Name ?? "Unknown";
                            if (!tagOffsets.ContainsKey(cat))
                                tagOffsets[cat] = new List<(double, double, bool)>();
                            tagOffsets[cat].Add((dx, dy, tag.HasLeader));
                        }
                        catch { }
                    }

                    // Dimensions
                    var dims = new FilteredElementCollector(doc, view.Id)
                        .OfClass(typeof(Dimension))
                        .Cast<Dimension>()
                        .ToList();
                    totalDims += dims.Count;

                    var posList = new List<double>();
                    foreach (var d in dims)
                    {
                        if (d.Curve is Line ln)
                        {
                            var dir = ln.Direction;
                            double pos = Math.Abs(dir.X) > 0.7
                                ? FeetToMm(ln.GetEndPoint(0).Y)
                                : FeetToMm(ln.GetEndPoint(0).X);
                            posList.Add(Math.Round(pos, 0));
                        }
                    }

                    var sortedPos = posList.Distinct().OrderBy(p => p).ToList();
                    if (sortedPos.Count >= 2)
                    {
                        var sp = sortedPos.Zip(sortedPos.Skip(1), (a, b) => Math.Abs(b - a));
                        dimSpacings.AddRange(sp);
                    }
                }
                catch { }
            }

            // Build tag style stats
            var tagStyles = new Dictionary<string, object>();
            foreach (var kvp in tagOffsets.Where(k => k.Value.Count >= 2))
            {
                var list = kvp.Value;
                double avgDx = list.Average(o => o.dx);
                double avgDy = list.Average(o => o.dy);
                double stdDx = Math.Sqrt(list.Average(o => Math.Pow(o.dx - avgDx, 2)));
                double stdDy = Math.Sqrt(list.Average(o => Math.Pow(o.dy - avgDy, 2)));
                int leaderPct = list.Count(o => o.leader) * 100 / list.Count;

                tagStyles[kvp.Key] = new
                {
                    offsetX_mm  = (int)Math.Round(avgDx),
                    offsetY_mm  = (int)Math.Round(avgDy),
                    stdDevX_mm  = (int)Math.Round(stdDx),
                    stdDevY_mm  = (int)Math.Round(stdDy),
                    hasLeader   = leaderPct >= 50,
                    leaderPct,
                    sampleCount = list.Count
                };
            }

            object dimStyle = null;
            if (dimSpacings.Count >= 2)
            {
                dimStyle = new
                {
                    avgSpacing_mm = (int)dimSpacings.Average(),
                    medianSpacing_mm = (int)dimSpacings.OrderBy(x => x).ElementAt(dimSpacings.Count / 2),
                    sampleCount   = dimSpacings.Count
                };
            }

            return JsonConvert.SerializeObject(new
            {
                projectTitle   = doc.Title,
                analyzedAt     = DateTime.Now.ToString("yyyy-MM-dd HH:mm"),
                viewsAnalyzed  = viewNames.Count,
                totalTagCount  = totalTags,
                totalDimCount  = totalDims,
                tagStyles,
                dimensionStyle = dimStyle,
                viewsIncluded  = viewNames
            }, Formatting.Indented);
        }

        /// <summary>
        /// Merge multiple _mcp_style.json files into a master convention file.
        /// body: { files: ["path1.json", "path2.json", ...], outputPath: "master.json", masterName: "Office Convention" }
        /// </summary>
        private static string AnnotationStyleMerge(string body)
        {
            dynamic req = JsonConvert.DeserializeObject(body ?? "{}");
            var files = ((Newtonsoft.Json.Linq.JArray)req.files)?.Select(f => f.ToString()).ToList();
            string outputPath = req.outputPath ?? "";
            string masterName = req.masterName ?? "Master Convention";

            if (files == null || files.Count == 0)
                return "{\"error\": \"Provide 'files' array with paths to style JSON files.\"}";

            // Accumulate offsets per category from all files
            var allOffsets = new Dictionary<string, List<(double dx, double dy, bool leader, int samples)>>();
            var dimSpacings = new List<(double spacing, int samples)>();
            var sourceProjects = new List<string>();

            foreach (var file in files)
            {
                if (!File.Exists(file)) continue;

                try
                {
                    dynamic style = JsonConvert.DeserializeObject(File.ReadAllText(file, Encoding.UTF8));
                    string projTitle = (string)style.analysis?.projectTitle ?? (string)style.projectTitle ?? file;
                    sourceProjects.Add(projTitle);

                    var tagStyles = style.analysis?.tagStyles ?? style.tagStyles;
                    if (tagStyles == null) continue;

                    foreach (var prop in ((Newtonsoft.Json.Linq.JObject)tagStyles).Properties())
                    {
                        var s = prop.Value;
                        string cat = prop.Name;
                        int n = (int)(s["sampleCount"] ?? 1);

                        if (!allOffsets.ContainsKey(cat))
                            allOffsets[cat] = new List<(double, double, bool, int)>();

                        allOffsets[cat].Add((
                            (double)s["offsetX_mm"],
                            (double)s["offsetY_mm"],
                            (bool)(s["hasLeader"] ?? false),
                            n
                        ));
                    }

                    var dimStyle = style.analysis?.dimensionStyle ?? style.dimensionStyle;
                    if (dimStyle != null)
                    {
                        int n = (int)(dimStyle["sampleCount"] ?? 1);
                        dimSpacings.Add(((double)(dimStyle["avgSpacing_mm"] ?? 0), n));
                    }
                }
                catch { }
            }

            // Weighted average per category
            var merged = new Dictionary<string, object>();
            foreach (var kvp in allOffsets)
            {
                var list = kvp.Value;
                int totalSamples = list.Sum(l => l.samples);
                if (totalSamples == 0) continue;

                double wDx = list.Sum(l => l.dx * l.samples) / totalSamples;
                double wDy = list.Sum(l => l.dy * l.samples) / totalSamples;
                int leaderVotes = list.Count(l => l.leader);

                merged[kvp.Key] = new
                {
                    offsetX_mm  = (int)Math.Round(wDx),
                    offsetY_mm  = (int)Math.Round(wDy),
                    hasLeader   = leaderVotes > list.Count / 2,
                    sampleCount = totalSamples,
                    sourceCount = list.Count  // how many projects contributed
                };
            }

            object mergedDim = null;
            if (dimSpacings.Count > 0)
            {
                int total = dimSpacings.Sum(d => d.samples);
                double wSpacing = dimSpacings.Sum(d => d.spacing * d.samples) / total;
                mergedDim = new
                {
                    avgSpacing_mm = (int)Math.Round(wSpacing),
                    sampleCount   = total,
                    sourceCount   = dimSpacings.Count
                };
            }

            var master = new
            {
                masterName,
                createdAt     = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                createdBy     = Environment.UserName,
                sourceCount   = sourceProjects.Count,
                sourceProjects,
                tagStyles     = merged,
                dimensionStyle = mergedDim
            };

            string masterJson = JsonConvert.SerializeObject(master, Formatting.Indented);

            if (!string.IsNullOrEmpty(outputPath))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(outputPath));
                File.WriteAllText(outputPath, masterJson, Encoding.UTF8);
            }

            return JsonConvert.SerializeObject(new
            {
                success        = true,
                masterName,
                savedTo        = outputPath,
                categoriesMerged = merged.Count,
                sourceProjects,
                tagStyles      = merged
            });
        }

        /// <summary>
        /// Analyse the active view then persist the style to a JSON file
        /// next to the .rvt so the whole team can use it.
        /// </summary>
        private static string AnnotationStyleSave(Document doc, string body)
        {
            dynamic req       = JsonConvert.DeserializeObject(body ?? "{}");
            string styleName  = req.styleName ?? "Default";
            string notes      = req.notes     ?? "";

            // Run the analysis
            var analysisJson  = AnnotationStyleAnalyze(doc);
            dynamic analysis  = JsonConvert.DeserializeObject(analysisJson);

            var styleDoc = new
            {
                styleName,
                notes,
                projectTitle = doc.Title,
                projectPath  = doc.PathName,
                savedAt      = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                savedBy      = Environment.UserName,
                version      = 1,
                analysis
            };

            string path = StyleFilePath(doc);
            File.WriteAllText(path, JsonConvert.SerializeObject(styleDoc, Formatting.Indented), Encoding.UTF8);

            return JsonConvert.SerializeObject(new
            {
                success    = true,
                styleName,
                savedTo    = path,
                tagCategories = ((Newtonsoft.Json.Linq.JObject)analysis.tagStyles)?.Properties()
                                  .Select(p => p.Name).ToList()
            });
        }

        /// <summary>Load the project style file and return its contents.</summary>
        private static string AnnotationStyleLoad(Document doc)
        {
            string path = StyleFilePath(doc);
            if (!File.Exists(path))
                return JsonConvert.SerializeObject(new
                {
                    error    = "No style file found for this project.",
                    expected = path
                });

            var content = File.ReadAllText(path, Encoding.UTF8);
            return content; // already JSON
        }

        /// <summary>
        /// Apply saved style to place/move tags of a given category in the active view.
        /// body: { category: string, onlyUntagged: bool }
        /// </summary>
        private static string AnnotationStyleApply(Document doc, string body)
        {
            dynamic req      = JsonConvert.DeserializeObject(body ?? "{}");
            string  category = (string)req.category ?? "";
            bool onlyUntagged = req.onlyUntagged == null || (bool)req.onlyUntagged;

            // Load style
            string path = StyleFilePath(doc);
            if (!File.Exists(path))
                return "{\"error\": \"No style file found. Run save_annotation_style first.\"}";

            dynamic style = JsonConvert.DeserializeObject(File.ReadAllText(path));

            // Find style for this category
            dynamic catStyle = null;
            try { catStyle = style.analysis.tagStyles[category]; } catch { }
            if (catStyle == null)
                return JsonConvert.SerializeObject(new
                {
                    error      = $"No style data for category '{category}' in the style file.",
                    available  = ((Newtonsoft.Json.Linq.JObject)style.analysis.tagStyles)
                                   ?.Properties().Select(p => p.Name).ToList()
                });

            double offXFt  = MmToFeet((double)catStyle.offsetX_mm);
            double offYFt  = MmToFeet((double)catStyle.offsetY_mm);
            bool   leader  = (bool)catStyle.hasLeader;

            var view = doc.ActiveView;

            // Collect already-tagged element IDs if onlyUntagged
            var taggedIds = new HashSet<long>();
            if (onlyUntagged)
            {
                foreach (IndependentTag t in new FilteredElementCollector(doc, view.Id).OfClass(typeof(IndependentTag)))
                {
                    try { foreach (var id in t.GetTaggedLocalElementIds()) taggedIds.Add((int)id.Value); } catch { }
                }
            }

            var bic = GetBuiltInCategory(category);
            if (!bic.HasValue)
                return $"{{\"error\": \"Unknown category: {category}\"}}";

            var elems = new FilteredElementCollector(doc, view.Id)
                .OfCategory(bic.Value)
                .WhereElementIsNotElementType()
                .Where(e => !onlyUntagged || !taggedIds.Contains(e.Id.Value))
                .ToList();

            if (elems.Count == 0)
                return JsonConvert.SerializeObject(new { success = true, placed = 0, message = "No untagged elements found." });

            var tagTypeId = FindDefaultTagType(doc, elems.First().Category);
            if (tagTypeId == null)
                return "{\"error\": \"No tag family loaded for this category.\"}";

            int placed = 0;
            var errors = new List<string>();

            using (var tx = new Transaction(doc, "MCP Apply Annotation Style"))
            {
                tx.Start();
                foreach (var elem in elems)
                {
                    try
                    {
                        var center = GetElementCenter(elem);
                        if (center == null) continue;

                        var tagPt = new XYZ(center.X + offXFt, center.Y + offYFt, center.Z);
                        IndependentTag.Create(doc, tagTypeId, view.Id,
                            new Reference(elem), leader, TagOrientation.Horizontal, tagPt);
                        placed++;
                    }
                    catch (Exception ex) { errors.Add($"{elem.Id}: {ex.Message}"); }
                }
                tx.Commit();
            }

            return JsonConvert.SerializeObject(new
            {
                success     = true,
                category,
                placed,
                usedOffset  = new { x_mm = (double)catStyle.offsetX_mm, y_mm = (double)catStyle.offsetY_mm },
                hasLeader   = leader,
                errors      = errors.Take(5).ToList()
            });
        }

        // ParseQuery removed — all params are passed via POST body (JSON)

        // ── Unit conversion ───────────────────────────────────────

        private static double MmToFeet(double mm) => mm / 304.8;
        private static double FeetToMm(double ft)  => ft * 304.8;
        private static XYZ MmToFeet(double x, double y, double z = 0) =>
            new XYZ(MmToFeet(x), MmToFeet(y), MmToFeet(z));

        // ── Annotation: get / move tags ───────────────────────────

        private static string GetTagsInView(Document doc)
        {
            var view = doc.ActiveView;
            var tags = new FilteredElementCollector(doc, view.Id)
                .OfClass(typeof(IndependentTag))
                .Cast<IndependentTag>()
                .Select(tag =>
                {
                    var pos = tag.TagHeadPosition;
                    var bb  = tag.get_BoundingBox(view);

                    long   taggedId   = -1;
                    string taggedName = "";
                    string catName    = "";
                    try
                    {
                        var ids = tag.GetTaggedLocalElementIds();
                        if (ids.Count > 0)
                        {
                            taggedId = ids.First().Value;
                            var e = doc.GetElement(new ElementId(taggedId));
                            taggedName = e?.Name ?? "";
                            catName    = e?.Category?.Name ?? "";
                        }
                    }
                    catch { }

                    return new
                    {
                        id              = tag.Id.Value,
                        taggedElementId = taggedId,
                        taggedName,
                        category        = catName,
                        x_mm            = Math.Round(FeetToMm(pos.X), 1),
                        y_mm            = Math.Round(FeetToMm(pos.Y), 1),
                        hasLeader       = tag.HasLeader,
                        isOrphaned      = tag.IsOrphaned,
                        bbox = bb != null ? (object)new
                        {
                            minX = Math.Round(FeetToMm(bb.Min.X), 1),
                            minY = Math.Round(FeetToMm(bb.Min.Y), 1),
                            maxX = Math.Round(FeetToMm(bb.Max.X), 1),
                            maxY = Math.Round(FeetToMm(bb.Max.Y), 1)
                        } : null
                    };
                })
                .ToList();

            return JsonConvert.SerializeObject(new { count = tags.Count, tags });
        }

        private static string MoveTag(Document doc, string body)
        {
            dynamic req = JsonConvert.DeserializeObject(body ?? "{}");
            var tag = doc.GetElement(new ElementId((int)req.id)) as IndependentTag;
            if (tag == null) return "{\"error\": \"Tag not found\"}";

            using (var tx = new Transaction(doc, "MCP Move Tag"))
            {
                tx.Start();
                var cur = tag.TagHeadPosition;

                if (req.x != null && req.y != null)
                {
                    // Absolute position
                    tag.TagHeadPosition = new XYZ(MmToFeet((double)req.x), MmToFeet((double)req.y), cur.Z);
                }
                else
                {
                    // Relative offset
                    double dx = req.dx != null ? MmToFeet((double)req.dx) : 0;
                    double dy = req.dy != null ? MmToFeet((double)req.dy) : 0;
                    tag.TagHeadPosition = new XYZ(cur.X + dx, cur.Y + dy, cur.Z);
                }
                tx.Commit();
            }

            var np = tag.TagHeadPosition;
            return JsonConvert.SerializeObject(new
            {
                success = true,
                id      = (int)req.id,
                newX_mm = Math.Round(FeetToMm(np.X), 1),
                newY_mm = Math.Round(FeetToMm(np.Y), 1)
            });
        }

        private static string SetTagLeader(Document doc, string body)
        {
            dynamic req = JsonConvert.DeserializeObject(body ?? "{}");
            var tag = doc.GetElement(new ElementId((int)req.id)) as IndependentTag;
            if (tag == null) return "{\"error\": \"Tag not found\"}";

            bool hasLeader = req.hasLeader == null || (bool)req.hasLeader;

            using (var tx = new Transaction(doc, "MCP Set Tag Leader"))
            {
                tx.Start();
                tag.HasLeader = hasLeader;
                tx.Commit();
            }

            return JsonConvert.SerializeObject(new { success = true, id = (int)req.id, hasLeader });
        }

        /// <summary>
        /// Set orientation (Horizontal / Vertical) for one tag or all tags of a category in the active view.
        /// body: { id: int } OR { category: "Pipes", orientation: "Horizontal" }
        /// </summary>
        private static string SetTagOrientation(Document doc, string body)
        {
            dynamic req = JsonConvert.DeserializeObject(body ?? "{}");
            string orient = (string)req.orientation ?? "Horizontal";
            var tagOri = orient.Equals("Vertical", StringComparison.OrdinalIgnoreCase)
                ? TagOrientation.Vertical
                : TagOrientation.Horizontal;

            var view = doc.ActiveView;
            var fixedIds  = new List<long>();
            var errorList = new List<string>();

            // Single tag by id
            if (req.id != null)
            {
                var tag = doc.GetElement(new ElementId((int)req.id)) as IndependentTag;
                if (tag == null) return "{\"error\": \"Tag not found\"}";

                using (var tx = new Transaction(doc, "MCP Set Tag Orientation"))
                {
                    tx.Start();
                    try { tag.TagOrientation = tagOri; fixedIds.Add((int)req.id); } catch (Exception e) { errorList.Add(e.Message); }
                    tx.Commit();
                }
            }
            else
            {
                // All tags in view, optionally filtered by category name
                string catFilter = (string)req.category ?? "";

                var tags = new FilteredElementCollector(doc, view.Id)
                    .OfClass(typeof(IndependentTag))
                    .Cast<IndependentTag>()
                    .Where(t => !t.IsOrphaned)
                    .ToList();

                if (!string.IsNullOrEmpty(catFilter))
                {
                    tags = tags.Where(t =>
                    {
                        try
                        {
                            var tagged = doc.GetElement(t.GetTaggedLocalElementIds().First());
                            return tagged?.Category?.Name?.IndexOf(catFilter, StringComparison.OrdinalIgnoreCase) >= 0;
                        }
                        catch { return false; }
                    }).ToList();
                }

                using (var tx = new Transaction(doc, "MCP Set Tag Orientations"))
                {
                    tx.Start();
                    foreach (var tag in tags)
                    {
                        try { tag.TagOrientation = tagOri; fixedIds.Add(tag.Id.Value); }
                        catch (Exception e) { errorList.Add($"{tag.Id.Value}: {e.Message}"); }
                    }
                    tx.Commit();
                }
            }

            return JsonConvert.SerializeObject(new
            {
                success     = true,
                orientation = orient,
                fixed_count = fixedIds.Count,
                errors      = errorList.Take(5).ToList()
            });
        }

        // ── Annotation: get / move dimensions ────────────────────

        private static string GetDimensionsInView(Document doc)
        {
            var view = doc.ActiveView;
            var dims = new FilteredElementCollector(doc, view.Id)
                .OfClass(typeof(Dimension))
                .Cast<Dimension>()
                .Select(dim =>
                {
                    var line = dim.Curve as Line;
                    var bb   = dim.get_BoundingBox(view);

                    var segments = new List<object>();
                    try
                    {
                        if (dim.Segments != null)
                            foreach (DimensionSegment seg in dim.Segments)
                                segments.Add(new
                                {
                                    value     = seg.ValueString,
                                    value_mm  = seg.Value.HasValue ? (double?)Math.Round(FeetToMm(seg.Value.Value), 1) : null
                                });
                    }
                    catch { }

                    return new
                    {
                        id       = dim.Id.Value,
                        value    = dim.ValueString,
                        segments,
                        lineStart = line != null ? (object)new
                        {
                            x = Math.Round(FeetToMm(line.GetEndPoint(0).X), 1),
                            y = Math.Round(FeetToMm(line.GetEndPoint(0).Y), 1)
                        } : null,
                        lineEnd = line != null ? (object)new
                        {
                            x = Math.Round(FeetToMm(line.GetEndPoint(1).X), 1),
                            y = Math.Round(FeetToMm(line.GetEndPoint(1).Y), 1)
                        } : null,
                        bbox = bb != null ? (object)new
                        {
                            minX = Math.Round(FeetToMm(bb.Min.X), 1),
                            minY = Math.Round(FeetToMm(bb.Min.Y), 1),
                            maxX = Math.Round(FeetToMm(bb.Max.X), 1),
                            maxY = Math.Round(FeetToMm(bb.Max.Y), 1)
                        } : null
                    };
                })
                .ToList();

            return JsonConvert.SerializeObject(new { count = dims.Count, dimensions = dims });
        }

        private static string MoveDimension(Document doc, string body)
        {
            dynamic req = JsonConvert.DeserializeObject(body ?? "{}");
            var dim = doc.GetElement(new ElementId((int)req.id)) as Dimension;
            if (dim == null) return "{\"error\": \"Dimension not found\"}";

            double dx = req.dx != null ? MmToFeet((double)req.dx) : 0;
            double dy = req.dy != null ? MmToFeet((double)req.dy) : 0;

            using (var tx = new Transaction(doc, "MCP Move Dimension"))
            {
                tx.Start();
                ElementTransformUtils.MoveElement(doc, dim.Id, new XYZ(dx, dy, 0));
                tx.Commit();
            }

            return JsonConvert.SerializeObject(new { success = true, id = (int)req.id });
        }

        // ── Annotation: overlap detection ─────────────────────────

        private static string CheckAnnotationOverlaps(Document doc)
        {
            var view = doc.ActiveView;
            var items = new List<(long id, string type, BoundingBoxXYZ bb)>();

            // Collect tags
            foreach (IndependentTag tag in new FilteredElementCollector(doc, view.Id).OfClass(typeof(IndependentTag)))
            {
                var bb = tag.get_BoundingBox(view);
                if (bb != null) items.Add((tag.Id.Value, "Tag", bb));
            }

            // Collect dimensions
            foreach (Dimension dim in new FilteredElementCollector(doc, view.Id).OfClass(typeof(Dimension)))
            {
                var bb = dim.get_BoundingBox(view);
                if (bb != null) items.Add((dim.Id.Value, "Dimension", bb));
            }

            // Find overlapping pairs (O(n²) — fine for annotation counts)
            var overlaps = new List<object>();
            for (int i = 0; i < items.Count; i++)
            {
                for (int j = i + 1; j < items.Count; j++)
                {
                    var a = items[i];
                    var b = items[j];

                    bool ox = a.bb.Min.X < b.bb.Max.X && a.bb.Max.X > b.bb.Min.X;
                    bool oy = a.bb.Min.Y < b.bb.Max.Y && a.bb.Max.Y > b.bb.Min.Y;

                    if (ox && oy)
                    {
                        double overlapX = Math.Min(a.bb.Max.X, b.bb.Max.X) - Math.Max(a.bb.Min.X, b.bb.Min.X);
                        double overlapY = Math.Min(a.bb.Max.Y, b.bb.Max.Y) - Math.Max(a.bb.Min.Y, b.bb.Min.Y);

                        overlaps.Add(new
                        {
                            a = new { id = a.id, type = a.type },
                            b = new { id = b.id, type = b.type },
                            overlapX_mm = Math.Round(FeetToMm(overlapX), 1),
                            overlapY_mm = Math.Round(FeetToMm(overlapY), 1)
                        });
                    }
                }
            }

            return JsonConvert.SerializeObject(new
            {
                totalAnnotations = items.Count,
                overlapCount     = overlaps.Count,
                overlaps
            });
        }

        // ── Write operations ──────────────────────────────────────

        private static string GetTypes(Document doc, string body)
        {
            var req = JsonConvert.DeserializeObject<Dictionary<string, string>>(body ?? "{}");
            req.TryGetValue("category", out var categoryName);

            var bic = string.IsNullOrEmpty(categoryName) ? BuiltInCategory.OST_Walls : GetBuiltInCategory(categoryName) ?? BuiltInCategory.OST_Walls;

            var types = new FilteredElementCollector(doc)
                .OfCategory(bic)
                .WhereElementIsElementType()
                .Cast<ElementType>()
                .Select(t => new { id = t.Id.Value, name = t.Name, family = t.FamilyName })
                .OrderBy(t => t.name)
                .ToList();

            return JsonConvert.SerializeObject(new { category = categoryName, count = types.Count, types });
        }

        private static string CreateWall(Document doc, string body)
        {
            /*
             * body: {
             *   start: { x, y, z? },  end: { x, y, z? }   -- mm
             *   levelId: int,
             *   wallTypeId?: int,
             *   height?: double  -- mm, default 3000
             *   structural?: bool
             * }
             */
            dynamic req = JsonConvert.DeserializeObject(body ?? "{}");

            var startPt = MmToFeet((double)req.start.x, (double)req.start.y, req.start.z != null ? (double)req.start.z : 0);
            var endPt   = MmToFeet((double)req.end.x,   (double)req.end.y,   req.end.z   != null ? (double)req.end.z   : 0);
            var line    = Line.CreateBound(startPt, endPt);

            var levelId    = new ElementId((int)req.levelId);
            double height  = req.height != null ? MmToFeet((double)req.height) : MmToFeet(3000);
            bool structural = req.structural != null && (bool)req.structural;

            WallType wallType = null;
            if (req.wallTypeId != null)
                wallType = doc.GetElement(new ElementId((int)req.wallTypeId)) as WallType;
            wallType ??= new FilteredElementCollector(doc).OfClass(typeof(WallType)).Cast<WallType>().FirstOrDefault();

            Wall wall;
            using (var tx = new Transaction(doc, "MCP Create Wall"))
            {
                tx.Start();
                wall = Wall.Create(doc, line, wallType.Id, levelId, height, 0, false, structural);
                tx.Commit();
            }

            return JsonConvert.SerializeObject(new { success = true, id = wall.Id.Value, name = wall.Name });
        }

        private static string CreateFloor(Document doc, string body)
        {
            /*
             * body: {
             *   points: [{ x, y }],   -- mm, polygon (min 3 points)
             *   levelId: int,
             *   floorTypeId?: int,
             *   elevation?: double    -- offset from level in mm
             * }
             */
            dynamic req = JsonConvert.DeserializeObject(body ?? "{}");

            var levelId = new ElementId((int)req.levelId);
            var level   = doc.GetElement(levelId) as Level;

            var curveLoop = new CurveLoop();
            var pts = new List<XYZ>();
            foreach (var p in req.points)
                pts.Add(MmToFeet((double)p.x, (double)p.y, level?.Elevation ?? 0));

            for (int i = 0; i < pts.Count; i++)
                curveLoop.Append(Line.CreateBound(pts[i], pts[(i + 1) % pts.Count]));

            FloorType floorType = null;
            if (req.floorTypeId != null)
                floorType = doc.GetElement(new ElementId((int)req.floorTypeId)) as FloorType;
            floorType ??= new FilteredElementCollector(doc).OfClass(typeof(FloorType)).Cast<FloorType>().FirstOrDefault();

            Floor floor;
            using (var tx = new Transaction(doc, "MCP Create Floor"))
            {
                tx.Start();
                floor = Floor.Create(doc, new List<CurveLoop> { curveLoop }, floorType.Id, levelId);
                if (req.elevation != null)
                {
                    var offParam = floor.get_Parameter(BuiltInParameter.FLOOR_HEIGHTABOVELEVEL_PARAM);
                    offParam?.Set(MmToFeet((double)req.elevation));
                }
                tx.Commit();
            }

            return JsonConvert.SerializeObject(new { success = true, id = floor.Id.Value });
        }

        private static string CreateLevel(Document doc, string body)
        {
            /*
             * body: { elevation: double (mm), name?: string }
             */
            dynamic req = JsonConvert.DeserializeObject(body ?? "{}");
            double elev = MmToFeet((double)req.elevation);
            string name = req.name;

            Level level;
            using (var tx = new Transaction(doc, "MCP Create Level"))
            {
                tx.Start();
                level = Level.Create(doc, elev);
                if (!string.IsNullOrEmpty(name)) level.Name = name;
                tx.Commit();
            }

            return JsonConvert.SerializeObject(new { success = true, id = level.Id.Value, name = level.Name, elevation_mm = (double)req.elevation });
        }

        private static string CreateGrid(Document doc, string body)
        {
            /*
             * body: {
             *   start: { x, y },  end: { x, y }   -- mm
             *   name?: string
             * }
             */
            dynamic req = JsonConvert.DeserializeObject(body ?? "{}");

            var startPt = MmToFeet((double)req.start.x, (double)req.start.y);
            var endPt   = MmToFeet((double)req.end.x,   (double)req.end.y);
            var line    = Line.CreateBound(startPt, endPt);

            Grid grid;
            using (var tx = new Transaction(doc, "MCP Create Grid"))
            {
                tx.Start();
                grid = Grid.Create(doc, line);
                if (req.name != null) grid.Name = (string)req.name;
                tx.Commit();
            }

            return JsonConvert.SerializeObject(new { success = true, id = grid.Id.Value, name = grid.Name });
        }

        private static string PlaceColumn(Document doc, string body)
        {
            /*
             * body: {
             *   x, y: double (mm),
             *   levelId: int,
             *   familySymbolId: int,
             *   height?: double (mm)   -- sets top constraint offset
             *   structural?: bool
             * }
             */
            dynamic req = JsonConvert.DeserializeObject(body ?? "{}");

            var pt     = MmToFeet((double)req.x, (double)req.y);
            var level  = doc.GetElement(new ElementId((int)req.levelId)) as Level;
            var symbol = doc.GetElement(new ElementId((int)req.familySymbolId)) as FamilySymbol;
            if (symbol == null) return "{\"error\": \"FamilySymbol not found\"}";

            bool structural = req.structural == null || (bool)req.structural;

            FamilyInstance col;
            using (var tx = new Transaction(doc, "MCP Place Column"))
            {
                tx.Start();
                if (!symbol.IsActive) symbol.Activate();
                col = doc.Create.NewFamilyInstance(pt, symbol, level,
                    structural ? Autodesk.Revit.DB.Structure.StructuralType.Column
                               : Autodesk.Revit.DB.Structure.StructuralType.NonStructural);

                if (req.height != null)
                {
                    col.get_Parameter(BuiltInParameter.FAMILY_TOP_LEVEL_OFFSET_PARAM)?.Set(MmToFeet((double)req.height));
                }
                tx.Commit();
            }

            return JsonConvert.SerializeObject(new { success = true, id = col.Id.Value, name = col.Name });
        }

        private static string CreateBeam(Document doc, string body)
        {
            /*
             * body: {
             *   start: { x, y, z? },  end: { x, y, z? }   -- mm
             *   levelId: int,
             *   familySymbolId: int
             * }
             */
            dynamic req = JsonConvert.DeserializeObject(body ?? "{}");

            var level  = doc.GetElement(new ElementId((int)req.levelId)) as Level;
            double z   = level?.Elevation ?? 0;
            var startPt = MmToFeet((double)req.start.x, (double)req.start.y, req.start.z != null ? MmToFeet((double)req.start.z) : z);
            var endPt   = MmToFeet((double)req.end.x,   (double)req.end.y,   req.end.z   != null ? MmToFeet((double)req.end.z)   : z);
            var line    = Line.CreateBound(startPt, endPt);

            var symbol = doc.GetElement(new ElementId((int)req.familySymbolId)) as FamilySymbol;
            if (symbol == null) return "{\"error\": \"FamilySymbol not found\"}";

            FamilyInstance beam;
            using (var tx = new Transaction(doc, "MCP Create Beam"))
            {
                tx.Start();
                if (!symbol.IsActive) symbol.Activate();
                beam = doc.Create.NewFamilyInstance(line, symbol, level,
                    Autodesk.Revit.DB.Structure.StructuralType.Beam);
                tx.Commit();
            }

            return JsonConvert.SerializeObject(new { success = true, id = beam.Id.Value, name = beam.Name });
        }

        private static string CreateRoom(Document doc, string body)
        {
            /*
             * body: {
             *   x, y: double (mm)   -- point inside the room boundary
             *   levelId: int,
             *   name?: string,
             *   number?: string
             * }
             */
            dynamic req = JsonConvert.DeserializeObject(body ?? "{}");

            var level = doc.GetElement(new ElementId((int)req.levelId)) as Level;
            if (level == null) return "{\"error\": \"Level not found\"}";

            var uv = new UV(MmToFeet((double)req.x), MmToFeet((double)req.y));

            Room room;
            using (var tx = new Transaction(doc, "MCP Create Room"))
            {
                tx.Start();
                room = doc.Create.NewRoom(level, uv);
                if (req.name   != null) room.get_Parameter(BuiltInParameter.ROOM_NAME)?.Set((string)req.name);
                if (req.number != null) room.get_Parameter(BuiltInParameter.ROOM_NUMBER)?.Set((string)req.number);
                tx.Commit();
            }

            return JsonConvert.SerializeObject(new { success = true, id = room.Id.Value, name = room.get_Parameter(BuiltInParameter.ROOM_NAME)?.AsString(), number = room.get_Parameter(BuiltInParameter.ROOM_NUMBER)?.AsString() });
        }

        private static string DeleteElements(Document doc, string body)
        {
            /*
             * body: { ids: [int, ...] }
             */
            var req = JsonConvert.DeserializeObject<Dictionary<string, List<int>>>(body ?? "{}");
            if (!req.TryGetValue("ids", out var ids) || ids.Count == 0)
                return "{\"error\": \"Required: ids (list of element ids)\"}";

            var elemIds = ids.Select(i => new ElementId(i)).ToList();

            using (var tx = new Transaction(doc, "MCP Delete Elements"))
            {
                tx.Start();
                doc.Delete(elemIds);
                tx.Commit();
            }

            return JsonConvert.SerializeObject(new { success = true, deleted = ids.Count, ids });
        }

        private static string MoveElement(Document doc, string body)
        {
            /*
             * body: {
             *   id: int,
             *   dx, dy, dz?: double   -- offset in mm
             * }
             */
            dynamic req = JsonConvert.DeserializeObject(body ?? "{}");

            var elem = doc.GetElement(new ElementId((int)req.id));
            if (elem == null) return "{\"error\": \"Element not found\"}";

            var translation = MmToFeet(
                req.dx != null ? (double)req.dx : 0,
                req.dy != null ? (double)req.dy : 0,
                req.dz != null ? (double)req.dz : 0
            );

            using (var tx = new Transaction(doc, "MCP Move Element"))
            {
                tx.Start();
                ElementTransformUtils.MoveElement(doc, elem.Id, translation);
                tx.Commit();
            }

            return JsonConvert.SerializeObject(new { success = true, id = (int)req.id });
        }
    }
}
