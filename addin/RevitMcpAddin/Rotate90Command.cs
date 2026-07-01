using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using WpfGrid = System.Windows.Controls.Grid;

namespace RevitMcpAddin
{
    // ═══════════════════════════════════════════════════════════════════════════
    //  Rotation types
    // ═══════════════════════════════════════════════════════════════════════════

    public enum RotateOp
    {
        CW_Z,    // 90° clockwise in plan (around Z)
        CCW_Z,   // 90° counter-clockwise in plan
        CW_45,   // 45° clockwise
        CCW_45,  // 45° counter-clockwise
        TiltUp,  // 90° tilt out-of-plane (upward)
        TiltDn,  // 90° tilt out-of-plane (downward)
        CW_180,  // 180° flip in plan
    }

    // ═══════════════════════════════════════════════════════════════════════════
    //  ExternalEvent handler
    // ═══════════════════════════════════════════════════════════════════════════

    internal class RotateHandler : IExternalEventHandler
    {
        public RotateOp Op { get; set; } = RotateOp.CW_Z;

        public void Execute(UIApplication app)
        {
            var uiDoc = app.ActiveUIDocument;
            if (uiDoc == null) return;
            var doc  = uiDoc.Document;
            var ids  = uiDoc.Selection.GetElementIds().ToList();

            if (ids.Count == 0)
            {
                // Silently return — user will see nothing happened
                return;
            }

            int rotated = 0;
            using var tx = new Transaction(doc, $"Rotate {Op}");
            tx.Start();

            foreach (var id in ids)
            {
                var elem = doc.GetElement(id);
                if (elem == null || elem is ElementType || elem is View) continue;

                try
                {
                    var center = GetMidpoint(elem);
                    if (center == null) continue;

                    Line axis;
                    double angle;

                    switch (Op)
                    {
                        case RotateOp.CW_Z:
                            axis  = Line.CreateBound(center, center + XYZ.BasisZ);
                            angle = -Math.PI / 2;
                            break;
                        case RotateOp.CCW_Z:
                            axis  = Line.CreateBound(center, center + XYZ.BasisZ);
                            angle = +Math.PI / 2;
                            break;
                        case RotateOp.CW_45:
                            axis  = Line.CreateBound(center, center + XYZ.BasisZ);
                            angle = -Math.PI / 4;
                            break;
                        case RotateOp.CCW_45:
                            axis  = Line.CreateBound(center, center + XYZ.BasisZ);
                            angle = +Math.PI / 4;
                            break;
                        case RotateOp.CW_180:
                            axis  = Line.CreateBound(center, center + XYZ.BasisZ);
                            angle = Math.PI;
                            break;
                        case RotateOp.TiltUp:
                        {
                            var axisDir = GetTiltAxis(elem);
                            axis  = Line.CreateBound(center, center + axisDir);
                            angle = +Math.PI / 2;
                            break;
                        }
                        default: // TiltDn
                        {
                            var axisDir = GetTiltAxis(elem);
                            axis  = Line.CreateBound(center, center + axisDir);
                            angle = -Math.PI / 2;
                            break;
                        }
                    }

                    ElementTransformUtils.RotateElement(doc, id, axis, angle);
                    rotated++;
                }
                catch { /* skip unmovable elements */ }
            }

            tx.Commit();

            if (rotated == 0 && ids.Count > 0)
                TaskDialog.Show("Rotate", "No elements could be rotated.\nCheck selection.");
        }

        public string GetName() => "Rotate Elements";

        static XYZ GetTiltAxis(Element elem)
        {
            var dir = GetDirection(elem);
            if (dir != null && dir.GetLength() > 0.01)
            {
                var ax = XYZ.BasisZ.CrossProduct(dir).Normalize();
                if (ax.GetLength() > 0.01) return ax;
            }
            return XYZ.BasisX;
        }

        static XYZ GetDirection(Element elem)
        {
            if (elem.Location is LocationCurve lc && lc.Curve is Line line)
                return line.Direction.Normalize();
            return null;
        }

        static XYZ GetMidpoint(Element elem)
        {
            if (elem.Location is LocationCurve lc) return lc.Curve?.Evaluate(0.5, true);
            if (elem.Location is LocationPoint  lp) return lp.Point;
            var bb = elem.get_BoundingBox(null);
            return bb != null ? (bb.Min + bb.Max) / 2 : null;
        }
    }

    // ═══════════════════════════════════════════════════════════════════════════
    //  Command — shows / focuses the modeless panel
    // ═══════════════════════════════════════════════════════════════════════════

    [Transaction(TransactionMode.Manual)]
    public class Rotate90Command : IExternalCommand
    {
        // Keep a single instance across command invocations
        private static RotatePanel _panel;

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            if (_panel == null || !_panel.IsLoaded)
            {
                _panel = new RotatePanel();
                _panel.Show();
            }
            else
            {
                // Bring to front
                _panel.Activate();
                if (_panel.WindowState == WindowState.Minimized)
                    _panel.WindowState = WindowState.Normal;
            }

            return Result.Succeeded;
        }
    }

    // ═══════════════════════════════════════════════════════════════════════════
    //  Modeless WPF panel
    // ═══════════════════════════════════════════════════════════════════════════

    public class RotatePanel : Window
    {
        private readonly RotateHandler _handler = new RotateHandler();
        private readonly ExternalEvent _event;

        // ── Colour palette (Catppuccin Mocha) ────────────────────────────────
        static System.Windows.Media.SolidColorBrush C(string hex)
        {
            var col = (System.Windows.Media.Color)
                new System.Windows.Media.ColorConverter().ConvertFrom(hex);
            return new System.Windows.Media.SolidColorBrush(col);
        }

        static readonly System.Windows.Media.SolidColorBrush
            Crust   = C("#11111B"),   // window bg
            Mantle  = C("#181825"),   // header bg
            Base    = C("#1E1E2E"),   // panel bg
            Surface0= C("#313244"),   // card bg
            Surface1= C("#45475A"),   // card hover
            Surface2= C("#585B70"),   // divider / dim
            Overlay = C("#6C7086"),   // hint text
            SubText = C("#A6ADC8"),   // label text
            Text    = C("#CDD6F4"),   // main text
            Blue    = C("#89B4FA"),   // plan accent
            Mauve   = C("#CBA6F7"),   // 180 accent
            Green   = C("#A6E3A1"),   // tilt accent
            Rosewater = C("#F5E0DC"); // icon accent on header

        public RotatePanel()
        {
            _event = ExternalEvent.Create(_handler);

            Title                 = "Rotate Tools";
            Width                 = 230;
            SizeToContent         = SizeToContent.Height;
            ResizeMode            = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            WindowStyle           = WindowStyle.ToolWindow;
            Topmost               = true;
            ShowInTaskbar         = false;
            Background            = Base;

            // ── Root stack ───────────────────────────────────────────────────
            var root = new StackPanel();
            Content = root;

            // ── Header bar ───────────────────────────────────────────────────
            var header = new Border
            {
                Background = Mantle,
                Padding    = new Thickness(14, 10, 14, 10),
            };
            var headerRow = new StackPanel { Orientation = Orientation.Horizontal };
            headerRow.Children.Add(new TextBlock
            {
                Text       = "⟳",
                FontSize   = 16,
                Foreground = Blue,
                Margin     = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center,
            });
            headerRow.Children.Add(new TextBlock
            {
                Text       = "ROTATE TOOLS",
                FontSize   = 11,
                FontWeight = FontWeights.Bold,
                Foreground = Text,
                VerticalAlignment = VerticalAlignment.Center,
            });
            header.Child = headerRow;
            root.Children.Add(header);

            // ── Thin accent line under header ────────────────────────────────
            root.Children.Add(new Border
            {
                Height     = 2,
                Background = new System.Windows.Media.LinearGradientBrush(
                    System.Windows.Media.Color.FromRgb(0x89, 0xB4, 0xFA),
                    System.Windows.Media.Color.FromArgb(0, 0x89, 0xB4, 0xFA),
                    new System.Windows.Point(0, 0.5),
                    new System.Windows.Point(1, 0.5)),
            });

            // ── Body ─────────────────────────────────────────────────────────
            var body = new StackPanel { Margin = new Thickness(12, 12, 12, 14) };
            root.Children.Add(body);

            // Plan section
            body.Children.Add(SectionHeader("PLAN", "around Z-axis"));

            // 90° row
            var planGrid = new WpfGrid { Margin = new Thickness(0, 6, 0, 6) };
            planGrid.ColumnDefinitions.Add(new ColumnDefinition());
            planGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            planGrid.ColumnDefinitions.Add(new ColumnDefinition());

            var cardCCW = MakeCard("↺", "CCW 90°", RotateOp.CCW_Z, Blue);
            var cardCW  = MakeCard("↻", "CW 90°",  RotateOp.CW_Z,  Blue);
            WpfGrid.SetColumn(cardCCW, 0);
            WpfGrid.SetColumn(cardCW,  2);
            planGrid.Children.Add(cardCCW);
            planGrid.Children.Add(cardCW);
            body.Children.Add(planGrid);

            // 45° row
            var plan45Grid = new WpfGrid { Margin = new Thickness(0, 0, 0, 6) };
            plan45Grid.ColumnDefinitions.Add(new ColumnDefinition());
            plan45Grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            plan45Grid.ColumnDefinitions.Add(new ColumnDefinition());

            var cardCCW45 = MakeCard("↺", "CCW 45°", RotateOp.CCW_45, C("#74C7EC"));
            var cardCW45  = MakeCard("↻", "CW 45°",  RotateOp.CW_45,  C("#74C7EC"));
            WpfGrid.SetColumn(cardCCW45, 0);
            WpfGrid.SetColumn(cardCW45,  2);
            plan45Grid.Children.Add(cardCCW45);
            plan45Grid.Children.Add(cardCW45);
            body.Children.Add(plan45Grid);

            body.Children.Add(MakeCardWide("↔", "Flip 180°", RotateOp.CW_180, Mauve));

            // Divider
            body.Children.Add(new Border
            {
                Height     = 1,
                Background = Surface2,
                Margin     = new Thickness(0, 10, 0, 10),
                Opacity    = 0.5,
            });

            // Tilt section
            body.Children.Add(SectionHeader("TILT", "out of plane"));

            var tiltGrid = new WpfGrid { Margin = new Thickness(0, 6, 0, 0) };
            tiltGrid.ColumnDefinitions.Add(new ColumnDefinition());
            tiltGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            tiltGrid.ColumnDefinitions.Add(new ColumnDefinition());

            var cardUp = MakeCard("↑", "Tilt Up",   RotateOp.TiltUp, Green);
            var cardDn = MakeCard("↓", "Tilt Down", RotateOp.TiltDn, Green);
            WpfGrid.SetColumn(cardUp, 0);
            WpfGrid.SetColumn(cardDn, 2);
            tiltGrid.Children.Add(cardUp);
            tiltGrid.Children.Add(cardDn);
            body.Children.Add(tiltGrid);

            // Footer hint
            body.Children.Add(new TextBlock
            {
                Text                = "Select elements, then press a button",
                FontSize            = 9,
                Foreground          = Overlay,
                TextAlignment       = TextAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Margin              = new Thickness(0, 12, 0, 0),
            });
        }

        // ── Helpers ───────────────────────────────────────────────────────────

        void Rotate(RotateOp op) { _handler.Op = op; _event.Raise(); }

        /// Small icon-card button (half width)
        UIElement MakeCard(string icon, string label, RotateOp op,
            System.Windows.Media.SolidColorBrush accentBrush)
        {
            var iconBlock = new TextBlock
            {
                Text                = icon,
                FontSize            = 26,
                Foreground          = SubText,
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            var lblBlock = new TextBlock
            {
                Text                = label,
                FontSize            = 9,
                FontWeight          = FontWeights.Medium,
                Foreground          = SubText,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin              = new Thickness(0, 2, 0, 0),
            };
            var stack = new StackPanel
            {
                Orientation         = Orientation.Vertical,
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            stack.Children.Add(iconBlock);
            stack.Children.Add(lblBlock);

            var card = new Border
            {
                Background   = Surface0,
                CornerRadius = new CornerRadius(10),
                Padding      = new Thickness(6, 12, 6, 10),
                Cursor       = Cursors.Hand,
                Child        = stack,
            };

            card.MouseEnter += (_, __) =>
            {
                card.Background    = Surface1;
                iconBlock.Foreground = accentBrush;
                lblBlock.Foreground  = Text;
            };
            card.MouseLeave += (_, __) =>
            {
                card.Background    = Surface0;
                iconBlock.Foreground = SubText;
                lblBlock.Foreground  = SubText;
            };
            card.MouseLeftButtonDown += (_, e) =>
            {
                card.Background = Surface2;
                e.Handled = true;
            };
            card.MouseLeftButtonUp += (_, __) =>
            {
                card.Background = Surface1;
                Rotate(op);
            };
            return card;
        }

        /// Wide icon-card button (full width)
        UIElement MakeCardWide(string icon, string label, RotateOp op,
            System.Windows.Media.SolidColorBrush accentBrush)
        {
            var iconBlock = new TextBlock
            {
                Text       = icon,
                FontSize   = 18,
                Foreground = SubText,
                Margin     = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center,
            };
            var lblBlock = new TextBlock
            {
                Text      = label,
                FontSize  = 10,
                FontWeight = FontWeights.Medium,
                Foreground = SubText,
                VerticalAlignment = VerticalAlignment.Center,
            };
            var row = new StackPanel
            {
                Orientation         = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            row.Children.Add(iconBlock);
            row.Children.Add(lblBlock);

            var card = new Border
            {
                Background          = Surface0,
                CornerRadius        = new CornerRadius(10),
                Padding             = new Thickness(12, 8, 12, 8),
                Cursor              = Cursors.Hand,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Child               = row,
            };

            card.MouseEnter += (_, __) =>
            {
                card.Background    = Surface1;
                iconBlock.Foreground = accentBrush;
                lblBlock.Foreground  = Text;
            };
            card.MouseLeave += (_, __) =>
            {
                card.Background    = Surface0;
                iconBlock.Foreground = SubText;
                lblBlock.Foreground  = SubText;
            };
            card.MouseLeftButtonDown += (_, e) => { card.Background = Surface2; e.Handled = true; };
            card.MouseLeftButtonUp   += (_, __) => { card.Background = Surface1; Rotate(op); };
            return card;
        }

        /// Section header: "PLAN  —  around Z-axis"
        static UIElement SectionHeader(string title, string sub)
        {
            var g = new WpfGrid { Margin = new Thickness(0, 0, 0, 0) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            g.ColumnDefinitions.Add(new ColumnDefinition());

            var titleLbl = new TextBlock
            {
                Text       = title,
                FontSize   = 9,
                FontWeight = FontWeights.Bold,
                Foreground = C("#89B4FA"),
            };
            var subLbl = new TextBlock
            {
                Text       = sub,
                FontSize   = 9,
                Foreground = C("#585B70"),
            };
            var line = new Border
            {
                Height            = 1,
                Background        = C("#313244"),
                VerticalAlignment = VerticalAlignment.Center,
            };

            WpfGrid.SetColumn(titleLbl, 0);
            WpfGrid.SetColumn(subLbl,   2);
            WpfGrid.SetColumn(line,     4);
            g.Children.Add(titleLbl);
            g.Children.Add(subLbl);
            g.Children.Add(line);
            return g;
        }

        protected override void OnClosed(EventArgs e)
        {
            base.OnClosed(e);
            try { _event.Dispose(); } catch { }
        }
    }
}
