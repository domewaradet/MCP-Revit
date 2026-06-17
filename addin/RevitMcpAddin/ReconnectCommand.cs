using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.UI;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WpfGrid    = System.Windows.Controls.Grid;
using WpfTextBox = System.Windows.Controls.TextBox;

namespace RevitMcpAddin
{
    // ═══════════════════════════════════════════════════════════════════════════
    //  Command
    // ═══════════════════════════════════════════════════════════════════════════

    [Transaction(TransactionMode.Manual)]
    public class ReconnectCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            var uiDoc = commandData.Application.ActiveUIDocument;
            var doc   = uiDoc.Document;

            var selIds = uiDoc.Selection.GetElementIds().ToList();
            if (selIds.Count == 0)
            {
                TaskDialog.Show("Reconnect",
                    "Select pipes, ducts, fittings or equipment first, then run Reconnect.");
                return Result.Cancelled;
            }

            // Show dialog to get tolerance
            var dlg = new ReconnectDialog();
            if (dlg.ShowDialog() != true) return Result.Cancelled;

            double toleranceFt = dlg.ToleranceMm / 304.8;

            // Collect all open connectors from selected elements
            var openConns = new List<(Connector Conn, XYZ Pos, int ElemIdx)>();
            for (int ei = 0; ei < selIds.Count; ei++)
            {
                var elem    = doc.GetElement(selIds[ei]);
                var connMgr = GetConnectorManager(elem);
                if (connMgr == null) continue;

                foreach (Connector c in connMgr.Connectors)
                {
                    if (c.ConnectorType == ConnectorType.End && !c.IsConnected)
                        openConns.Add((c, c.Origin, ei));
                }
            }

            if (openConns.Count == 0)
            {
                TaskDialog.Show("Reconnect",
                    "No open connectors found in the selected elements.\n"
                  + "All endpoints are already connected.");
                return Result.Succeeded;
            }

            // Find pairs within tolerance
            var paired  = new HashSet<int>();   // indices into openConns
            var pairs   = new List<(int A, int B)>();

            for (int i = 0; i < openConns.Count; i++)
            {
                if (paired.Contains(i)) continue;
                for (int j = i + 1; j < openConns.Count; j++)
                {
                    if (paired.Contains(j)) continue;
                    // Skip if same element
                    if (openConns[i].ElemIdx == openConns[j].ElemIdx) continue;

                    if (openConns[i].Pos.DistanceTo(openConns[j].Pos) <= toleranceFt)
                    {
                        pairs.Add((i, j));
                        paired.Add(i);
                        paired.Add(j);
                        break;
                    }
                }
            }

            if (pairs.Count == 0)
            {
                TaskDialog.Show("Reconnect",
                    $"Found {openConns.Count} open connector(s) but none are within "
                  + $"{dlg.ToleranceMm:F0} mm of each other.\n\n"
                  + "Try increasing the tolerance.");
                return Result.Succeeded;
            }

            // Connect pairs
            int connected = 0;
            var errors    = new List<string>();

            using var tx = new Transaction(doc, "Reconnect Pipes/Ducts");
            tx.Start();

            foreach (var (a, b) in pairs)
            {
                try
                {
                    openConns[a].Conn.ConnectTo(openConns[b].Conn);
                    connected++;
                }
                catch (Exception ex)
                {
                    errors.Add(ex.Message);
                }
            }

            tx.Commit();

            // Report
            string report = $"✅ Connected {connected} pair(s).";
            if (openConns.Count - paired.Count > 0)
                report += $"\n⚠️ {openConns.Count - paired.Count} open connector(s) had no match within tolerance.";
            if (errors.Count > 0)
                report += $"\n❌ {errors.Count} error(s):\n" + string.Join("\n", errors.Take(3));

            TaskDialog.Show("Reconnect", report);
            return Result.Succeeded;
        }

        // ── Helpers ───────────────────────────────────────────────────────────

        static ConnectorManager GetConnectorManager(Element elem)
        {
            if (elem is MEPCurve mep)           return mep.ConnectorManager;
            if (elem is FamilyInstance fi)       return fi.MEPModel?.ConnectorManager;
            return null;
        }
    }

    // ═══════════════════════════════════════════════════════════════════════════
    //  Dialog
    // ═══════════════════════════════════════════════════════════════════════════

    public class ReconnectDialog : Window
    {
        public double ToleranceMm { get; private set; } = 5.0;

        static System.Windows.Media.SolidColorBrush Brush(string hex)
        {
            var c = (System.Windows.Media.Color)
                new System.Windows.Media.ColorConverter().ConvertFrom(hex);
            return new System.Windows.Media.SolidColorBrush(c);
        }
        static readonly System.Windows.Media.SolidColorBrush BgDark    = Brush("#1E1E2E");
        static readonly System.Windows.Media.SolidColorBrush BgSurface = Brush("#313244");
        static readonly System.Windows.Media.SolidColorBrush Accent    = Brush("#89B4FA");
        static readonly System.Windows.Media.SolidColorBrush Dim       = Brush("#585B70");
        static readonly System.Windows.Media.SolidColorBrush TextFg    = Brush("#CDD6F4");
        static readonly System.Windows.Media.SolidColorBrush Sub       = Brush("#A6ADC8");

        public ReconnectDialog()
        {
            Title                 = "Reconnect Pipes / Ducts";
            Width                 = 320;
            SizeToContent         = SizeToContent.Height;
            ResizeMode            = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background            = BgDark;
            Foreground            = TextFg;

            var root = new StackPanel { Margin = new Thickness(16) };
            Content = root;

            // Title
            root.Children.Add(new TextBlock
            {
                Text       = "Reconnect Open Connectors",
                FontSize   = 14,
                FontWeight = FontWeights.Bold,
                Foreground = Accent,
                Margin     = new Thickness(0, 0, 0, 12),
            });

            // Info box
            root.Children.Add(new Border
            {
                Background   = BgSurface,
                CornerRadius = new CornerRadius(4),
                Padding      = new Thickness(10, 8, 10, 8),
                Margin       = new Thickness(0, 0, 0, 12),
                Child        = new TextBlock
                {
                    Text         = "Finds open connector endpoints on selected elements "
                                 + "that are within the tolerance distance of each other, "
                                 + "then connects them automatically.",
                    FontSize     = 10,
                    Foreground   = Sub,
                    TextWrapping = TextWrapping.Wrap,
                },
            });

            // Tolerance row
            root.Children.Add(new TextBlock
            {
                Text       = "Snap tolerance",
                FontSize   = 10.5,
                Foreground = Sub,
                Margin     = new Thickness(0, 0, 0, 4),
            });

            var tolRow = new WpfGrid();
            tolRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            tolRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            tolRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) });
            tolRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4) });
            tolRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });

            // Quick-pick buttons
            var quickRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin      = new Thickness(0, 0, 0, 16),
            };

            var tbTol = new WpfTextBox
            {
                Text             = "5",
                Height           = 28,
                Background       = BgSurface,
                Foreground       = TextFg,
                BorderBrush      = Dim,
                BorderThickness  = new Thickness(1),
                Padding          = new Thickness(6, 2, 6, 2),
                TextAlignment    = TextAlignment.Right,
                VerticalContentAlignment = VerticalAlignment.Center,
                FontSize         = 12,
            };
            var mmLbl = new TextBlock
            {
                Text              = "mm",
                Foreground        = Sub,
                VerticalAlignment = VerticalAlignment.Center,
                Margin            = new Thickness(4, 0, 0, 0),
            };

            WpfGrid.SetColumn(tbTol,  2);
            WpfGrid.SetColumn(mmLbl,  4);
            tolRow.Children.Add(tbTol);
            tolRow.Children.Add(mmLbl);
            root.Children.Add(tolRow);

            // Quick tolerance buttons
            foreach (var mm in new[] { 1, 5, 10, 25 })
            {
                var m = mm;
                var b = new Button
                {
                    Content         = $"{m} mm",
                    Height          = 24,
                    Padding         = new Thickness(8, 0, 8, 0),
                    Margin          = new Thickness(0, 4, 4, 12),
                    FontSize        = 10,
                    Background      = BgSurface,
                    Foreground      = Sub,
                    BorderBrush     = Dim,
                    BorderThickness = new Thickness(1),
                    Cursor          = System.Windows.Input.Cursors.Hand,
                };
                b.Click += (_, __) => tbTol.Text = m.ToString();
                root.Children.Add(b);
            }

            // Buttons
            var btnRow = new StackPanel
            {
                Orientation         = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin              = new Thickness(0, 4, 0, 0),
            };
            root.Children.Add(btnRow);

            var btnCancel = new Button
            {
                Content         = "Cancel",
                Height          = 30,
                Padding         = new Thickness(16, 0, 16, 0),
                Margin          = new Thickness(0, 0, 8, 0),
                Background      = BgSurface,
                Foreground      = Sub,
                BorderThickness = new Thickness(0),
                IsCancel        = true,
                Cursor          = System.Windows.Input.Cursors.Hand,
            };
            btnCancel.Click += (_, __) => DialogResult = false;

            var btnOk = new Button
            {
                Content         = "Connect →",
                Height          = 30,
                Padding         = new Thickness(16, 0, 16, 0),
                Background      = Accent,
                Foreground      = Brush("#1E1E2E"),
                FontWeight      = FontWeights.SemiBold,
                BorderThickness = new Thickness(0),
                IsDefault       = true,
                Cursor          = System.Windows.Input.Cursors.Hand,
            };
            btnOk.Click += (_, __) =>
            {
                ToleranceMm  = double.TryParse(tbTol.Text, out var v) ? v : 5.0;
                DialogResult = true;
            };

            btnRow.Children.Add(btnCancel);
            btnRow.Children.Add(btnOk);
        }
    }
}
