using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using System;
using System.Collections.Generic;
using System.Linq;

namespace RevitMcpAddin
{
    /// <summary>
    /// Re-host orphaned tags in the active view. For each tag whose host is
    /// gone, finds the nearest element of the matching category and (after the
    /// user confirms) recreates the tag on it — keeping head position, leader
    /// and orientation. Tags that still have a valid host are never touched.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public class RehostTagsCommand : IExternalCommand
    {
        private const double MaxRadiusMm = 5000.0;   // skip if nothing closer than this
        private static double MmToFt(double mm) => mm / 304.8;

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            var uidoc = commandData.Application.ActiveUIDocument;
            var doc   = uidoc.Document;
            var view  = doc.ActiveView;

            var orphans = new FilteredElementCollector(doc, view.Id)
                .OfClass(typeof(IndependentTag))
                .Cast<IndependentTag>()
                .Where(t => t.IsOrphaned)
                .ToList();

            if (orphans.Count == 0)
            {
                TaskDialog.Show("Re-host Tags", "No orphaned tags in this view. Nothing to do.");
                return Result.Succeeded;
            }

            double maxRadiusFt = MmToFt(MaxRadiusMm);
            int rehosted = 0, skipped = 0, noCandidate = 0;

            foreach (var tag in orphans)
            {
                XYZ head;
                try { head = tag.TagHeadPosition; } catch { continue; }

                // Which host category does this tag belong to?
                var hostBic = HostCategoryForTag(doc, tag);
                IEnumerable<Element> candidates = hostBic.HasValue
                    ? new FilteredElementCollector(doc, view.Id)
                        .OfCategory(hostBic.Value).WhereElementIsNotElementType()
                    : new FilteredElementCollector(doc, view.Id)
                        .WhereElementIsNotElementType()
                        .Where(e => e.Category != null &&
                                    e.Category.CategoryType == CategoryType.Model);

                Element best = null;
                double bestDist = double.MaxValue;
                foreach (var e in candidates)
                {
                    var p = CenterOf(e, view);
                    if (p == null) continue;
                    double d = p.DistanceTo(head);
                    if (d < bestDist) { bestDist = d; best = e; }
                }

                if (best == null || bestDist > maxRadiusFt)
                {
                    noCandidate++;
                    continue;
                }

                // Show the user both the orphan tag and the proposed host.
                uidoc.Selection.SetElementIds(new List<ElementId> { tag.Id, best.Id });
                try { uidoc.ShowElements(new List<ElementId> { tag.Id, best.Id }); } catch { }

                string hostName = $"{best.Category?.Name}: {best.Name} (id {best.Id.Value})";
                var dlg = new TaskDialog("Re-host Tag")
                {
                    MainInstruction = "Re-host this tag to the highlighted element?",
                    MainContent     = $"Proposed host → {hostName}\n" +
                                      $"Distance ≈ {bestDist * 304.8:0} mm from the tag.",
                    CommonButtons   = TaskDialogCommonButtons.None,
                    AllowCancellation = true,
                };
                dlg.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Confirm — re-host to this element");
                dlg.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, "Skip — leave this tag orphaned");
                dlg.AddCommandLink(TaskDialogCommandLinkId.CommandLink3, "Stop — finish here");
                var res = dlg.Show();

                if (res == TaskDialogResult.CommandLink3 || res == TaskDialogResult.Cancel)
                    break;
                if (res != TaskDialogResult.CommandLink1) { skipped++; continue; }

                try
                {
                    using var tx = new Transaction(doc, "Re-host Tag");
                    tx.Start();
                    IndependentTag.Create(doc, tag.GetTypeId(), view.Id,
                        new Reference(best), tag.HasLeader, tag.TagOrientation, head);
                    doc.Delete(tag.Id);
                    tx.Commit();
                    rehosted++;
                }
                catch (Exception ex)
                {
                    skipped++;
                    TaskDialog.Show("Re-host Tags", $"Could not re-host this tag:\n{ex.Message}");
                }
            }

            uidoc.Selection.SetElementIds(new List<ElementId>());
            TaskDialog.Show("Re-host Tags",
                $"Re-hosted: {rehosted}\nSkipped: {skipped}\nNo host found nearby: {noCandidate}\n" +
                $"(searched within {MaxRadiusMm:0} mm of each tag)");
            return Result.Succeeded;
        }

        /// <summary>
        /// Map a tag's own category (e.g. "Window Tags") to its host model
        /// category (e.g. "Windows") by name. Returns null for multi-category
        /// tags or when no match is found → caller falls back to all model elems.
        /// </summary>
        private static BuiltInCategory? HostCategoryForTag(Document doc, IndependentTag tag)
        {
            var tagCat = tag.Category;
            if (tagCat == null) return null;

            string name = tagCat.Name;
            const string suffix = " Tags";
            if (!name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) return null;
            string hostName = name.Substring(0, name.Length - suffix.Length);

            foreach (Category c in doc.Settings.Categories)
            {
                if (c.CategoryType == CategoryType.Model &&
                    c.Name.Equals(hostName, StringComparison.OrdinalIgnoreCase))
                {
                    try { return (BuiltInCategory)c.Id.Value; } catch { return null; }
                }
            }
            return null;
        }

        private static XYZ CenterOf(Element e, View view)
        {
            if (e.Location is LocationPoint lp) return lp.Point;
            if (e.Location is LocationCurve lc) return lc.Curve?.Evaluate(0.5, true);
            var bb = e.get_BoundingBox(view) ?? e.get_BoundingBox(null);
            return bb != null ? (bb.Min + bb.Max) / 2 : null;
        }
    }
}
