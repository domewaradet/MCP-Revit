using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using System;
using System.Collections.Generic;
using System.Linq;

namespace RevitMcpAddin
{
    [Transaction(TransactionMode.Manual)]
    public class DimGridsCommand : IExternalCommand
    {
        private struct GridEntry
        {
            public Grid Grid;
            public RevitLinkInstance Link;   // null → host
            public Transform Transform;      // link-to-host; Identity → host
        }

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

            // ── Gather grids (host + all links) ──────────────────────────────
            var allEntries = new List<GridEntry>();

            foreach (var g in new FilteredElementCollector(doc, view.Id)
                .OfClass(typeof(Grid)).Cast<Grid>())
                allEntries.Add(new GridEntry { Grid = g, Link = null, Transform = Transform.Identity });

            foreach (var link in new FilteredElementCollector(doc, view.Id)
                .OfClass(typeof(RevitLinkInstance)).Cast<RevitLinkInstance>())
            {
                var linkedDoc = link.GetLinkDocument();
                if (linkedDoc == null) continue;
                var tf = link.GetTotalTransform();

                foreach (var g in new FilteredElementCollector(linkedDoc)
                    .OfClass(typeof(Grid)).Cast<Grid>())
                    allEntries.Add(new GridEntry { Grid = g, Link = link, Transform = tf });
            }

            if (allEntries.Count < 2)
            {
                TaskDialog.Show("Dim Grids", "Need at least 2 grid lines in this view.");
                return Result.Cancelled;
            }

            int dimCount = 0;
            using (var tx = new Transaction(doc, "Dim Grids"))
            {
                tx.Start();

                // Vertical grids (run along Y) → measure X → place above (−Y)
                var vGrids = allEntries
                    .Where(e => IsGridPerpTo(e, XYZ.BasisX))
                    .OrderBy(e => MidPointHost(e).X)
                    .ToList();

                if (vGrids.Count >= 2)
                {
                    dimCount += CreateOverallDim(doc, view, vGrids, "x", 3500);
                    dimCount += CreateSegmentsDim(doc, view, vGrids, "x", 2500);
                }

                // Horizontal grids (run along X) → measure Y → place left (−X)
                var hGrids = allEntries
                    .Where(e => IsGridPerpTo(e, XYZ.BasisY))
                    .OrderBy(e => MidPointHost(e).Y)
                    .ToList();

                if (hGrids.Count >= 2)
                {
                    dimCount += CreateOverallDim(doc, view, hGrids, "y", 3500);
                    dimCount += CreateSegmentsDim(doc, view, hGrids, "y", 2500);
                }

                tx.Commit();
            }

            TaskDialog.Show("Dim Grids",
                dimCount > 0
                    ? $"Created {dimCount} grid dimension chain(s)."
                    : "Could not create grid dimensions (check grid orientations).");

            return Result.Succeeded;
        }

        // ── helpers ──────────────────────────────────────────────────────────

        private static XYZ GridDirHost(GridEntry e)
        {
            var local = (e.Grid.Curve.GetEndPoint(1) - e.Grid.Curve.GetEndPoint(0)).Normalize();
            return e.Link == null ? local : e.Transform.OfVector(local).Normalize();
        }

        private static bool IsGridPerpTo(GridEntry e, XYZ axis)
            => Math.Abs(GridDirHost(e).DotProduct(axis)) < 0.1;

        private static XYZ MidPointHost(GridEntry e)
        {
            var c = e.Grid.Curve;
            var local = (c.GetEndPoint(0) + c.GetEndPoint(1)) / 2.0;
            return e.Link == null ? local : e.Transform.OfPoint(local);
        }

        private static Reference GridRef(GridEntry e)
        {
            var r = new Reference(e.Grid);
            return e.Link == null ? r : r.CreateLinkReference(e.Link);
        }

        private static int CreateOverallDim(Document doc, View view,
            List<GridEntry> grids, string direction, double offsetMm)
        {
            var refs = new ReferenceArray();
            refs.Append(GridRef(grids.First()));
            refs.Append(GridRef(grids.Last()));

            return PlaceDim(doc, view, refs, grids.Select(MidPointHost), direction, offsetMm / 304.8);
        }

        private static int CreateSegmentsDim(Document doc, View view,
            List<GridEntry> grids, string direction, double offsetMm)
        {
            var refs = new ReferenceArray();
            foreach (var g in grids)
                refs.Append(GridRef(g));

            return PlaceDim(doc, view, refs, grids.Select(MidPointHost), direction, offsetMm / 304.8);
        }

        private static int PlaceDim(Document doc, View view, ReferenceArray refs,
            IEnumerable<XYZ> points, string direction, double offsetFt)
        {
            if (refs.Size < 2) return 0;

            XYZ lineDir = direction == "x" ? XYZ.BasisX : XYZ.BasisY;
            XYZ perpDir = direction == "x" ? XYZ.BasisY : XYZ.BasisX;

            double minPerp = double.MaxValue;
            double maxMain = double.MinValue;
            double minMain = double.MaxValue;

            foreach (var pt in points)
            {
                minPerp = Math.Min(minPerp, pt.DotProduct(perpDir));
                maxMain = Math.Max(maxMain, pt.DotProduct(lineDir));
                minMain = Math.Min(minMain, pt.DotProduct(lineDir));
            }

            if (maxMain <= minMain) return 0;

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
