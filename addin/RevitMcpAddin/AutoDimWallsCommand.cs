using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using System;
using System.Collections.Generic;
using System.Linq;

namespace RevitMcpAddin
{
    /// <summary>
    /// Auto-dimension all walls visible in the active view.
    /// Groups walls by orientation (horizontal / vertical) and creates
    /// one dimension chain per group per direction.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public class AutoDimWallsCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            var uiDoc = commandData.Application.ActiveUIDocument;
            var doc   = uiDoc.Document;
            var view  = doc.ActiveView;

            if (view.ViewType == ViewType.ProjectBrowser ||
                view.ViewType == ViewType.Schedule ||
                view.ViewType == ViewType.Undefined)
            {
                TaskDialog.Show("Auto Dim Walls", "Please open a floor plan or section view first.");
                return Result.Cancelled;
            }

            // Collect all walls visible in the active view
            var walls = new FilteredElementCollector(doc, view.Id)
                .OfClass(typeof(Wall))
                .Cast<Wall>()
                .Where(w => w.Location is LocationCurve)
                .ToList();

            if (walls.Count == 0)
            {
                TaskDialog.Show("Auto Dim Walls", "No walls found in this view.");
                return Result.Cancelled;
            }

            int dimCount = 0;
            using (var tx = new Transaction(doc, "Auto Dim Walls"))
            {
                tx.Start();

                // Separate walls into horizontal (along X) and vertical (along Y)
                var hWalls = walls.Where(w => IsHorizontal(w)).OrderBy(w => GetMidPoint(w).X).ToList();
                var vWalls = walls.Where(w => !IsHorizontal(w)).OrderBy(w => GetMidPoint(w).Y).ToList();

                // Dimension horizontal walls along Y axis (perpendicular)
                if (hWalls.Count >= 2)
                    dimCount += DimGroup(doc, view, hWalls, "y", 1500);

                // Dimension vertical walls along X axis (perpendicular)
                if (vWalls.Count >= 2)
                    dimCount += DimGroup(doc, view, vWalls, "x", 1500);

                tx.Commit();
            }

            TaskDialog.Show("Auto Dim Walls",
                $"Created {dimCount} dimension line(s) across {walls.Count} walls.");
            return Result.Succeeded;
        }

        // ── helpers ──────────────────────────────────────────────────────────

        private static bool IsHorizontal(Wall wall)
        {
            var curve = ((LocationCurve)wall.Location).Curve;
            var dir = (curve.GetEndPoint(1) - curve.GetEndPoint(0)).Normalize();
            return Math.Abs(dir.X) > Math.Abs(dir.Y);
        }

        private static XYZ GetMidPoint(Wall wall)
        {
            var curve = ((LocationCurve)wall.Location).Curve;
            return curve.Evaluate(0.5, true);
        }

        private static int DimGroup(Document doc, View view, List<Wall> walls, string direction, double offsetMm)
        {
            double offsetFt = offsetMm / 304.8;
            XYZ lineDir  = direction == "x" ? XYZ.BasisX : XYZ.BasisY;
            XYZ perpDir  = direction == "x" ? XYZ.BasisY : XYZ.BasisX;

            var refs = new ReferenceArray();
            double minPerp = double.MaxValue;
            double maxMain = double.MinValue;
            double minMain = double.MaxValue;

            foreach (var wall in walls)
            {
                // Both exterior + interior → shows wall thickness and clear opening
                var allFaceRefs = HostObjectUtils.GetSideFaces(wall, ShellLayerType.Exterior)
                    .Concat(HostObjectUtils.GetSideFaces(wall, ShellLayerType.Interior));

                foreach (var faceRef in allFaceRefs)
                {
                    if (wall.GetGeometryObjectFromReference(faceRef) is PlanarFace face)
                    {
                        var n = face.FaceNormal;
                        if (Math.Abs(n.DotProduct(lineDir)) > 0.9)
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

            if (refs.Size < 2 || maxMain <= minMain) return 0;

            double perpPos = minPerp - offsetFt;
            XYZ pt1 = lineDir * minMain + perpDir * perpPos;
            XYZ pt2 = lineDir * maxMain + perpDir * perpPos;
            var dimLine = Line.CreateBound(pt1, pt2);

            try
            {
                doc.Create.NewDimension(view, dimLine, refs);
                return 1;
            }
            catch
            {
                return 0;
            }
        }
    }
}
