using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using System;
using System.Collections.Generic;
using System.Linq;

namespace RevitMcpAddin
{
    [Transaction(TransactionMode.Manual)]
    public class AutoDimCommand : IExternalCommand
    {
        private struct WallEntry
        {
            public Wall Wall;
            public RevitLinkInstance Link;   // null → host
            public Transform Transform;      // link-to-host; Identity → host
        }

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            var uiDoc = commandData.Application.ActiveUIDocument;
            var doc   = uiDoc.Document;
            var view  = doc.ActiveView;

            if (view.ViewType == ViewType.ProjectBrowser ||
                view.ViewType == ViewType.Schedule ||
                view.ViewType == ViewType.Undefined)
            {
                TaskDialog.Show("Auto Dim", "Please open a floor plan or section view first.");
                return Result.Cancelled;
            }

            // ── Gather walls (host + all links) ──────────────────────────────
            var allEntries = new List<WallEntry>();

            foreach (var w in new FilteredElementCollector(doc, view.Id)
                .OfClass(typeof(Wall)).Cast<Wall>()
                .Where(w => w.Location is LocationCurve))
                allEntries.Add(new WallEntry { Wall = w, Link = null, Transform = Transform.Identity });

            var viewBB = view.get_BoundingBox(null);
            foreach (var link in new FilteredElementCollector(doc, view.Id)
                .OfClass(typeof(RevitLinkInstance)).Cast<RevitLinkInstance>())
            {
                var linkedDoc = link.GetLinkDocument();
                if (linkedDoc == null) continue;
                var tf    = link.GetTotalTransform();
                var tfInv = tf.Inverse;
                var lMin  = tfInv.OfPoint(viewBB.Min);
                var lMax  = tfInv.OfPoint(viewBB.Max);
                var outline = new Outline(
                    new XYZ(Math.Min(lMin.X, lMax.X), Math.Min(lMin.Y, lMax.Y), Math.Min(lMin.Z, lMax.Z)),
                    new XYZ(Math.Max(lMin.X, lMax.X), Math.Max(lMin.Y, lMax.Y), Math.Max(lMin.Z, lMax.Z)));

                foreach (var w in new FilteredElementCollector(linkedDoc)
                    .OfClass(typeof(Wall))
                    .WherePasses(new BoundingBoxIntersectsFilter(outline))
                    .Cast<Wall>()
                    .Where(w => w.Location is LocationCurve))
                    allEntries.Add(new WallEntry { Wall = w, Link = link, Transform = tf });
            }

            if (allEntries.Count < 2)
            {
                TaskDialog.Show("Auto Dim", "No walls found in this view (host or linked).");
                return Result.Cancelled;
            }

            // Host-only entries for opening chain (solid geometry refs cross-link is unreliable)
            var hostOnly = allEntries.Where(e => e.Link == null).ToList();

            int dimCount = 0;
            using (var tx = new Transaction(doc, "Auto Dim"))
            {
                tx.Start();

                var hWalls = allEntries.Where(IsHorizontal).OrderBy(e => MidPointHost(e).X).ToList();
                var vWalls = allEntries.Where(e => !IsHorizontal(e)).OrderBy(e => MidPointHost(e).Y).ToList();

                // Outer (2500mm): exterior face only — clear bay spans
                // Inner (1500mm): ext + int faces — wall thicknesses
                if (hWalls.Count >= 2)
                {
                    dimCount += DimGroup(doc, view, hWalls, "y", 2500, exterior: true);
                    dimCount += DimGroup(doc, view, hWalls, "y", 1500, exterior: false);
                }
                if (vWalls.Count >= 2)
                {
                    dimCount += DimGroup(doc, view, vWalls, "x", 2500, exterior: true);
                    dimCount += DimGroup(doc, view, vWalls, "x", 1500, exterior: false);
                }

                // Innermost (700mm): wall solid faces → includes door/window opening edges
                if (hostOnly.Count >= 2)
                {
                    dimCount += DimGroupWithOpenings(doc, view, hostOnly, "x", 700);
                    dimCount += DimGroupWithOpenings(doc, view, hostOnly, "y", 700);
                }

                tx.Commit();
            }

            TaskDialog.Show("Auto Dim", $"Created {dimCount} dimension chain(s) across {allEntries.Count} wall(s).");
            return Result.Succeeded;
        }

        // ── helpers ──────────────────────────────────────────────────────────

        private static XYZ WallDirHost(WallEntry e)
        {
            var curve = ((LocationCurve)e.Wall.Location).Curve;
            var local = (curve.GetEndPoint(1) - curve.GetEndPoint(0)).Normalize();
            return e.Link == null ? local : e.Transform.OfVector(local).Normalize();
        }

        private static bool IsHorizontal(WallEntry e)
        {
            var d = WallDirHost(e);
            return Math.Abs(d.X) > Math.Abs(d.Y);
        }

        private static XYZ MidPointHost(WallEntry e)
        {
            var curve = ((LocationCurve)e.Wall.Location).Curve;
            var local = curve.Evaluate(0.5, true);
            return e.Link == null ? local : e.Transform.OfPoint(local);
        }

        /// <summary>Two outer chains using HostObjectUtils face references (fast, reliable).</summary>
        private static int DimGroup(Document doc, View view, List<WallEntry> entries,
            string direction, double offsetMm, bool exterior)
        {
            double offsetFt = offsetMm / 304.8;
            XYZ lineDir = direction == "x" ? XYZ.BasisX : XYZ.BasisY;
            XYZ perpDir = direction == "x" ? XYZ.BasisY : XYZ.BasisX;

            var refs   = new ReferenceArray();
            double minPerp = double.MaxValue, maxMain = double.MinValue, minMain = double.MaxValue;

            foreach (var entry in entries)
            {
                IEnumerable<Reference> localRefs =
                    HostObjectUtils.GetSideFaces(entry.Wall, ShellLayerType.Exterior);
                if (!exterior)
                    localRefs = localRefs.Concat(
                        HostObjectUtils.GetSideFaces(entry.Wall, ShellLayerType.Interior));

                foreach (var localRef in localRefs)
                {
                    if (entry.Wall.GetGeometryObjectFromReference(localRef) is PlanarFace face)
                    {
                        XYZ hostNormal = entry.Link == null
                            ? face.FaceNormal
                            : entry.Transform.OfVector(face.FaceNormal).Normalize();
                        XYZ hostOrigin = entry.Link == null
                            ? face.Origin
                            : entry.Transform.OfPoint(face.Origin);

                        if (Math.Abs(hostNormal.DotProduct(lineDir)) > 0.9)
                        {
                            Reference hostRef = entry.Link == null
                                ? localRef
                                : localRef.CreateLinkReference(entry.Link);
                            refs.Append(hostRef);
                            minPerp = Math.Min(minPerp, hostOrigin.DotProduct(perpDir));
                            maxMain = Math.Max(maxMain, hostOrigin.DotProduct(lineDir));
                            minMain = Math.Min(minMain, hostOrigin.DotProduct(lineDir));
                        }
                    }
                }
            }

            return PlaceDim(doc, view, refs, lineDir, perpDir, minMain, maxMain, minPerp - offsetFt);
        }

        /// <summary>
        /// Innermost chain: reads wall solid geometry to capture door/window opening edges.
        /// Uses ALL walls (both horizontal and vertical) so opening jambs in every wall
        /// orientation are included in the correct direction's chain.
        /// Host walls only — solid geometry refs from linked docs are not reliable cross-link.
        /// </summary>
        private static int DimGroupWithOpenings(Document doc, View view,
            List<WallEntry> hostWalls, string direction, double offsetMm)
        {
            double offsetFt = offsetMm / 304.8;
            XYZ lineDir = direction == "x" ? XYZ.BasisX : XYZ.BasisY;
            XYZ perpDir = direction == "x" ? XYZ.BasisY : XYZ.BasisX;

            // Collect (position-along-lineDir, perp-position, Reference)
            var candidates = new List<(double pos, double perp, Reference r)>();

            var opt = new Options { ComputeReferences = true, View = view };

            foreach (var entry in hostWalls)
            {
                GeometryElement geom;
                try { geom = entry.Wall.get_Geometry(opt); }
                catch { continue; }
                if (geom == null) continue;

                foreach (GeometryObject obj in geom)
                {
                    if (!(obj is Solid solid) || solid.Volume < 1e-9) continue;

                    foreach (Face face in solid.Faces)
                    {
                        if (!(face is PlanarFace pf) || pf.Reference == null) continue;
                        if (Math.Abs(pf.FaceNormal.DotProduct(lineDir)) < 0.9) continue;

                        double pos  = pf.Origin.DotProduct(lineDir);
                        double perp = pf.Origin.DotProduct(perpDir);
                        candidates.Add((pos, perp, pf.Reference));
                    }
                }
            }

            if (candidates.Count < 2) return 0;

            // Sort by main-axis position, deduplicate within 1mm to avoid zero-length segments
            const double tol = 1.0 / 304.8;
            candidates.Sort((a, b) => a.pos.CompareTo(b.pos));

            var deduped = new List<(double pos, double perp, Reference r)>();
            foreach (var c in candidates)
            {
                if (deduped.Count == 0 || c.pos - deduped[deduped.Count - 1].pos > tol)
                    deduped.Add(c);
            }

            if (deduped.Count < 2) return 0;

            double minPerp = deduped.Min(c => c.perp);
            double minMain = deduped[0].pos;
            double maxMain = deduped[deduped.Count - 1].pos;

            var refs = new ReferenceArray();
            foreach (var c in deduped)
                refs.Append(c.r);

            return PlaceDim(doc, view, refs, lineDir, perpDir, minMain, maxMain, minPerp - offsetFt);
        }

        private static int PlaceDim(Document doc, View view, ReferenceArray refs,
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
