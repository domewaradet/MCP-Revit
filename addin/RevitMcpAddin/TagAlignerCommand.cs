using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

// ── WPF aliases ───────────────────────────────────────────────────────────────
using WpfSolidBrush = System.Windows.Media.SolidColorBrush;
using WpfGrid       = System.Windows.Controls.Grid;
using WpfRowDef     = System.Windows.Controls.RowDefinition;
using WpfColDef     = System.Windows.Controls.ColumnDefinition;
using WpfStack      = System.Windows.Controls.StackPanel;
using WpfCanvas     = System.Windows.Controls.Canvas;
using WpfTextBlock  = System.Windows.Controls.TextBlock;
using WpfTextBox    = System.Windows.Controls.TextBox;
using WpfButton     = System.Windows.Controls.Button;
using WpfSlider     = System.Windows.Controls.Slider;
using WpfLine       = System.Windows.Shapes.Line;
using WpfEllipse    = System.Windows.Shapes.Ellipse;

namespace RevitMcpAddin
{
    // ═══════════════════════════════════════════════════════════════════════════
    //  Config
    // ═══════════════════════════════════════════════════════════════════════════

    public enum AlignMode { UpperLeft, UpperRight, LowerLeft, LowerRight }

    public class TagAlignerConfig
    {
        public AlignMode Mode              = AlignMode.UpperLeft;
        public double    AngleDeg          = 45;
        public double    LandingDistanceMm = 800;
        public double    VerticalSpacingMm = 700;
    }

    // ═══════════════════════════════════════════════════════════════════════════
    //  Session (shared state between Command and ExternalEvent handler)
    // ═══════════════════════════════════════════════════════════════════════════

    internal static class TagSession
    {
        public static List<IndependentTag> Tags       { get; set; }
        public static TagAlignerConfig     Config     { get; set; }
        public static ExternalEvent        PickEvent  { get; set; }
        public static bool                 HasPreview { get; set; }
        public static TransactionGroup     TxGroup    { get; set; }

        public static void Reset()
        {
            Tags       = null;
            Config     = null;
            HasPreview = false;
            SafeDisposeTx();
        }

        public static void SafeDisposeTx()
        {
            try
            {
                if (TxGroup != null && TxGroup.IsValidObject)
                {
                    if (TxGroup.HasStarted()) TxGroup.RollBack();
                    TxGroup.Dispose();
                }
            }
            catch { }
            TxGroup = null;
        }
    }

    // ═══════════════════════════════════════════════════════════════════════════
    //  ExternalEvent: pick loop with live preview
    // ═══════════════════════════════════════════════════════════════════════════

    internal class TagPickLoopHandler : IExternalEventHandler
    {
        public void Execute(UIApplication app)
        {
            var uiDoc = app.ActiveUIDocument;
            var doc   = uiDoc.Document;

            // Ensure work plane so PickPoint doesn't crash
            EnsureWorkPlane(uiDoc, doc);

            while (true)
            {
                XYZ clickPt;
                try
                {
                    clickPt = uiDoc.Selection.PickPoint(
                        Autodesk.Revit.UI.Selection.ObjectSnapTypes.None,
                        "Click to position leaders — click again to reposition — Esc to finish");
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException)
                {
                    break;  // Esc → exit loop
                }
                catch { break; }

                // Rollback previous preview
                TagSession.SafeDisposeTx();
                TagSession.HasPreview = false;
                TagAlignLogic.ResetElbowError();

                // Compute new positions
                var placements = TagAlignLogic.Compute(
                    TagSession.Tags, TagSession.Config, clickPt, doc);

                // Apply inside a TransactionGroup (allows one-step Undo)
                TagSession.TxGroup = new TransactionGroup(doc, "Align Tag Leaders");
                TagSession.TxGroup.Start();

                using (var tx = new Transaction(doc, "Preview"))
                {
                    tx.Start();
                    foreach (var p in placements)
                        TagAlignLogic.ApplyTag(p);
                    tx.Commit();
                }

                TagSession.HasPreview = true;
                uiDoc.RefreshActiveView();
            }

            // On Esc: keep last result (assimilate = single Undo step) or discard
            try
            {
                if (TagSession.TxGroup != null && TagSession.TxGroup.IsValidObject
                    && TagSession.TxGroup.HasStarted())
                {
                    if (TagSession.HasPreview)
                        TagSession.TxGroup.Assimilate();
                    else
                        TagSession.TxGroup.RollBack();
                }
            }
            catch { }

            TagSession.Reset();
        }

        public string GetName() => "Align Tag Leaders";

        static void EnsureWorkPlane(UIDocument uiDoc, Document doc)
        {
            var view = uiDoc.ActiveView;
            if (view.SketchPlane != null) return;
            try
            {
                using var tx = new Transaction(doc, "Set Sketch Plane");
                tx.Start();
                XYZ normal = view.ViewDirection;
                XYZ origin = view is ViewPlan vp && vp.GenLevel != null
                    ? new XYZ(0, 0, vp.GenLevel.Elevation)
                    : view.Origin;
                view.SketchPlane = SketchPlane.Create(doc,
                    Plane.CreateByNormalAndOrigin(normal, origin));
                tx.Commit();
            }
            catch { }
        }
    }

    // ═══════════════════════════════════════════════════════════════════════════
    //  Command entry point
    // ═══════════════════════════════════════════════════════════════════════════

    [Transaction(TransactionMode.Manual)]
    public class TagAlignerCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            var uiDoc = commandData.Application.ActiveUIDocument;
            var doc   = uiDoc.Document;

            // ── 1. Config dialog FIRST (Birdtools-style) ─────────────────────
            var dlg = new TagAlignerDialog();
            if (dlg.ShowDialog() != true) return Result.Cancelled;

            // ── 2. Select tags (filter = tags only, คลุมยังไงก็ไม่ติดโมเดล) ──
            List<IndependentTag> tags;

            // ถ้ามี tag pre-selected อยู่แล้วก็ใช้เลย
            var presel = uiDoc.Selection.GetElementIds()
                .Select(id => doc.GetElement(id))
                .OfType<IndependentTag>()
                .Where(t => !t.IsOrphaned && t.HasLeader)
                .ToList();

            if (presel.Count > 0)
            {
                tags = presel;
            }
            else
            {
                // ให้ user เลือก — filter เฉพาะ tag
                try
                {
                    var refs = uiDoc.Selection.PickObjects(
                        Autodesk.Revit.UI.Selection.ObjectType.Element,
                        new TagOnlyFilter(),
                        "Select tags to align — press Finish (Enter) when done");
                    tags = refs
                        .Select(r => doc.GetElement(r.ElementId))
                        .OfType<IndependentTag>()
                        .Where(t => !t.IsOrphaned && t.HasLeader)
                        .ToList();
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException)
                {
                    return Result.Cancelled;
                }
            }

            if (tags.Count == 0)
            {
                TaskDialog.Show("Align Tags", "No tags with leaders were selected.");
                return Result.Cancelled;
            }

            // ── 3. Setup session and kick off pick loop ──────────────────────
            TagSession.Reset();
            TagSession.Tags   = tags;
            TagSession.Config = dlg.Config;

            TagSession.PickEvent = ExternalEvent.Create(new TagPickLoopHandler());
            TagSession.PickEvent.Raise();

            return Result.Succeeded;
        }
    }

    // ── Selection filter: tags only ───────────────────────────────────────────
    internal class TagOnlyFilter : Autodesk.Revit.UI.Selection.ISelectionFilter
    {
        public bool AllowElement(Element e)
            => e is IndependentTag t && !t.IsOrphaned && t.HasLeader;
        public bool AllowReference(Reference r, XYZ p) => false;
    }

    // ═══════════════════════════════════════════════════════════════════════════
    //  Computed result
    // ═══════════════════════════════════════════════════════════════════════════

    public class TagPlacement
    {
        public IndependentTag Tag      { get; set; }
        public Reference      Ref      { get; set; }
        public XYZ            AnchorPt { get; set; }  // element position (for Free-end)
        public XYZ            HeadPt   { get; set; }
        public XYZ            ElbowPt  { get; set; }
    }

    // ═══════════════════════════════════════════════════════════════════════════
    //  Core logic
    // ═══════════════════════════════════════════════════════════════════════════

    public static class TagAlignLogic
    {
        static double MmToFt(double mm) => mm / 304.8;

        public static List<TagPlacement> Compute(
            List<IndependentTag> tags, TagAlignerConfig cfg, XYZ clickPt, Document doc)
        {
            bool toLeft  = cfg.Mode == AlignMode.UpperLeft || cfg.Mode == AlignMode.LowerLeft;
            bool toUpper = cfg.Mode == AlignMode.UpperLeft || cfg.Mode == AlignMode.UpperRight;

            int    ySign   = toUpper ? -1 : +1;
            double tanA    = Math.Tan(cfg.AngleDeg * Math.PI / 180.0);
            double landFt  = MmToFt(cfg.LandingDistanceMm);
            double spaceFt = MmToFt(cfg.VerticalSpacingMm);

            // Get element anchor for each tag
            var items = tags
                .Select(t => new
                {
                    Tag    = t,
                    Ref    = t.GetTaggedReferences()?.FirstOrDefault(),
                    Anchor = GetElementPt(t, doc),
                })
                .Where(x => x.Anchor != null && x.Ref != null)
                .ToList();

            // Sort: upper → descending Y (topmost first), lower → ascending Y
            var sorted = toUpper
                ? items.OrderByDescending(x => x.Anchor.Y).ToList()
                : items.OrderBy(x => x.Anchor.Y).ToList();

            var result = new List<TagPlacement>();

            for (int i = 0; i < sorted.Count; i++)
            {
                var item  = sorted[i];
                // Use the tag's own current head Z (= view cut plane elevation)
                // NOT the element anchor Z (element could be at +2410mm etc.)
                double z  = item.Tag.TagHeadPosition.Z;

                // Head Y: stack from clickPt, spacing per row
                double headY = clickPt.Y + ySign * i * spaceFt;

                // Head X: use click X, enforce minimum landing from element
                double headX = clickPt.X;
                if ( toLeft && headX > item.Anchor.X - landFt) headX = item.Anchor.X - landFt;
                if (!toLeft && headX < item.Anchor.X + landFt) headX = item.Anchor.X + landFt;

                // Elbow at same Y as head; X from diagonal angle
                double dY     = Math.Abs(headY - item.Anchor.Y);
                double diagFt = tanA > 1e-6 ? dY / tanA : dY * 10;
                double elbowX = toLeft
                    ? item.Anchor.X - diagFt
                    : item.Anchor.X + diagFt;

                // Clamp: elbow must not overshoot head
                if ( toLeft && elbowX < headX) elbowX = headX;
                if (!toLeft && elbowX > headX) elbowX = headX;

                result.Add(new TagPlacement
                {
                    Tag      = item.Tag,
                    Ref      = item.Ref,
                    AnchorPt = item.Anchor,
                    HeadPt   = new XYZ(headX,  headY, z),
                    ElbowPt  = new XYZ(elbowX, headY, z),
                });
            }

            return result;
        }

        public static void ApplyTag(TagPlacement p)
        {
            try
            {
                // ── Ensure two-segment leader exists ─────────────────────────
                // Tags with single-segment leaders (no elbow) will silently ignore
                // SetLeaderElbow. Switching to Free end forces a two-segment leader.
                bool hasElbow = false;
                try
                {
                    var e = p.Tag.GetLeaderElbow(p.Ref);
                    hasElbow = (e != null);
                }
                catch { }

                if (!hasElbow)
                {
                    // Free end → Revit creates a two-segment leader with elbow
                    try { p.Tag.LeaderEndCondition = LeaderEndCondition.Free; }
                    catch { }
                }

                // ── Set elbow then head ──────────────────────────────────────
                // Elbow first: for Free-end tags, SetLeaderElbow works after switch
                try { p.Tag.SetLeaderElbow(p.Ref, p.ElbowPt); } catch { }
                p.Tag.TagHeadPosition = p.HeadPt;
            }
            catch { }
        }

        public static void ResetElbowError() { } // kept for call-site compat

        static XYZ GetElementPt(IndependentTag tag, Document doc)
        {
            try
            {
                var refs = tag.GetTaggedReferences();
                if (refs == null || refs.Count == 0) return null;
                var elem = doc.GetElement(refs[0].ElementId);
                if (elem == null) return null;

                XYZ pt = null;
                if (elem.Location is LocationPoint lp) pt = lp.Point;
                else if (elem.Location is LocationCurve lc) pt = lc.Curve.Evaluate(0.5, true);
                else
                {
                    var bb = elem.get_BoundingBox(doc.ActiveView);
                    if (bb != null) pt = (bb.Min + bb.Max) * 0.5;
                }

                if (pt == null) return null;

                // Use element XY but tag's Z (view plane) so sorting by Y is correct
                // and diagonal distance is computed in plan-view space
                double viewZ = tag.TagHeadPosition.Z;
                return new XYZ(pt.X, pt.Y, viewZ);
            }
            catch { }
            return null;
        }
    }

    // ═══════════════════════════════════════════════════════════════════════════
    //  WPF Dialog — pure C#, Birdtools-style dark theme
    // ═══════════════════════════════════════════════════════════════════════════

    public class TagAlignerDialog : Window
    {
        public TagAlignerConfig Config { get; } = new TagAlignerConfig();

        private readonly WpfButton[] _modeBtns = new WpfButton[4];
        private AlignMode _selectedMode = AlignMode.UpperLeft;

        private WpfSlider  _sldAngle;
        private WpfTextBox _tbAngle, _tbLanding, _tbSpacing;
        private bool       _suppress;

        // ── Palette ───────────────────────────────────────────────────────────
        static WpfSolidBrush C(string hex)
        {
            var c = (System.Windows.Media.Color)
                new System.Windows.Media.ColorConverter().ConvertFrom(hex);
            return new WpfSolidBrush(c);
        }
        static readonly WpfSolidBrush BgDark    = C("#1E1E2E");
        static readonly WpfSolidBrush BgSurface = C("#313244");
        static readonly WpfSolidBrush Accent    = C("#89B4FA");
        static readonly WpfSolidBrush Dim       = C("#585B70");
        static readonly WpfSolidBrush TextFg    = C("#CDD6F4");
        static readonly WpfSolidBrush Sub       = C("#A6ADC8");
        static readonly WpfSolidBrush Pink      = C("#F38BA8");

        // ── Constructor ───────────────────────────────────────────────────────
        public TagAlignerDialog()
        {
            Title                 = "Align Tag Leaders";
            Width                 = 460;
            SizeToContent         = SizeToContent.Height;
            ResizeMode            = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background            = BgDark;
            Foreground            = TextFg;

            var root = new WpfStack { Margin = new Thickness(16) };
            Content = root;

            root.Children.Add(new WpfTextBlock
            {
                Text       = "Align Tag Leaders",
                FontSize   = 16,
                FontWeight = FontWeights.Bold,
                Foreground = Accent,
                Margin     = new Thickness(0, 0, 0, 14),
            });

            root.Children.Add(SectionLabel("Leader Direction"));
            root.Children.Add(BuildQuadrantGrid());

            root.Children.Add(SectionLabel("Diagonal Angle"));
            root.Children.Add(BuildAngleRow());

            root.Children.Add(SectionLabel("Landing (mm)   /   Vertical Spacing (mm)"));
            root.Children.Add(BuildLandingSpacingRow());

            // Hint box
            root.Children.Add(new Border
            {
                Background   = BgSurface,
                CornerRadius = new CornerRadius(4),
                Padding      = new Thickness(10, 8, 10, 8),
                Margin       = new Thickness(0, 10, 0, 12),
                Child        = new WpfTextBlock
                {
                    Text         = "Click Proceed → then click in the view to position tags.\n"
                                 + "Click again to reposition • Press Esc when satisfied.",
                    FontSize     = 11,
                    Foreground   = Sub,
                    TextWrapping = TextWrapping.Wrap,
                },
            });

            // Buttons
            var bar = new WpfStack
            {
                Orientation         = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
            };
            root.Children.Add(bar);
            bar.Children.Add(ActionBtn("Cancel",    false, (_, __) => DialogResult = false));
            bar.Children.Add(ActionBtn("Proceed →", true,  (_, __) => OnProceed()));
        }

        void OnProceed()
        {
            Config.Mode    = _selectedMode;
            Config.AngleDeg = double.TryParse(_tbAngle.Text,   out var a)
                ? Math.Max(1, Math.Min(89, a)) : 45;
            Config.LandingDistanceMm = double.TryParse(_tbLanding.Text, out var l) ? l : 800;
            Config.VerticalSpacingMm = double.TryParse(_tbSpacing.Text, out var s) ? s : 700;
            DialogResult = true;
        }

        // ── Quadrant 2×2 ─────────────────────────────────────────────────────

        UIElement BuildQuadrantGrid()
        {
            var g = new WpfGrid { Margin = new Thickness(0, 4, 0, 10) };
            g.ColumnDefinitions.Add(new WpfColDef { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new WpfColDef { Width = new GridLength(6) });
            g.ColumnDefinitions.Add(new WpfColDef { Width = new GridLength(1, GridUnitType.Star) });
            g.RowDefinitions.Add(new WpfRowDef { Height = GridLength.Auto });
            g.RowDefinitions.Add(new WpfRowDef { Height = new GridLength(6) });
            g.RowDefinitions.Add(new WpfRowDef { Height = GridLength.Auto });

            var defs = new[]
            {
                (AlignMode.UpperLeft,  "Upper-Left",  true,  true,  0, 0),
                (AlignMode.UpperRight, "Upper-Right", false, true,  2, 0),
                (AlignMode.LowerLeft,  "Lower-Left",  true,  false, 0, 2),
                (AlignMode.LowerRight, "Lower-Right", false, false, 2, 2),
            };

            for (int i = 0; i < defs.Length; i++)
            {
                var (mode, lbl, left, upper, col, row) = defs[i];
                var btn = BuildModeBtn(mode, lbl, left, upper);
                WpfGrid.SetColumn(btn, col);
                WpfGrid.SetRow(btn, row);
                g.Children.Add(btn);
                _modeBtns[i] = btn;
            }
            return g;
        }

        WpfButton BuildModeBtn(AlignMode mode, string label, bool tagsLeft, bool upper)
        {
            var canvas = new WpfCanvas
            {
                Width      = 168,
                Height     = 56,
                Background = Brushes.Transparent,
            };

            double startY = upper ? 10 : 38;
            int    yDir   = upper ? 1  : -1;

            for (int i = 0; i < 3; i++)
            {
                double dotX  = tagsLeft ? 115 : 53;
                double dotY  = startY + yDir * i * 13;
                double endX  = tagsLeft ? dotX - 25 : dotX + 25;
                double endY  = upper    ? dotY - 9   : dotY + 9;
                double txtX  = tagsLeft ? 4           : 90;

                var dot = new WpfEllipse { Width = 6, Height = 6, Fill = Pink };
                WpfCanvas.SetLeft(dot, dotX - 3);
                WpfCanvas.SetTop(dot,  dotY - 3);
                canvas.Children.Add(dot);

                canvas.Children.Add(new WpfLine
                { X1=dotX, Y1=dotY, X2=endX, Y2=endY, Stroke=Accent, StrokeThickness=1.3 });
                canvas.Children.Add(new WpfLine
                { X1=endX, Y1=endY, X2=txtX, Y2=endY, Stroke=Accent, StrokeThickness=1.3 });

                var lbl2 = new WpfTextBlock { Text=$"Tag {3-i}", FontSize=7, Foreground=TextFg };
                WpfCanvas.SetLeft(lbl2, txtX);
                WpfCanvas.SetTop(lbl2,  endY - 7);
                canvas.Children.Add(lbl2);
            }

            var sp = new WpfStack();
            sp.Children.Add(canvas);
            sp.Children.Add(new WpfTextBlock
            {
                Text                = label,
                FontSize            = 9.5,
                Foreground          = Sub,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin              = new Thickness(0, 2, 0, 0),
            });

            var btn = new WpfButton
            {
                Content         = sp,
                Background      = BgSurface,
                BorderBrush     = Dim,
                BorderThickness = new Thickness(1.5),
                Padding         = new Thickness(4),
                Cursor          = System.Windows.Input.Cursors.Hand,
                Tag             = mode,
            };
            btn.Click += (_, __) => { _selectedMode = mode; RefreshMode(); };
            return btn;
        }

        void RefreshMode()
        {
            var order = new[] { AlignMode.UpperLeft, AlignMode.UpperRight,
                                 AlignMode.LowerLeft, AlignMode.LowerRight };
            for (int i = 0; i < _modeBtns.Length; i++)
            {
                bool sel = order[i] == _selectedMode;
                _modeBtns[i].BorderBrush     = sel ? Accent : Dim;
                _modeBtns[i].BorderThickness = new Thickness(sel ? 2.5 : 1.5);
                _modeBtns[i].Background      = sel ? C("#1E3A5F") : BgSurface;
            }
        }

        // ── Angle row ─────────────────────────────────────────────────────────

        UIElement BuildAngleRow()
        {
            var outer = new WpfStack { Margin = new Thickness(0, 4, 0, 10) };

            var g = new WpfGrid();
            g.ColumnDefinitions.Add(new WpfColDef { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new WpfColDef { Width = new GridLength(8) });
            g.ColumnDefinitions.Add(new WpfColDef { Width = new GridLength(55) });
            g.ColumnDefinitions.Add(new WpfColDef { Width = new GridLength(22) });

            _sldAngle = new WpfSlider
            {
                Minimum = 1, Maximum = 89, Value = 45,
                SmallChange = 1, LargeChange = 5,
                VerticalAlignment = VerticalAlignment.Center,
            };
            _tbAngle = Input("45", 55);

            _sldAngle.ValueChanged += (_, e) =>
            {
                if (_suppress) return;
                _suppress = true;
                _tbAngle.Text = ((int)Math.Round(e.NewValue)).ToString();
                _suppress = false;
            };
            _tbAngle.TextChanged += (_, __) =>
            {
                if (_suppress || _sldAngle == null) return;
                if (double.TryParse(_tbAngle.Text, out var v) && v >= 1 && v <= 89)
                {
                    _suppress = true;
                    _sldAngle.Value = v;
                    _suppress = false;
                }
            };

            var degLbl = new WpfTextBlock
            { Text="°", Foreground=Sub, VerticalAlignment=VerticalAlignment.Center,
              Margin=new Thickness(3,0,0,0) };

            WpfGrid.SetColumn(_sldAngle, 0);
            WpfGrid.SetColumn(_tbAngle,  2);
            WpfGrid.SetColumn(degLbl,    3);
            g.Children.Add(_sldAngle);
            g.Children.Add(_tbAngle);
            g.Children.Add(degLbl);

            // Quick-angle buttons
            var presets = new WpfStack
            { Orientation=Orientation.Horizontal, Margin=new Thickness(0,5,0,0) };
            foreach (var deg in new[] { 30, 45, 60, 75 })
            {
                var d = deg;
                presets.Children.Add(SmallBtn($"{d}°", () =>
                {
                    _tbAngle.Text = d.ToString();
                    _sldAngle.Value = d;
                }));
            }

            outer.Children.Add(g);
            outer.Children.Add(presets);
            return outer;
        }

        // ── Landing + Spacing row ─────────────────────────────────────────────

        UIElement BuildLandingSpacingRow()
        {
            var g = new WpfGrid { Margin = new Thickness(0, 4, 0, 10) };
            g.ColumnDefinitions.Add(new WpfColDef { Width = new GridLength(65) });
            g.ColumnDefinitions.Add(new WpfColDef { Width = new GridLength(22) });
            g.ColumnDefinitions.Add(new WpfColDef { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new WpfColDef { Width = new GridLength(65) });
            g.ColumnDefinitions.Add(new WpfColDef { Width = new GridLength(22) });

            _tbLanding = Input("800", 65);
            _tbSpacing = Input("700", 65);

            var mm1 = new WpfTextBlock { Text="mm", Foreground=Sub,
                VerticalAlignment=VerticalAlignment.Center, Margin=new Thickness(3,0,0,0) };
            var mm2 = new WpfTextBlock { Text="mm", Foreground=Sub,
                VerticalAlignment=VerticalAlignment.Center, Margin=new Thickness(3,0,0,0) };

            WpfGrid.SetColumn(_tbLanding, 0);
            WpfGrid.SetColumn(mm1,        1);
            WpfGrid.SetColumn(_tbSpacing, 3);
            WpfGrid.SetColumn(mm2,        4);
            g.Children.Add(_tbLanding);
            g.Children.Add(mm1);
            g.Children.Add(_tbSpacing);
            g.Children.Add(mm2);
            return g;
        }

        // ── Helpers ───────────────────────────────────────────────────────────

        static WpfTextBlock SectionLabel(string text) => new WpfTextBlock
        {
            Text       = text,
            FontSize   = 10.5,
            Foreground = Sub,
            Margin     = new Thickness(0, 0, 0, 2),
        };

        static WpfTextBox Input(string val, double width) => new WpfTextBox
        {
            Text             = val,
            Width            = width,
            Height           = 26,
            Background       = BgSurface,
            Foreground       = TextFg,
            BorderBrush      = Dim,
            BorderThickness  = new Thickness(1),
            Padding          = new Thickness(4, 2, 4, 2),
            TextAlignment    = TextAlignment.Right,
            VerticalContentAlignment = VerticalAlignment.Center,
        };

        WpfButton SmallBtn(string text, Action onClick)
        {
            var b = new WpfButton
            {
                Content         = text,
                Height          = 22,
                Padding         = new Thickness(10, 0, 10, 0),
                Margin          = new Thickness(0, 0, 4, 0),
                FontSize        = 10,
                Background      = BgSurface,
                Foreground      = Sub,
                BorderBrush     = Dim,
                BorderThickness = new Thickness(1),
                Cursor          = System.Windows.Input.Cursors.Hand,
            };
            b.Click += (_, __) => onClick();
            return b;
        }

        static WpfButton ActionBtn(string text, bool primary, RoutedEventHandler h)
        {
            var b = new WpfButton
            {
                Content         = text,
                Height          = 30,
                Padding         = new Thickness(20, 0, 20, 0),
                Margin          = new Thickness(8, 0, 0, 0),
                FontSize        = 12,
                FontWeight      = primary ? FontWeights.SemiBold : FontWeights.Normal,
                Background      = primary ? Accent : BgSurface,
                Foreground      = primary ? C("#1E1E2E") : Sub,
                BorderThickness = new Thickness(0),
                IsDefault       = primary,
                IsCancel        = !primary,
                Cursor          = System.Windows.Input.Cursors.Hand,
            };
            b.Click += h;
            return b;
        }
    }
}
