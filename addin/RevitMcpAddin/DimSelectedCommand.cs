using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using System;
using System.Collections.Generic;
using System.Linq;

namespace RevitMcpAddin
{
    /// <summary>
    /// Dimension the currently selected walls or grids.
    /// Select 2+ walls/grids first, then click this button.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public class DimSelectedCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            var uiDoc = commandData.Application.ActiveUIDocument;
            var doc   = uiDoc.Document;
            var view  = doc.ActiveView;

            var selection = uiDoc.Selection.GetElementIds()
                .Select(id => doc.GetElement(id))
                .ToList();

            var walls = selection.OfType<Wall>().ToList();
            var grids = selection.OfType<Grid>().ToList();

            if (walls.Count < 2 && grids.Count < 2)
            {
                TaskDialog.Show("Dim Selected",
                    "Please select 2 or more walls or grid lines first.");
                return Result.Cancelled;
            }

            int dimCount = 0;
            using (var tx = new Transaction(doc, "Dim Selected"))
            {
                tx.Start();

                if (walls.Count >= 2)
                {
                    dimCount += TryDimWalls(doc, view, walls, "x", 1200);
                    dimCount += TryDimWalls(doc, view, walls, "y", 1200);
                }

                if (grids.Count >= 2)
                {
                    dimCount += TryDimGrids(doc, view, grids, "x", 1200);
                    dimCount += TryDimGrids(doc, view, grids, "y", 1200);
                }

                tx.Commit();
            }

            TaskDialog.Show("Dim Selected", $"Created {dimCount} dimension line(s).");
            return Result.Succeeded;
        }

        // ── walls ─────────────────────────────────────────────────────────────

        private static int TryDimWalls(Document doc, View view, List<Wall> walls, string direction, double offsetMm)
        {
            double offsetFt = offsetMm / 304.8;
            XYZ lineDir = direction == "x" ? XYZ.BasisX : XYZ.BasisY;
            XYZ perpDir = direction == "x" ? XYZ.BasisY : XYZ.BasisX;

            var refs = new ReferenceArray();
            double minPerp = double.MaxValue, maxMain = double.MinValue, minMain = double.MaxValue;

            foreach (var wall in walls)
            {
                // Include BOTH exterior and interior faces so each wall contributes
                // two references → dimension shows wall thickness + clear opening alternately
                var allFaceRefs = HostObjectUtils.GetSideFaces(wall, ShellLayerType.Exterior)
                    .Concat(HostObjectUtils.GetSideFaces(wall, ShellLayerType.Interior));

                foreach (var faceRef in allFaceRefs)
                {
                    if (wall.GetGeometryObjectFromReference(faceRef) is PlanarFace face)
                    {
                        if (Math.Abs(face.FaceNormal.DotProduct(lineDir)) > 0.9)
                        {
                            refs.Append(faceRef);
                            var o = face.Origin;
                            minPerp = Math.Min(minPerp, o.DotProduct(perpDir));
                            maxMain = Math.Max(maxMain, o.DotProduct(lineDir));
                            minMain = Math.Min(minMain, o.DotProduct(lineDir));
                        }
                    }
                }
            }

            return CreateDim(doc, view, refs, lineDir, perpDir, minMain, maxMain, minPerp - offsetFt);
        }

        // ── grids ─────────────────────────────────────────────────────────────

        private static int TryDimGrids(Document doc, View view, List<Grid> grids, string direction, double offsetMm)
        {
            double offsetFt = offsetMm / 304.8;
            XYZ lineDir = direction == "x" ? XYZ.BasisX : XYZ.BasisY;
            XYZ perpDir = direction == "x" ? XYZ.BasisY : XYZ.BasisX;

            // filter grids perpendicular to dimension direction
            var filtered = grids.Where(g =>
            {
                var gDir = (g.Curve.GetEndPoint(1) - g.Curve.GetEndPoint(0)).Normalize();
                return Math.Abs(gDir.DotProduct(perpDir)) > 0.9;
            }).OrderBy(g => g.Curve.GetEndPoint(0).DotProduct(lineDir)).ToList();

            if (filtered.Count < 2) return 0;

            var refs = new ReferenceArray();
            double minPerp = double.MaxValue, maxMain = double.MinValue, minMain = double.MaxValue;

            foreach (var grid in filtered)
            {
                refs.Append(new Reference(grid));
                var pt = grid.Curve.GetEndPoint(0);
                minPerp = Math.Min(minPerp, pt.DotProduct(perpDir));
                maxMain = Math.Max(maxMain, pt.DotProduct(lineDir));
                minMain = Math.Min(minMain, pt.DotProduct(lineDir));
            }

            return CreateDim(doc, view, refs, lineDir, perpDir, minMain, maxMain, minPerp - offsetFt);
        }

        // ── shared ────────────────────────────────────────────────────────────

        private static int CreateDim(Document doc, View view, ReferenceArray refs,
            XYZ lineDir, XYZ perpDir, double minMain, double maxMain, double perpPos)
        {
            if (refs.Size < 2 || maxMain <= minMain) return 0;
            try
            {
                var pt1 = lineDir * minMain + perpDir * perpPos;
                var pt2 = lineDir * maxMain + perpDir * perpPos;
                doc.Create.NewDimension(view, Line.CreateBound(pt1, pt2), refs);
                return 1;
            }
            catch { return 0; }
        }
    }
}
