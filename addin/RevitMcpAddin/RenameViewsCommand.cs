using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using WpfBrush   = System.Windows.Media.SolidColorBrush;
using WpfColor   = System.Windows.Media.Color;
using WpfBrushes = System.Windows.Media.Brushes;
using WpfBinding = System.Windows.Data.Binding;
using WpfComboBox = System.Windows.Controls.ComboBox;
using WpfTextBox  = System.Windows.Controls.TextBox;

namespace RevitMcpAddin
{
    // ═══════════════════════════════════════════════════════════════════════════
    // Command entry point
    // ═══════════════════════════════════════════════════════════════════════════

    [Transaction(TransactionMode.Manual)]
    public class RenameViewsCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            var doc = commandData.Application.ActiveUIDocument?.Document;
            if (doc == null) return Result.Cancelled;
            new RenameViewsDialog(doc).ShowDialog();
            return Result.Succeeded;
        }
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // Dialog
    // ═══════════════════════════════════════════════════════════════════════════

    public class RenameViewsDialog : Window
    {
        private readonly Document _doc;

        private WpfTextBox  _patternBox;
        private DataGrid    _grid;
        private DataTable   _table;
        private TextBlock   _statusBlock;

        // Row metadata keyed by row index → ViewId
        private readonly List<int> _viewIds = new();

        // ── Built-in pattern presets ─────────────────────────────────────────
        private static readonly (string Label, string Pattern)[] Presets =
        {
            ( "ViewType - ViewName",  "{ViewType} - {ViewName}"      ),
            ( "ViewName",             "{ViewName}"                   ),
            ( "Sheet# - ViewName",    "{SheetNumber} - {ViewName}"   ),
            ( "Sheet# - SheetName",   "{SheetNumber} - {SheetName}"  ),
            ( "SheetName",            "{SheetName}"                  ),
            ( "Sheet# ViewName",      "{SheetNumber} {ViewName}"     ),
        };

        // ── Constructor ──────────────────────────────────────────────────────

        public RenameViewsDialog(Document doc)
        {
            _doc = doc;
            Title                 = "Rename Views";
            Width                 = 1000;
            Height                = 620;
            MinWidth              = 700;
            MinHeight             = 420;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ResizeMode            = ResizeMode.CanResize;
            BuildUI();
            LoadViews();
        }

        // ── UI ───────────────────────────────────────────────────────────────

        private void BuildUI()
        {
            var root = new DockPanel { Margin = new Thickness(8) };

            // ── Top toolbar ────────────────────────────────────────────────
            var tb = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0,0,0,6) };
            DockPanel.SetDock(tb, Dock.Top);

            tb.Children.Add(new TextBlock { Text = "Pattern:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0,0,6,0) });

            _patternBox = new WpfTextBox
            {
                Text   = Presets[0].Pattern,
                Width  = 280,
                Height = 24,
                Margin = new Thickness(0,0,6,0),
                VerticalContentAlignment = VerticalAlignment.Center,
            };
            _patternBox.TextChanged += (_,__) => UpdatePreview();
            tb.Children.Add(_patternBox);

            // Preset combo
            var presetCombo = new WpfComboBox { Width = 180, Height = 26, Margin = new Thickness(0,0,8,0) };
            presetCombo.Items.Add("— Presets —");
            foreach (var (lbl, _) in Presets) presetCombo.Items.Add(lbl);
            presetCombo.SelectedIndex = 0;
            presetCombo.SelectionChanged += (s,e) =>
            {
                int i = presetCombo.SelectedIndex - 1;
                if (i >= 0 && i < Presets.Length)
                {
                    _patternBox.Text = Presets[i].Pattern;
                    presetCombo.SelectedIndex = 0;
                }
            };
            tb.Children.Add(presetCombo);

            tb.Children.Add(new TextBlock
            {
                Text              = "Tokens: {SheetNumber}  {SheetName}  {ViewName}  {ViewType}",
                Foreground        = new WpfBrush(WpfColor.FromRgb(90,90,90)),
                FontSize          = 10,
                VerticalAlignment = VerticalAlignment.Center,
                Margin            = new Thickness(0,0,8,0)
            });

            tb.Children.Add(VSep());
            tb.Children.Add(Btn("Select All",      OnSelectAll,          "#555555"));
            tb.Children.Add(Btn("Select None",     OnSelectNone,         "#555555"));
            tb.Children.Add(Btn("Toggle Selected", (_,__)=>ToggleSelected(), "#885500"));

            root.Children.Add(tb);

            // ── Bottom bar ──────────────────────────────────────────────────
            var bot = new StackPanel
            {
                Orientation         = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin              = new Thickness(0,6,0,0)
            };
            DockPanel.SetDock(bot, Dock.Bottom);

            _statusBlock = new TextBlock
            {
                Text              = "",
                Foreground        = new WpfBrush(WpfColor.FromRgb(60,120,60)),
                VerticalAlignment = VerticalAlignment.Center,
                Margin            = new Thickness(0,0,12,0),
                FontSize          = 11,
            };
            bot.Children.Add(_statusBlock);

            bot.Children.Add(Btn("Export CSV",       OnExportCsv,  "#217346"));
            bot.Children.Add(Btn("Import CSV",       OnImportCsv,  "#217346"));
            bot.Children.Add(VSep());
            bot.Children.Add(Btn("Rename Selected",  OnRename,     "#0078D4"));
            bot.Children.Add(Btn("Close", (_,__)=>Close(),         "#555555"));
            root.Children.Add(bot);

            // ── Grid ────────────────────────────────────────────────────────
            _grid = new DataGrid
            {
                AutoGenerateColumns      = false,
                CanUserAddRows           = false,
                CanUserDeleteRows        = false,
                IsReadOnly               = false,
                AlternatingRowBackground = new WpfBrush(WpfColor.FromRgb(240,245,255)),
                GridLinesVisibility      = DataGridGridLinesVisibility.Horizontal,
                HeadersVisibility        = DataGridHeadersVisibility.Column,
                SelectionMode            = DataGridSelectionMode.Extended,
                SelectionUnit            = DataGridSelectionUnit.FullRow,
                FontSize                 = 12
            };
            // Space key → toggle selected rows' checkboxes
            _grid.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == System.Windows.Input.Key.Space)
                {
                    ToggleSelected();
                    e.Handled = true;
                }
            };
            root.Children.Add(_grid);
            Content = root;
        }

        // ── Data loading ──────────────────────────────────────────────────────

        private void LoadViews()
        {
            _table = new DataTable();
            _table.Columns.Add("_Sel",        typeof(bool));
            _table.Columns.Add("_ViewId",     typeof(int));
            _table.Columns.Add("ViewType",    typeof(string));
            _table.Columns.Add("SheetNo",     typeof(string));
            _table.Columns.Add("SheetName",   typeof(string));
            _table.Columns.Add("CurrentName", typeof(string));
            _table.Columns.Add("NewName",     typeof(string));

            _viewIds.Clear();

            // Build sheet map: viewId → ViewSheet (optional, for {SheetNumber}/{SheetName} tokens)
            var sheetMap = BuildSheetMap();

            // ALL non-template views
            var views = new FilteredElementCollector(_doc)
                .OfClass(typeof(View))
                .Cast<View>()
                .Where(v => !v.IsTemplate)
                .OrderBy(v => v.ViewType.ToString())
                .ThenBy(v => v.Name)
                .ToList();

            string pattern = _patternBox?.Text ?? Presets[0].Pattern;
            foreach (var view in views)
            {
                sheetMap.TryGetValue(view.Id, out var sheet);
                var row = _table.NewRow();
                row["_Sel"]        = true;
                row["_ViewId"]     = (int)view.Id.Value;
                row["ViewType"]    = view.ViewType.ToString();
                row["SheetNo"]     = sheet?.SheetNumber ?? "";
                row["SheetName"]   = sheet?.Name ?? "";
                row["CurrentName"] = view.Name;
                row["NewName"]     = BuildNewName(pattern, sheet, view);
                _table.Rows.Add(row);
                _viewIds.Add((int)view.Id.Value);
            }

            BuildGridColumns();
            _grid.ItemsSource = _table.DefaultView;
            _statusBlock.Text = $"{views.Count} view(s) total";
        }

        // Header checkbox for the _Sel column
        private CheckBox _headerCheckBox;

        private void BuildGridColumns()
        {
            _grid.Columns.Clear();

            // Header checkbox — click to toggle all
            _headerCheckBox = new CheckBox
            {
                IsChecked           = true,
                VerticalAlignment   = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                ToolTip             = "Select / Deselect all",
            };
            _headerCheckBox.Click += (s, e) =>
            {
                bool val = _headerCheckBox.IsChecked == true;
                foreach (DataRow r in _table.Rows) r["_Sel"] = val;
            };

            _grid.Columns.Add(new DataGridCheckBoxColumn
            {
                Header     = _headerCheckBox,
                Binding    = new WpfBinding("[_Sel]") { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged },
                Width      = 36,
                IsReadOnly = false,
            });

            void AddCol(string header, string field, bool readOnly = true, int width = 0)
            {
                var col = new DataGridTextColumn
                {
                    Header     = header,
                    Binding    = new WpfBinding($"[{field}]"),
                    IsReadOnly = readOnly,
                    Width      = width > 0 ? new DataGridLength(width) : DataGridLength.Auto,
                };
                if (readOnly) col.ElementStyle = GrayStyle();
                _grid.Columns.Add(col);
            }

            AddCol("Sheet #",      "SheetNo",     true,  80);
            AddCol("Sheet Name",   "SheetName",   true,  200);
            AddCol("View Type",    "ViewType",    true,  110);
            AddCol("Current Name", "CurrentName", true,  240);
            AddCol("New Name ✎",   "NewName",     false, 0);   // editable
        }

        // ── Preview update ────────────────────────────────────────────────────

        private void UpdatePreview()
        {
            if (_table == null) return;
            string pattern = _patternBox.Text;

            // Build sheet map once
            var sheetMap = BuildSheetMap();

            foreach (DataRow row in _table.Rows)
            {
                if (!int.TryParse(row["_ViewId"].ToString(), out var id)) continue;
                var view = _doc.GetElement(new ElementId(id)) as View;
                if (view == null) continue;

                sheetMap.TryGetValue(view.Id, out var sheet);   // null = not on sheet
                row["NewName"] = BuildNewName(pattern, sheet, view);
            }
        }

        private Dictionary<ElementId, ViewSheet> BuildSheetMap()
        {
            var map = new Dictionary<ElementId, ViewSheet>();
            var sheets = new FilteredElementCollector(_doc)
                .OfClass(typeof(ViewSheet))
                .Cast<ViewSheet>()
                .ToList();
            foreach (var sheet in sheets)
                foreach (var vpId in sheet.GetAllViewports())
                {
                    var vp = _doc.GetElement(vpId) as Viewport;
                    if (vp != null) map[vp.ViewId] = sheet;
                }
            return map;
        }

        private static string BuildNewName(string pattern, ViewSheet sheet, View view)
        {
            var name = pattern;
            name = name.Replace("{SheetNumber}", sheet?.SheetNumber ?? "");
            name = name.Replace("{SheetName}",   sheet?.Name        ?? "");
            name = name.Replace("{ViewName}",    view.Name          ?? "");
            name = name.Replace("{ViewType}",    view.ViewType.ToString());
            // Sanitise: Revit view names can't contain certain chars
            name = Regex.Replace(name, @"[\\/:""<>|?*\x00-\x1F]", "_");
            return name.Trim();
        }

        // ── Toggle selected rows ─────────────────────────────────────────────

        private void ToggleSelected()
        {
            if (_grid.SelectedItems.Count == 0) return;
            _grid.CommitEdit();

            // Decide: if majority are checked → uncheck all; else check all
            int checkedCount = _grid.SelectedItems.Cast<System.Data.DataRowView>()
                                   .Count(drv => drv.Row["_Sel"] is true);
            bool setTo = checkedCount < _grid.SelectedItems.Count;

            foreach (var item in _grid.SelectedItems)
                if (item is System.Data.DataRowView drv)
                    drv.Row["_Sel"] = setTo;

            SyncHeaderCheckBox();
        }

        private void SyncHeaderCheckBox()
        {
            if (_table == null || _headerCheckBox == null) return;
            int total   = _table.Rows.Count;
            int checked_ = _table.Rows.Cast<DataRow>().Count(r => r["_Sel"] is true);
            _headerCheckBox.IsChecked = checked_ == total ? true
                                      : checked_ == 0    ? false
                                      : (bool?)null;   // indeterminate
        }

        // ── Toolbar handlers ──────────────────────────────────────────────────

        private void OnSelectAll(object s, RoutedEventArgs e)
        {
            foreach (DataRow row in _table.Rows) row["_Sel"] = true;
            SyncHeaderCheckBox();
        }

        private void OnSelectNone(object s, RoutedEventArgs e)
        {
            foreach (DataRow row in _table.Rows) row["_Sel"] = false;
            SyncHeaderCheckBox();
        }

        // ── CSV Export / Import ───────────────────────────────────────────────

        private void OnExportCsv(object s, RoutedEventArgs e)
        {
            var dlg = new SaveFileDialog
            {
                Title            = "Export to CSV",
                Filter           = "CSV files (*.csv)|*.csv|All files (*.*)|*.*",
                DefaultExt       = "csv",
                FileName         = "RenameViews.csv",
            };
            if (dlg.ShowDialog() != true) return;

            try
            {
                var sb = new StringBuilder();
                // Header
                sb.AppendLine("ViewId,ViewType,SheetNo,SheetName,CurrentName,NewName");

                foreach (DataRow row in _table.Rows)
                {
                    sb.AppendLine(string.Join(",", new[]
                    {
                        CsvEsc(row["_ViewId"]?.ToString()),
                        CsvEsc(row["ViewType"]?.ToString()),
                        CsvEsc(row["SheetNo"]?.ToString()),
                        CsvEsc(row["SheetName"]?.ToString()),
                        CsvEsc(row["CurrentName"]?.ToString()),
                        CsvEsc(row["NewName"]?.ToString()),
                    }));
                }

                // UTF-8 BOM so Excel opens Thai correctly
                File.WriteAllText(dlg.FileName, sb.ToString(), new UTF8Encoding(true));
                _statusBlock.Text = $"Exported {_table.Rows.Count} rows → {Path.GetFileName(dlg.FileName)}";

                // Open in Excel automatically
                try { System.Diagnostics.Process.Start(dlg.FileName); } catch { }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Export failed:\n{ex.Message}");
            }
        }

        private void OnImportCsv(object s, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Title  = "Import CSV (NewName column only)",
                Filter = "CSV files (*.csv)|*.csv|All files (*.*)|*.*",
            };
            if (dlg.ShowDialog() != true) return;

            try
            {
                var lines = File.ReadAllLines(dlg.FileName, new UTF8Encoding(true));
                if (lines.Length < 2) { MessageBox.Show("CSV is empty."); return; }

                // Parse header to find column indices
                var headers = CsvParseLine(lines[0]);
                int idxId      = Array.IndexOf(headers, "ViewId");
                int idxNewName = Array.IndexOf(headers, "NewName");

                if (idxId < 0 || idxNewName < 0)
                {
                    MessageBox.Show("CSV must have columns: ViewId, NewName");
                    return;
                }

                // Build map: viewId → newName
                var map = new Dictionary<string, string>();
                for (int i = 1; i < lines.Length; i++)
                {
                    if (string.IsNullOrWhiteSpace(lines[i])) continue;
                    var cols = CsvParseLine(lines[i]);
                    if (cols.Length > Math.Max(idxId, idxNewName))
                        map[cols[idxId].Trim()] = cols[idxNewName].Trim();
                }

                int updated = 0;
                foreach (DataRow row in _table.Rows)
                {
                    var key = row["_ViewId"]?.ToString() ?? "";
                    if (map.TryGetValue(key, out var newName))
                    {
                        row["NewName"] = newName;
                        updated++;
                    }
                }

                _statusBlock.Text = $"Imported: updated {updated} NewName(s) from CSV";
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Import failed:\n{ex.Message}");
            }
        }

        // CSV helpers ─────────────────────────────────────────────────────────

        private static string CsvEsc(string v)
        {
            if (string.IsNullOrEmpty(v)) return "";
            if (v.Contains(',') || v.Contains('"') || v.Contains('\n'))
                return "\"" + v.Replace("\"", "\"\"") + "\"";
            return v;
        }

        private static string[] CsvParseLine(string line)
        {
            // Simple RFC-4180 parser
            var result = new List<string>();
            int i = 0;
            while (i <= line.Length)
            {
                if (i == line.Length) { result.Add(""); break; }
                if (line[i] == '"')
                {
                    i++;
                    var sb = new StringBuilder();
                    while (i < line.Length)
                    {
                        if (line[i] == '"' && i + 1 < line.Length && line[i+1] == '"') { sb.Append('"'); i += 2; }
                        else if (line[i] == '"') { i++; break; }
                        else { sb.Append(line[i++]); }
                    }
                    result.Add(sb.ToString());
                    if (i < line.Length && line[i] == ',') i++;
                }
                else
                {
                    int start = i;
                    while (i < line.Length && line[i] != ',') i++;
                    result.Add(line.Substring(start, i - start));
                    if (i < line.Length) i++;
                }
            }
            return result.ToArray();
        }

        private void OnRename(object s, RoutedEventArgs e)
        {
            _grid.CommitEdit(DataGridEditingUnit.Row, true);

            var toRename = _table.Rows.Cast<DataRow>()
                .Where(r => r["_Sel"] is true)
                .ToList();

            if (toRename.Count == 0) { MessageBox.Show("No views selected."); return; }

            // Check for duplicates within the rename batch
            var newNames = toRename.Select(r => r["NewName"]?.ToString()?.Trim() ?? "").ToList();
            var dupes    = newNames.GroupBy(n => n).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
            if (dupes.Count > 0)
            {
                var msg = $"Duplicate new names detected:\n{string.Join("\n", dupes.Take(5))}\n\nRename anyway?";
                if (MessageBox.Show(msg, "Duplicate Names", MessageBoxButton.YesNo) != MessageBoxResult.Yes)
                    return;
            }

            int renamed = 0;
            var errors  = new List<string>();

            using var tx = new Transaction(_doc, "MCP Rename Views by Sheet");
            tx.Start();
            try
            {
                foreach (var row in toRename)
                {
                    if (!int.TryParse(row["_ViewId"].ToString(), out var id)) continue;
                    var view    = _doc.GetElement(new ElementId(id)) as View;
                    var newName = row["NewName"]?.ToString()?.Trim() ?? "";

                    if (view == null || string.IsNullOrEmpty(newName)) continue;
                    if (string.Equals(view.Name, newName)) continue;   // already correct

                    try
                    {
                        view.Name = newName;
                        row["CurrentName"] = newName;  // update display
                        renamed++;
                    }
                    catch (Exception ex)
                    {
                        errors.Add($"\"{newName}\": {ex.Message}");
                    }
                }
                tx.Commit();

                string msg = $"Renamed {renamed} view(s).";
                if (errors.Count > 0)
                    msg += $"\n\n{errors.Count} error(s):\n" + string.Join("\n", errors.Take(8));

                _statusBlock.Text = $"Renamed {renamed} view(s)";
                MessageBox.Show(msg);
            }
            catch (Exception ex)
            {
                tx.RollBack();
                MessageBox.Show($"Error: {ex.Message}");
            }
        }

        // ── Widget helpers ────────────────────────────────────────────────────

        private static Button Btn(string text, RoutedEventHandler h, string hex)
        {
            var b = new Button
            {
                Content         = text,
                Height          = 26,
                Padding         = new Thickness(10,0,10,0),
                Margin          = new Thickness(0,0,4,0),
                FontSize        = 11,
                BorderThickness = new Thickness(0),
                Background      = (System.Windows.Media.Brush)
                                    new System.Windows.Media.BrushConverter()
                                       .ConvertFrom("#FF" + hex.TrimStart('#')),
                Foreground = WpfBrushes.White
            };
            b.Click += h;
            return b;
        }

        private static UIElement VSep() =>
            new Separator { Width = 1, Height = 20, Margin = new Thickness(4,0,8,0) };

        private static Style GrayStyle()
        {
            var st = new Style(typeof(TextBlock));
            st.Setters.Add(new Setter(TextBlock.ForegroundProperty,
                new WpfBrush(WpfColor.FromRgb(100,100,100))));
            return st;
        }
    }
}
