using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using System;
using System.Linq;

namespace RevitMcpAddin
{
    /// <summary>
    /// Dimension all grid lines visible in the active view.
    /// Creates one chain for vertical grids (X direction)
    /// and one chain for horizontal grids (Y direction).
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public class DimGridsCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            var uiDoc = commandData.Application.ActiveUIDocument;
            var doc   = uiDoc.Document;
            var view  = doc.ActiveView;

            if (view.ViewType == ViewType.ProjectBrowser ||
                view.ViewType == ViewType.Schedule)
            {
                TaskDialog.Show("Dim Grids", "Please open a floor plan or section view first.");
                return Result.Cancelled;
            }

            var grids = new FilteredElementCollector(doc, view.Id)
                .OfClass(typeof(Grid))
                .Cast<Grid>()
                .ToList();

            if (grids.Count < 2)
            {
                TaskDialog.Show("Dim Grids", "Need at least 2 grid lines in this view.");
                return Result.Cancelled;
            }

            int dimCount = 0;
            using (var tx = new Transaction(doc, "Dim Grids"))
            {
                tx.Start();

                // Vertical grids (perpendicular to X) → dimension along X
                var vGrids = grids
                    .Where(g => IsGridPerpTo(g, XYZ.BasisX))
                    .OrderBy(g => g.Curve.GetEndPoint(0).X)
                    .ToList();

                if (vGrids.Count >= 2)
                    dimCount += CreateGridDim(doc, view, vGrids, "x", 2000);

                // Horizontal grids (perpendicular to Y) → dimension along Y
                var hGrids = grids
                    .Where(g => IsGridPerpTo(g, XYZ.BasisY))
                    .OrderBy(g => g.Curve.GetEndPoint(0).Y)
                    .ToList();

                if (hGrids.Count >= 2)
                    dimCount += CreateGridDim(doc, view, hGrids, "y", 2000);

                tx.Commit();
            }

            TaskDialog.Show("Dim Grids",
                dimCount > 0
                    ? $"Created {dimCount} grid dimension chain(s)."
                    : "Could not create grid dimensions (check grid orientations).");

            return Result.Succeeded;
        }

        // ── helpers ──────────────────────────────────────────────────────────

        /// <summary>True if the grid line runs perpendicular to <paramref name="axis"/>.</summary>
        private static bool IsGridPerpTo(Grid grid, XYZ axis)
        {
            var dir = (grid.Curve.GetEndPoint(1) - grid.Curve.GetEndPoint(0)).Normalize();
            // grid is perp to axis when its direction is parallel to the other axis
            return Math.Abs(dir.DotProduct(axis)) < 0.1;
        }

        private static int CreateGridDim(Document doc, View view,
            System.Collections.Generic.List<Grid> grids, string direction, double offsetMm)
        {
            double offsetFt = offsetMm / 304.8;
            XYZ lineDir = direction == "x" ? XYZ.BasisX : XYZ.BasisY;
            XYZ perpDir = direction == "x" ? XYZ.BasisY : XYZ.BasisX;

            var refs = new ReferenceArray();
            double minPerp = double.MaxValue, maxMain = double.MinValue, minMain = double.MaxValue;

            foreach (var grid in grids)
            {
                refs.Append(new Reference(grid));
                var pt = grid.Curve.GetEndPoint(0);
                minPerp = Math.Min(minPerp, pt.DotProduct(perpDir));
                maxMain = Math.Max(maxMain, pt.DotProduct(lineDir));
                minMain = Math.Min(minMain, pt.DotProduct(lineDir));
            }

            if (refs.Size < 2 || maxMain <= minMain) return 0;

            double perpPos = minPerp - offsetFt;
            var pt1 = lineDir * minMain + perpDir * perpPos;
            var pt2 = lineDir * maxMain + perpDir * perpPos;

            try
            {
                doc.Create.NewDimension(view, Line.CreateBound(pt1, pt2), refs);
                return 1;
            }
            catch { return 0; }
        }
    }
}
