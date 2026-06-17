using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using WpfColor  = System.Windows.Media.Color;
using WpfBrush  = System.Windows.Media.SolidColorBrush;
using WpfBrushes = System.Windows.Media.Brushes;

namespace RevitMcpAddin
{
    /// <summary>
    /// Smart pipe tagger — places ONE tag per straight run.
    /// A run = connected pipes with same direction + system + diameter.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public class TagPipesCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            var uiDoc = commandData.Application.ActiveUIDocument;
            var doc   = uiDoc.Document;
            var view  = doc.ActiveView;

            if (view.ViewType != ViewType.FloorPlan    &&
                view.ViewType != ViewType.CeilingPlan  &&
                view.ViewType != ViewType.Section       &&
                view.ViewType != ViewType.Elevation)
            {
                TaskDialog.Show("Tag Pipes", "Please open a floor plan or section view.");
                return Result.Cancelled;
            }

            // Collect pipes visible in view
            var allPipes = new FilteredElementCollector(doc, view.Id)
                .OfCategory(BuiltInCategory.OST_PipeCurves)
                .WhereElementIsNotElementType()
                .Cast<Pipe>()
                .ToList();

            if (allPipes.Count == 0)
            {
                TaskDialog.Show("Tag Pipes", "No pipes found in this view.");
                return Result.Cancelled;
            }

            // Find already-tagged pipe IDs → skip them
            var taggedIds = CollectTaggedElementIds(doc, view);

            var untagged = allPipes
                .Where(p => !taggedIds.Contains(p.Id.IntegerValue) && !IsVerticalPipe(p))
                .ToList();

            int verticalSkipped = allPipes.Count(IsVerticalPipe);

            // Pipe tag families
            var tagFamilies = new FilteredElementCollector(doc)
                .OfClass(typeof(FamilySymbol))
                .Cast<FamilySymbol>()
                .Where(fs => fs.Category?.Id.IntegerValue == (int)BuiltInCategory.OST_PipeTags)
                .OrderBy(fs => fs.Family.Name).ThenBy(fs => fs.Name)
                .Select(fs => new TagFamilyItem
                {
                    Name = $"{fs.Family.Name} : {fs.Name}",
                    Id   = fs.Id.IntegerValue
                })
                .ToList();

            // Show dialog
            var dlg = new TagPipesDialog(allPipes.Count, untagged.Count, tagFamilies, verticalSkipped);
            if (dlg.ShowDialog() != true) return Result.Cancelled;
            var dlgResult = dlg.GetResult();

            // Group untagged pipes into runs
            var runs = GroupIntoRuns(untagged, doc);

            // Place one tag per run
            int placed = 0;
            using (var tx = new Transaction(doc, "Tag Pipe Runs"))
            {
                tx.Start();

                ElementId tagTypeId = dlgResult.TagFamilyId > 0
                    ? new ElementId(dlgResult.TagFamilyId)
                    : ElementId.InvalidElementId;

                foreach (var run in runs)
                {
                    var repPipe = run.OrderByDescending(PipeLength).First();
                    var tagPt   = GetMidpoint(repPipe);
                    if (tagPt == null) continue;

                    try
                    {
                        var tag = IndependentTag.Create(
                            doc, view.Id,
                            new Reference(repPipe),
                            dlgResult.HasLeader,
                            TagMode.TM_ADDBY_CATEGORY,
                            TagOrientation.Horizontal,
                            tagPt);

                        if (tagTypeId != ElementId.InvalidElementId)
                            try { tag.ChangeTypeId(tagTypeId); } catch { }

                        placed++;
                    }
                    catch { /* pipe not taggable in this view */ }
                }

                tx.Commit();
            }

            int alreadyTagged = allPipes.Count - untagged.Count - verticalSkipped;
            TaskDialog.Show("Tag Pipes",
                $"Placed {placed} tag(s) across {runs.Count} run(s).\n" +
                $"Skipped {alreadyTagged} already-tagged pipe(s).\n" +
                $"Skipped {verticalSkipped} vertical pipe(s) / riser(s).");

            return Result.Succeeded;
        }

        // ── Run grouping ──────────────────────────────────────────────────────

        private static List<List<Pipe>> GroupIntoRuns(List<Pipe> pipes, Document doc)
        {
            var visited  = new HashSet<int>();
            var runs     = new List<List<Pipe>>();
            var pipeById = pipes.ToDictionary(p => p.Id.IntegerValue);

            foreach (var start in pipes)
            {
                if (visited.Contains(start.Id.IntegerValue)) continue;

                var run      = new List<Pipe>();
                var queue    = new Queue<Pipe>();
                var startDir = PipeDirection(start);
                var startSys = PipeSystem(start);
                var startDia = PipeDiameter(start);

                queue.Enqueue(start);

                while (queue.Count > 0)
                {
                    var pipe = queue.Dequeue();
                    if (visited.Contains(pipe.Id.IntegerValue)) continue;
                    visited.Add(pipe.Id.IntegerValue);
                    run.Add(pipe);

                    foreach (var neighbor in ConnectedPipes(pipe, doc))
                    {
                        if (visited.Contains(neighbor.Id.IntegerValue)) continue;
                        if (!pipeById.ContainsKey(neighbor.Id.IntegerValue)) continue;

                        // Same run if: parallel direction, same system, same diameter
                        if (IsParallel(startDir, PipeDirection(neighbor)) &&
                            string.Equals(startSys, PipeSystem(neighbor), StringComparison.OrdinalIgnoreCase) &&
                            Math.Abs(startDia - PipeDiameter(neighbor)) < 0.001)
                        {
                            queue.Enqueue(neighbor);
                        }
                    }
                }

                if (run.Count > 0) runs.Add(run);
            }

            return runs;
        }

        /// <summary>
        /// Returns pipes directly connected or connected through a fitting.
        /// </summary>
        private static IEnumerable<Pipe> ConnectedPipes(Pipe pipe, Document doc)
        {
            var result = new List<Pipe>();
            try
            {
                foreach (Connector conn in pipe.ConnectorManager.Connectors)
                {
                    if (!conn.IsConnected) continue;
                    foreach (Connector refConn in conn.AllRefs)
                    {
                        var owner = refConn.Owner;

                        if (owner is Pipe p && p.Id != pipe.Id)
                        {
                            result.Add(p);
                        }
                        else if (owner is FamilyInstance fitting)
                        {
                            // Walk through fitting to pipes on the other side
                            try
                            {
                                var cm = fitting.MEPModel?.ConnectorManager;
                                if (cm == null) continue;
                                foreach (Connector fc in cm.Connectors)
                                {
                                    if (!fc.IsConnected) continue;
                                    foreach (Connector frc in fc.AllRefs)
                                    {
                                        if (frc.Owner is Pipe tp && tp.Id != pipe.Id)
                                            result.Add(tp);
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

        // ── Geometry helpers ──────────────────────────────────────────────────

        private static XYZ PipeDirection(Pipe p)
        {
            return ((p.Location as LocationCurve)?.Curve as Line)?.Direction.Normalize() ?? XYZ.BasisX;
        }

        /// <summary>
        /// Returns true for vertical pipes (risers).
        /// Detected by: Z-direction dominant OR slope parameter = "Not Computed".
        /// </summary>
        private static bool IsVerticalPipe(Pipe p)
        {
            // Primary check: pipe runs mostly in Z direction
            var dir = PipeDirection(p);
            if (Math.Abs(dir.Z) > 0.7) return true;

            // Secondary check: Slope parameter shows "Not Computed" (Revit sets this for risers)
            try
            {
                var slopeParam = p.LookupParameter("Slope");
                if (slopeParam != null && slopeParam.StorageType == StorageType.String)
                {
                    var val = slopeParam.AsString() ?? "";
                    if (val.IndexOf("Not", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        val.IndexOf("Compute", StringComparison.OrdinalIgnoreCase) >= 0)
                        return true;
                }
            }
            catch { }

            return false;
        }

        private static bool IsParallel(XYZ a, XYZ b) =>
            Math.Abs(a.DotProduct(b)) > 0.999;

        private static string PipeSystem(Pipe p) =>
            p.get_Parameter(BuiltInParameter.RBS_DUCT_PIPE_SYSTEM_ABBREVIATION_PARAM)?.AsString() ?? "";

        private static double PipeDiameter(Pipe p) =>
            p.get_Parameter(BuiltInParameter.RBS_PIPE_OUTER_DIAMETER)?.AsDouble() ?? 0;

        private static double PipeLength(Pipe p) =>
            (p.Location as LocationCurve)?.Curve?.Length ?? 0;

        private static XYZ GetMidpoint(Pipe p) =>
            (p.Location as LocationCurve)?.Curve?.Evaluate(0.5, true);

        // ── Tagged-element lookup ─────────────────────────────────────────────

        private static HashSet<int> CollectTaggedElementIds(Document doc, View view)
        {
            var ids = new HashSet<int>();
            try
            {
                var tags = new FilteredElementCollector(doc, view.Id)
                    .OfClass(typeof(IndependentTag))
                    .Cast<IndependentTag>();

                foreach (var tag in tags)
                {
                    try
                    {
                        foreach (var eid in tag.GetTaggedLocalElementIds())
                            ids.Add(eid.IntegerValue);
                    }
                    catch { /* older API — skip, tag will be placed again if needed */ }
                }
            }
            catch { }
            return ids;
        }
    }

    // ── Dialog ────────────────────────────────────────────────────────────────

    public class TagPipesResult
    {
        public int  TagFamilyId { get; set; } = -1;
        public bool HasLeader   { get; set; } = false;
    }

    public class TagPipesDialog : Window
    {
        private readonly System.Windows.Controls.ComboBox _familyCombo;
        private readonly CheckBox _leaderBox;
        private TagPipesResult _result;

        private static readonly WpfBrush ColBg     = new(WpfColor.FromRgb(245, 246, 248));
        private static readonly WpfBrush ColAccent = new(WpfColor.FromRgb(0, 120, 215));

        public TagPipesDialog(int total, int untagged, List<TagFamilyItem> tagFamilies, int verticalSkipped = 0)
        {
            Title                 = "Tag Pipe Runs";
            Width                 = 420;
            SizeToContent         = SizeToContent.Height;
            ResizeMode            = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background            = ColBg;

            var root = new StackPanel { Margin = new Thickness(16) };

            root.Children.Add(new TextBlock
            {
                Text       = $"Found {total} pipe(s)  —  {untagged} to tag  —  {verticalSkipped} vertical (skipped)",
                FontSize   = 13,
                FontWeight = FontWeights.SemiBold,
                Margin     = new Thickness(0, 0, 0, 4)
            });
            root.Children.Add(new TextBlock
            {
                Text        = "Places ONE tag per straight run (same direction + system + size). Already-tagged pipes are skipped.",
                FontSize    = 11,
                Foreground  = new WpfBrush(WpfColor.FromRgb(90, 90, 90)),
                TextWrapping = TextWrapping.Wrap,
                Margin      = new Thickness(0, 0, 0, 14)
            });

            root.Children.Add(new Separator { Margin = new Thickness(0, 0, 0, 12) });

            // Tag family picker
            root.Children.Add(new TextBlock
            {
                Text     = "Pipe tag family:",
                FontSize = 12,
                Margin   = new Thickness(0, 0, 0, 4)
            });

            _familyCombo = new System.Windows.Controls.ComboBox
            {
                FontSize = 12,
                Height   = 26,
                Margin   = new Thickness(0, 0, 0, 10)
            };
            _familyCombo.Items.Add(new TagFamilyItem { Name = "(auto — first available)", Id = -1 });
            foreach (var tf in tagFamilies) _familyCombo.Items.Add(tf);
            _familyCombo.SelectedIndex = tagFamilies.Count > 0 ? 1 : 0;
            root.Children.Add(_familyCombo);

            // Leader checkbox
            _leaderBox = new CheckBox
            {
                Content  = "Show leader line",
                IsChecked = false,
                FontSize = 12,
                Margin   = new Thickness(0, 0, 0, 16)
            };
            root.Children.Add(_leaderBox);

            // Buttons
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
                _result = new TagPipesResult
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

        public TagPipesResult GetResult() => _result ?? new TagPipesResult();
    }
}
