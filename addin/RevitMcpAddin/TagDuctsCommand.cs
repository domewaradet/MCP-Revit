using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.UI;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using WpfColor   = System.Windows.Media.Color;
using WpfBrush   = System.Windows.Media.SolidColorBrush;
using WpfBrushes = System.Windows.Media.Brushes;
using WpfComboBox = System.Windows.Controls.ComboBox;

namespace RevitMcpAddin
{
    /// <summary>
    /// Smart duct tagger — places ONE tag per straight run.
    /// A run = connected ducts with same direction + system + size.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public class TagDuctsCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            var uiDoc = commandData.Application.ActiveUIDocument;
            var doc   = uiDoc.Document;
            var view  = doc.ActiveView;

            if (view.ViewType != ViewType.FloorPlan   &&
                view.ViewType != ViewType.CeilingPlan &&
                view.ViewType != ViewType.Section      &&
                view.ViewType != ViewType.Elevation)
            {
                TaskDialog.Show("Tag Ducts", "Please open a floor plan or section view.");
                return Result.Cancelled;
            }

            // Collect ducts visible in view
            var allDucts = new FilteredElementCollector(doc, view.Id)
                .OfCategory(BuiltInCategory.OST_DuctCurves)
                .WhereElementIsNotElementType()
                .Cast<Duct>()
                .ToList();

            if (allDucts.Count == 0)
            {
                TaskDialog.Show("Tag Ducts", "No ducts found in this view.");
                return Result.Cancelled;
            }

            // Find already-tagged duct IDs → skip them
            var taggedIds = CollectTaggedElementIds(doc, view);

            var untagged = allDucts
                .Where(d => !taggedIds.Contains(d.Id.IntegerValue) && !IsVerticalDuct(d))
                .ToList();

            int verticalSkipped = allDucts.Count(IsVerticalDuct);

            // Duct tag families
            var tagFamilies = new FilteredElementCollector(doc)
                .OfClass(typeof(FamilySymbol))
                .Cast<FamilySymbol>()
                .Where(fs => fs.Category?.Id.IntegerValue == (int)BuiltInCategory.OST_DuctTags)
                .OrderBy(fs => fs.Family.Name).ThenBy(fs => fs.Name)
                .Select(fs => new TagFamilyItem
                {
                    Name = $"{fs.Family.Name} : {fs.Name}",
                    Id   = fs.Id.IntegerValue
                })
                .ToList();

            // Show dialog
            var dlg = new TagDuctsDialog(allDucts.Count, untagged.Count, tagFamilies, verticalSkipped);
            if (dlg.ShowDialog() != true) return Result.Cancelled;
            var dlgResult = dlg.GetResult();

            // Group untagged ducts into runs
            var runs = GroupIntoRuns(untagged, doc);

            // Place one tag per run
            int placed = 0;
            using (var tx = new Transaction(doc, "Tag Duct Runs"))
            {
                tx.Start();

                ElementId tagTypeId = dlgResult.TagFamilyId > 0
                    ? new ElementId(dlgResult.TagFamilyId)
                    : ElementId.InvalidElementId;

                foreach (var run in runs)
                {
                    var repDuct = run.OrderByDescending(DuctLength).First();
                    var tagPt   = GetMidpoint(repDuct);
                    if (tagPt == null) continue;

                    try
                    {
                        var tag = IndependentTag.Create(
                            doc, view.Id,
                            new Reference(repDuct),
                            dlgResult.HasLeader,
                            TagMode.TM_ADDBY_CATEGORY,
                            TagOrientation.Horizontal,
                            tagPt);

                        if (tagTypeId != ElementId.InvalidElementId)
                            try { tag.ChangeTypeId(tagTypeId); } catch { }

                        placed++;
                    }
                    catch { /* duct not taggable in this view */ }
                }

                tx.Commit();
            }

            int alreadyTagged = allDucts.Count - untagged.Count - verticalSkipped;
            TaskDialog.Show("Tag Ducts",
                $"Placed {placed} tag(s) across {runs.Count} run(s).\n" +
                $"Skipped {alreadyTagged} already-tagged duct(s).\n" +
                $"Skipped {verticalSkipped} vertical duct(s) / riser(s).");

            return Result.Succeeded;
        }

        // ── Run grouping ──────────────────────────────────────────────────────

        private static List<List<Duct>> GroupIntoRuns(List<Duct> ducts, Document doc)
        {
            var visited  = new HashSet<int>();
            var runs     = new List<List<Duct>>();
            var ductById = ducts.ToDictionary(d => d.Id.IntegerValue);

            foreach (var start in ducts)
            {
                if (visited.Contains(start.Id.IntegerValue)) continue;

                var run      = new List<Duct>();
                var queue    = new Queue<Duct>();
                var startDir = DuctDirection(start);
                var startSys = DuctSystem(start);
                var startSz  = DuctSizeKey(start);

                queue.Enqueue(start);

                while (queue.Count > 0)
                {
                    var duct = queue.Dequeue();
                    if (visited.Contains(duct.Id.IntegerValue)) continue;
                    visited.Add(duct.Id.IntegerValue);
                    run.Add(duct);

                    foreach (var neighbor in ConnectedDucts(duct, doc))
                    {
                        if (visited.Contains(neighbor.Id.IntegerValue)) continue;
                        if (!ductById.ContainsKey(neighbor.Id.IntegerValue)) continue;

                        // Same run if: parallel direction + same system + same size
                        if (IsParallel(startDir, DuctDirection(neighbor)) &&
                            string.Equals(startSys, DuctSystem(neighbor), StringComparison.OrdinalIgnoreCase) &&
                            string.Equals(startSz,  DuctSizeKey(neighbor), StringComparison.OrdinalIgnoreCase))
                        {
                            queue.Enqueue(neighbor);
                        }
                    }
                }

                if (run.Count > 0) runs.Add(run);
            }

            return runs;
        }

        private static IEnumerable<Duct> ConnectedDucts(Duct duct, Document doc)
        {
            var result = new List<Duct>();
            try
            {
                foreach (Connector conn in duct.ConnectorManager.Connectors)
                {
                    if (!conn.IsConnected) continue;
                    foreach (Connector refConn in conn.AllRefs)
                    {
                        var owner = refConn.Owner;
                        if (owner is Duct d && d.Id != duct.Id)
                        {
                            result.Add(d);
                        }
                        else if (owner is FamilyInstance fitting)
                        {
                            try
                            {
                                var cm = fitting.MEPModel?.ConnectorManager;
                                if (cm == null) continue;
                                foreach (Connector fc in cm.Connectors)
                                {
                                    if (!fc.IsConnected) continue;
                                    foreach (Connector frc in fc.AllRefs)
                                    {
                                        if (frc.Owner is Duct td && td.Id != duct.Id)
                                            result.Add(td);
                                    }
                                }
                            }
                            catch { }
                        }
                    }
                }
            }
            catch { }
            return result;
        }

        // ── Geometry / property helpers ───────────────────────────────────────

        private static XYZ DuctDirection(Duct d) =>
            ((d.Location as LocationCurve)?.Curve as Line)?.Direction.Normalize() ?? XYZ.BasisX;

        /// <summary>Returns true for vertical ducts (risers) — skip tagging in plan view.</summary>
        private static bool IsVerticalDuct(Duct d)
        {
            var dir = DuctDirection(d);
            return Math.Abs(dir.Z) > 0.7;
        }

        private static bool IsParallel(XYZ a, XYZ b) =>
            Math.Abs(a.DotProduct(b)) > 0.999;

        private static string DuctSystem(Duct d) =>
            d.get_Parameter(BuiltInParameter.RBS_DUCT_PIPE_SYSTEM_ABBREVIATION_PARAM)?.AsString() ?? "";

        /// <summary>Returns "WxH" for rectangular, "Dø" for round.</summary>
        private static string DuctSizeKey(Duct d)
        {
            double w = d.get_Parameter(BuiltInParameter.RBS_CURVE_WIDTH_PARAM)?.AsDouble()  ?? 0;
            double h = d.get_Parameter(BuiltInParameter.RBS_CURVE_HEIGHT_PARAM)?.AsDouble() ?? 0;
            double dia = d.get_Parameter(BuiltInParameter.RBS_CURVE_DIAMETER_PARAM)?.AsDouble() ?? 0;
            return dia > 0
                ? $"ø{Math.Round(dia, 4)}"
                : $"{Math.Round(w, 4)}x{Math.Round(h, 4)}";
        }

        private static double DuctLength(Duct d) =>
            (d.Location as LocationCurve)?.Curve?.Length ?? 0;

        private static XYZ GetMidpoint(Duct d) =>
            (d.Location as LocationCurve)?.Curve?.Evaluate(0.5, true);

        // ── Tagged-element lookup ─────────────────────────────────────────────

        private static HashSet<int> CollectTaggedElementIds(Document doc, View view)
        {
            var ids = new HashSet<int>();
            try
            {
                foreach (IndependentTag tag in new FilteredElementCollector(doc, view.Id)
                    .OfClass(typeof(IndependentTag)).Cast<IndependentTag>())
                {
                    try { foreach (var eid in tag.GetTaggedLocalElementIds()) ids.Add(eid.IntegerValue); }
                    catch { }
                }
            }
            catch { }
            return ids;
        }
    }

    // ── Dialog ────────────────────────────────────────────────────────────────

    public class TagDuctsResult
    {
        public int  TagFamilyId { get; set; } = -1;
        public bool HasLeader   { get; set; } = false;
    }

    public class TagDuctsDialog : Window
    {
        private readonly WpfComboBox _familyCombo;
        private readonly CheckBox _leaderBox;
        private TagDuctsResult _result;

        private static readonly WpfBrush ColBg     = new(WpfColor.FromRgb(245, 246, 248));
        private static readonly WpfBrush ColAccent = new(WpfColor.FromRgb(0, 120, 215));

        public TagDuctsDialog(int total, int untagged, List<TagFamilyItem> tagFamilies, int verticalSkipped = 0)
        {
            Title                 = "Tag Duct Runs";
            Width                 = 420;
            SizeToContent         = SizeToContent.Height;
            ResizeMode            = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background            = ColBg;

            var root = new StackPanel { Margin = new Thickness(16) };

            root.Children.Add(new TextBlock
            {
                Text       = $"Found {total} duct(s)  —  {untagged} to tag  —  {verticalSkipped} vertical (skipped)",
                FontSize   = 13,
                FontWeight = FontWeights.SemiBold,
                Margin     = new Thickness(0, 0, 0, 4)
            });
            root.Children.Add(new TextBlock
            {
                Text         = "Places ONE tag per straight run (same direction + system + size). Already-tagged ducts are skipped.",
                FontSize     = 11,
                Foreground   = new WpfBrush(WpfColor.FromRgb(90, 90, 90)),
                TextWrapping = TextWrapping.Wrap,
                Margin       = new Thickness(0, 0, 0, 14)
            });

            root.Children.Add(new Separator { Margin = new Thickness(0, 0, 0, 12) });

            root.Children.Add(new TextBlock
            {
                Text   = "Duct tag family:",
                FontSize = 12,
                Margin = new Thickness(0, 0, 0, 4)
            });

            _familyCombo = new WpfComboBox
            {
                FontSize = 12,
                Height   = 26,
                Margin   = new Thickness(0, 0, 0, 10)
            };
            _familyCombo.Items.Add(new TagFamilyItem { Name = "(auto — first available)", Id = -1 });
            foreach (var tf in tagFamilies) _familyCombo.Items.Add(tf);
            _familyCombo.SelectedIndex = tagFamilies.Count > 0 ? 1 : 0;
            root.Children.Add(_familyCombo);

            _leaderBox = new CheckBox
            {
                Content   = "Show leader line",
                IsChecked = false,
                FontSize  = 12,
                Margin    = new Thickness(0, 0, 0, 16)
            };
            root.Children.Add(_leaderBox);

            var btnRow = new StackPanel
            {
                Orientation         = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right
            };

            var btnOk = new Button
            {
                Content         = "Place Tags",
                Width           = 100,
                Height          = 28,
                FontSize        = 12,
                Background      = ColAccent,
                Foreground      = WpfBrushes.White,
                BorderThickness = new Thickness(0),
                Margin          = new Thickness(0, 0, 8, 0)
            };
            btnOk.Click += (_, __) =>
            {
                _result = new TagDuctsResult
                {
                    TagFamilyId = (_familyCombo.SelectedItem as TagFamilyItem)?.Id ?? -1,
                    HasLeader   = _leaderBox.IsChecked == true
                };
                DialogResult = true;
            };

            var btnCancel = new Button { Content = "Cancel", Width = 70, Height = 28, FontSize = 12 };
            btnCancel.Click += (_, __) => DialogResult = false;

            btnRow.Children.Add(btnOk);
            btnRow.Children.Add(btnCancel);
            root.Children.Add(btnRow);

            Content = root;
        }

        public TagDuctsResult GetResult() => _result ?? new TagDuctsResult();
    }
}
