using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Microsoft.Win32;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using WpfBrush    = System.Windows.Media.SolidColorBrush;
using WpfColor    = System.Windows.Media.Color;
using WpfBrushes  = System.Windows.Media.Brushes;
using WpfComboBox = System.Windows.Controls.ComboBox;
using WpfTextBox  = System.Windows.Controls.TextBox;
using WpfBinding  = System.Windows.Data.Binding;

namespace RevitMcpAddin
{
    // ═════════════════════════════════════════════════════════════════════════
    // Data models
    // ═════════════════════════════════════════════════════════════════════════

    public class SheetParam
    {
        public string           Key         { get; set; }
        public string           DisplayName { get; set; }
        public BuiltInParameter Bip         { get; set; }
        public bool             IsEditable  { get; set; }
        public bool             ForSheets   { get; set; } = true;
        public bool             ForViews    { get; set; } = false;
    }

    public class SheetParamSet
    {
        public string       Name      { get; set; }
        public List<string> ParamKeys { get; set; } = new();
        public bool         BuiltIn   { get; set; } = false;
        public override string ToString() => Name;
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Command
    // ═════════════════════════════════════════════════════════════════════════

    [Transaction(TransactionMode.Manual)]
    public class SheetManagerCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            var doc = commandData.Application.ActiveUIDocument?.Document;
            if (doc == null) return Result.Cancelled;
            new SheetManagerDialog(doc).ShowDialog();
            return Result.Succeeded;
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Main dialog
    // ═════════════════════════════════════════════════════════════════════════

    public class SheetManagerDialog : Window
    {
        private readonly Document _doc;
        private DataGrid    _grid;
        private WpfComboBox _setCombo;
        private DataTable   _table;
        private List<SheetParam> _activeParams = new();

        // Original values snapshot for diff-based Apply
        // Key: element id → (param DisplayName → original value)
        private readonly Dictionary<int, Dictionary<string, string>> _snapshot = new();

        // ── Parameters ────────────────────────────────────────────────────────
        private static readonly List<SheetParam> AllParams = new()
        {
            new() { Key="SHEET_NUMBER",  DisplayName="Sheet Number",  Bip=BuiltInParameter.SHEET_NUMBER,              IsEditable=true  },
            new() { Key="SHEET_NAME",    DisplayName="Sheet Name",    Bip=BuiltInParameter.VIEW_NAME,                  IsEditable=true  },
            new() { Key="DRAWN_BY",      DisplayName="Drawn By",      Bip=BuiltInParameter.SHEET_DRAWN_BY,             IsEditable=true  },
            new() { Key="CHECKED_BY",    DisplayName="Checked By",    Bip=BuiltInParameter.SHEET_CHECKED_BY,           IsEditable=true  },
            new() { Key="APPROVED_BY",   DisplayName="Approved By",   Bip=BuiltInParameter.SHEET_APPROVED_BY,          IsEditable=true  },
            new() { Key="DESIGNED_BY",   DisplayName="Designed By",   Bip=BuiltInParameter.SHEET_DESIGNED_BY,          IsEditable=true  },
            new() { Key="REVISION",      DisplayName="Revision",      Bip=BuiltInParameter.SHEET_CURRENT_REVISION,     IsEditable=false },
        };

        // ── Built-in sets ─────────────────────────────────────────────────────
        private static readonly List<SheetParamSet> BuiltInSets = new()
        {
            new() { Name="Basic",      BuiltIn=true, ParamKeys=new(){"SHEET_NUMBER","SHEET_NAME"} },
            new() { Name="Title Block",BuiltIn=true, ParamKeys=new(){"SHEET_NUMBER","SHEET_NAME","DRAWN_BY","CHECKED_BY","APPROVED_BY","DESIGNED_BY"} },
            new() { Name="Full",       BuiltIn=true, ParamKeys=new(){"SHEET_NUMBER","SHEET_NAME","DRAWN_BY","CHECKED_BY","APPROVED_BY","DESIGNED_BY","REVISION"} },
        };

        private List<SheetParamSet> _userSets = new();
        private static readonly string SetsFile = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "RevitMCP", "param_sets.json");

        // ── Constructor ───────────────────────────────────────────────────────

        public SheetManagerDialog(Document doc)
        {
            _doc = doc;
            LoadUserSets();

            Title                 = "Sheet Manager";
            Width                 = 900;
            Height                = 560;
            MinWidth              = 640;
            MinHeight             = 380;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ResizeMode            = ResizeMode.CanResize;

            BuildUI();
            RefreshGrid();
        }

        // ── UI builder ────────────────────────────────────────────────────────

        private void BuildUI()
        {
            var root = new DockPanel { Margin = new Thickness(8) };

            // ── Toolbar (top) ──────────────────────────────────────────────
            var tb = new WrapPanel { Orientation=Orientation.Horizontal, Margin=new Thickness(0,0,0,6) };
            DockPanel.SetDock(tb, Dock.Top);

            // Set selector
            tb.Children.Add(Lbl("Set:"));
            _setCombo = new WpfComboBox { Width=160, Height=26, Margin=new Thickness(0,0,4,0), DisplayMemberPath="Name" };
            RebuildSetCombo();
            _setCombo.SelectionChanged += (_,__)=>RefreshGrid();
            tb.Children.Add(_setCombo);
            tb.Children.Add(Btn("Save Set",   OnSaveSet,     "#107C41"));
            tb.Children.Add(VSep());

            // Actions
            tb.Children.Add(Btn("Parameters", OnSelectParams, "#0078D4"));
            tb.Children.Add(Btn("New Sheet",  OnNewSheet,     "#107C41"));
            tb.Children.Add(VSep());

            // Select all / none buttons for the checkbox column
            tb.Children.Add(Btn("Select All", OnSelectAll,  "#555555"));
            tb.Children.Add(Btn("Select None",OnSelectNone, "#555555"));
            tb.Children.Add(VSep());

            tb.Children.Add(Btn("Import", OnImport, "#6B46C1"));
            tb.Children.Add(Btn("Export", OnExport, "#0F7B6C"));

            root.Children.Add(tb);

            // ── Bottom bar ─────────────────────────────────────────────────
            var bot = new StackPanel
            {
                Orientation         = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin              = new Thickness(0,6,0,0)
            };
            DockPanel.SetDock(bot, Dock.Bottom);

            bot.Children.Add(new TextBlock
            {
                Text              = "* Apply Changes only writes cells you actually edited",
                FontSize          = 10,
                Foreground        = new WpfBrush(WpfColor.FromRgb(120,120,120)),
                VerticalAlignment = VerticalAlignment.Center,
                Margin            = new Thickness(0,0,12,0)
            });
            bot.Children.Add(Btn("Apply Changes", OnApply, "#0078D4"));
            bot.Children.Add(Btn("Close", (_,__)=>Close(), "#555555"));
            root.Children.Add(bot);

            // ── DataGrid ───────────────────────────────────────────────────
            _grid = new DataGrid
            {
                AutoGenerateColumns      = false,
                CanUserAddRows           = false,
                CanUserDeleteRows        = false,
                AlternatingRowBackground = new WpfBrush(WpfColor.FromRgb(240, 245, 255)),
                GridLinesVisibility      = DataGridGridLinesVisibility.Horizontal,
                HeadersVisibility        = DataGridHeadersVisibility.Column,
                SelectionMode            = DataGridSelectionMode.Extended,
                FontSize                 = 12
            };
            root.Children.Add(_grid);
            Content = root;
        }

        // ── Grid ──────────────────────────────────────────────────────────────

        private void RefreshGrid()
        {
            var set = _setCombo?.SelectedItem as SheetParamSet ?? BuiltInSets[0];

            _activeParams = AllParams
                .Where(p => set.ParamKeys.Contains(p.Key))
                .ToList();

            // Build DataTable
            _table = new DataTable();
            _table.Columns.Add("_Sel",  typeof(bool));   // selection checkbox
            _table.Columns.Add("_ID",   typeof(int));
            foreach (var p in _activeParams) _table.Columns.Add(p.DisplayName, typeof(string));

            // Collect sheets only
            var sheets = new FilteredElementCollector(_doc)
                .OfClass(typeof(ViewSheet))
                .Cast<ViewSheet>()
                .OrderBy(vs => vs.SheetNumber)
                .ToList();

            // Take snapshot of original values for diff
            _snapshot.Clear();
            foreach (var vs in sheets)
            {
                var row = _table.NewRow();
                row["_Sel"] = false;
                row["_ID"]  = vs.Id.IntegerValue;

                var orig = new Dictionary<string, string>();
                foreach (var p in _activeParams)
                {
                    var val = GetVal(vs, p) ?? "";
                    row[p.DisplayName] = val;
                    orig[p.DisplayName] = val;
                }
                _snapshot[vs.Id.IntegerValue] = orig;
                _table.Rows.Add(row);
            }

            // Build grid columns
            _grid.Columns.Clear();

            // Checkbox column
            _grid.Columns.Add(new DataGridCheckBoxColumn
            {
                Header    = "✓",
                Binding   = new WpfBinding("[_Sel]") { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged },
                Width     = 30,
                IsReadOnly = false
            });

            // Data columns
            foreach (var p in _activeParams)
            {
                var col = new DataGridTextColumn
                {
                    Header     = p.DisplayName,
                    Binding    = new WpfBinding($"[{p.DisplayName}]"),
                    IsReadOnly = !p.IsEditable,
                    Width      = DataGridLength.Auto
                };
                if (!p.IsEditable) col.ElementStyle = GrayStyle();
                _grid.Columns.Add(col);
            }

            _grid.ItemsSource = _table.DefaultView;
        }

        // ── Toolbar handlers ──────────────────────────────────────────────────

        private void OnSelectAll(object s, RoutedEventArgs e)
        {
            foreach (DataRow row in _table.Rows) row["_Sel"] = true;
        }

        private void OnSelectNone(object s, RoutedEventArgs e)
        {
            foreach (DataRow row in _table.Rows) row["_Sel"] = false;
        }

        private void OnSelectParams(object s, RoutedEventArgs e)
        {
            var currentKeys = (_setCombo.SelectedItem as SheetParamSet)?.ParamKeys ?? new();
            var dlg = new ParamSelectDialog(AllParams, currentKeys);
            if (dlg.ShowDialog() != true) return;

            var custom = new SheetParamSet { Name="Custom", ParamKeys=dlg.GetSelectedKeys() };
            _userSets.RemoveAll(x => x.Name == "Custom");
            _userSets.Insert(0, custom);
            RebuildSetCombo();
            _setCombo.SelectedItem = _setCombo.Items.Cast<SheetParamSet>().FirstOrDefault(x => x.Name=="Custom");
            RefreshGrid();
        }

        private void OnSaveSet(object s, RoutedEventArgs e)
        {
            var keys = (_setCombo.SelectedItem as SheetParamSet)?.ParamKeys ?? new();
            if (keys.Count == 0) { MessageBox.Show("Select a set or parameters first."); return; }

            var dlg = new SimpleInputDialog("Save Set", "Set name:", "My Set");
            if (dlg.ShowDialog() != true || string.IsNullOrWhiteSpace(dlg.Value)) return;
            var name = dlg.Value.Trim();

            _userSets.RemoveAll(x => x.Name == name && !x.BuiltIn);
            _userSets.Add(new SheetParamSet { Name=name, ParamKeys=new(keys) });
            SaveUserSets();
            RebuildSetCombo();
            _setCombo.SelectedItem = _setCombo.Items.Cast<SheetParamSet>().FirstOrDefault(x => x.Name==name);
        }

        private void OnNewSheet(object s, RoutedEventArgs e)
        {
            var dlg = new NewSheetDialog(_doc);
            if (dlg.ShowDialog() != true) return;
            var r = dlg.GetResult();
            using var tx = new Transaction(_doc, "MCP New Sheet");
            tx.Start();
            try
            {
                var sheet = ViewSheet.Create(_doc, r.TitleBlockId);
                sheet.SheetNumber = r.SheetNumber;
                sheet.Name        = r.SheetName;
                tx.Commit();
                RefreshGrid();
                MessageBox.Show($"Sheet {r.SheetNumber} created.");
            }
            catch (Exception ex) { tx.RollBack(); MessageBox.Show($"Error: {ex.Message}"); }
        }

        // ── Export ────────────────────────────────────────────────────────────

        private void OnExport(object s, RoutedEventArgs e)
        {
            // Collect rows to export: checked rows, or all if none checked
            var allRows  = _table.Rows.Cast<DataRow>().ToList();
            var selected = allRows.Where(r => r["_Sel"] is true).ToList();
            var toExport = selected.Count > 0 ? selected : allRows;

            if (toExport.Count == 0) { MessageBox.Show("No sheets to export."); return; }

            string label = selected.Count > 0
                ? $"{selected.Count} selected sheet(s)"
                : $"all {allRows.Count} sheet(s)";

            var sfd = new SaveFileDialog
            {
                Title    = $"Export {label} to CSV",
                Filter   = "CSV files (*.csv)|*.csv",
                FileName = $"Sheets_{DateTime.Now:yyyyMMdd}.csv"
            };
            if (sfd.ShowDialog() != true) return;

            var sb = new StringBuilder();
            // Header: _ID then param columns (no _Sel, no _Type)
            var headers = new List<string> { "_ID" };
            headers.AddRange(_activeParams.Select(p => p.DisplayName));
            sb.AppendLine(string.Join(",", headers.Select(CsvEsc)));

            foreach (var row in toExport)
            {
                var vals = new List<string> { row["_ID"].ToString() };
                vals.AddRange(_activeParams.Select(p => row[p.DisplayName]?.ToString() ?? ""));
                sb.AppendLine(string.Join(",", vals.Select(CsvEsc)));
            }

            File.WriteAllText(sfd.FileName, sb.ToString(), new UTF8Encoding(true));
            MessageBox.Show($"Exported {toExport.Count} sheet(s).\n{sfd.FileName}");
        }

        // ── Import ────────────────────────────────────────────────────────────

        private void OnImport(object s, RoutedEventArgs e)
        {
            var ofd = new OpenFileDialog { Title="Select CSV", Filter="CSV files (*.csv)|*.csv" };
            if (ofd.ShowDialog() != true) return;
            try
            {
                var lines = File.ReadAllLines(ofd.FileName, Encoding.UTF8);
                if (lines.Length < 2) { MessageBox.Show("File is empty."); return; }

                var headers = ParseCsv(lines[0]);
                int idIdx   = Array.IndexOf(headers, "_ID");
                if (idIdx < 0) { MessageBox.Show("'_ID' column not found."); return; }

                int updated = 0;
                using var tx = new Transaction(_doc, "MCP Import Sheet Data");
                tx.Start();
                for (int i = 1; i < lines.Length; i++)
                {
                    if (string.IsNullOrWhiteSpace(lines[i])) continue;
                    var vals = ParseCsv(lines[i]);
                    if (!int.TryParse(vals[idIdx], out var id)) continue;
                    var elem = _doc.GetElement(new ElementId(id));
                    if (elem == null) continue;

                    for (int c = 0; c < headers.Length; c++)
                    {
                        if (c == idIdx || c >= vals.Length) continue;
                        var p = AllParams.FirstOrDefault(x => x.DisplayName==headers[c] && x.IsEditable);
                        if (p == null) continue;
                        SetVal(elem, p, vals[c]);
                        updated++;
                    }
                }
                tx.Commit();
                MessageBox.Show($"Imported {updated} value(s).");
                RefreshGrid();
            }
            catch (Exception ex) { MessageBox.Show($"Import error: {ex.Message}"); }
        }

        // ── Apply Changes (diff-based) ────────────────────────────────────────

        private void OnApply(object s, RoutedEventArgs e)
        {
            // Commit any pending edits first
            _grid.CommitEdit(DataGridEditingUnit.Row, true);

            int changedCells = 0;
            int changedSheets = 0;
            var errors = new List<string>();

            using var tx = new Transaction(_doc, "MCP Apply Sheet Changes");
            tx.Start();
            try
            {
                foreach (DataRow row in _table.Rows)
                {
                    if (!int.TryParse(row["_ID"].ToString(), out var id)) continue;
                    var elem = _doc.GetElement(new ElementId(id));
                    if (elem == null) continue;

                    if (!_snapshot.TryGetValue(id, out var orig)) continue;

                    bool sheetChanged = false;
                    foreach (var p in _activeParams.Where(x => x.IsEditable))
                    {
                        var newVal = row[p.DisplayName]?.ToString() ?? "";
                        orig.TryGetValue(p.DisplayName, out var oldVal); oldVal ??= "";

                        if (string.Equals(newVal, oldVal, StringComparison.Ordinal)) continue;

                        // Value actually changed — write to Revit
                        try
                        {
                            SetVal(elem, p, newVal);
                            orig[p.DisplayName] = newVal;   // update snapshot
                            changedCells++;
                            sheetChanged = true;
                        }
                        catch (Exception ex)
                        {
                            errors.Add($"Sheet {id} / {p.DisplayName}: {ex.Message}");
                        }
                    }
                    if (sheetChanged) changedSheets++;
                }
                tx.Commit();

                string msg = changedCells > 0
                    ? $"Applied {changedCells} change(s) across {changedSheets} sheet(s)."
                    : "No changes detected — nothing was written to Revit.";

                if (errors.Count > 0)
                    msg += $"\n\n{errors.Count} error(s):\n" + string.Join("\n", errors.Take(5));

                MessageBox.Show(msg);

                if (changedCells > 0) RefreshGrid();   // reload only if something changed
            }
            catch (Exception ex)
            {
                tx.RollBack();
                MessageBox.Show($"Error: {ex.Message}");
            }
        }

        // ── Helpers ───────────────────────────────────────────────────────────

        private void RebuildSetCombo()
        {
            var prev = (_setCombo?.SelectedItem as SheetParamSet)?.Name;
            _setCombo?.Items.Clear();
            foreach (var x in BuiltInSets) _setCombo?.Items.Add(x);
            foreach (var x in _userSets)   _setCombo?.Items.Add(x);
            if (_setCombo != null)
            {
                var restore = _setCombo.Items.Cast<SheetParamSet>().FirstOrDefault(x => x.Name==prev);
                _setCombo.SelectedItem = restore ?? _setCombo.Items[0];
            }
        }

        private static string GetVal(Element e, SheetParam p)
        {
            var param = e.get_Parameter(p.Bip);
            if (param != null) return param.AsString() ?? param.AsValueString();
            return e.LookupParameter(p.DisplayName)?.AsString();
        }

        private static void SetVal(Element e, SheetParam p, string val)
        {
            var param = e.get_Parameter(p.Bip) ?? e.LookupParameter(p.DisplayName);
            if (param == null || param.IsReadOnly) return;
            param.Set(val);
        }

        private static string CsvEsc(string s)
        {
            if (s == null) return "";
            if (s.Contains(",") || s.Contains("\"") || s.Contains("\n"))
                return "\"" + s.Replace("\"","\"\"") + "\"";
            return s;
        }

        private static string[] ParseCsv(string line)
        {
            var result = new List<string>();
            bool inQ = false;
            var cur  = new StringBuilder();
            foreach (char c in line)
            {
                if (c == '"') inQ = !inQ;
                else if (c == ',' && !inQ) { result.Add(cur.ToString()); cur.Clear(); }
                else cur.Append(c);
            }
            result.Add(cur.ToString());
            return result.ToArray();
        }

        private void LoadUserSets()
        {
            try { if (File.Exists(SetsFile)) _userSets = JsonConvert.DeserializeObject<List<SheetParamSet>>(File.ReadAllText(SetsFile)) ?? new(); }
            catch { _userSets = new(); }
        }

        private void SaveUserSets()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SetsFile)!);
            File.WriteAllText(SetsFile, JsonConvert.SerializeObject(_userSets, Formatting.Indented));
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
                Background      = (System.Windows.Media.Brush)new System.Windows.Media.BrushConverter().ConvertFrom("#FF"+hex.TrimStart('#')),
                Foreground      = WpfBrushes.White
            };
            b.Click += h;
            return b;
        }

        private static UIElement VSep() =>
            new Separator { Width=1, Height=20, Margin=new Thickness(4,0,8,0) };

        private static TextBlock Lbl(string t) =>
            new() { Text=t, VerticalAlignment=VerticalAlignment.Center, Margin=new Thickness(0,0,4,0) };

        private static Style GrayStyle()
        {
            var s = new Style(typeof(TextBlock));
            s.Setters.Add(new Setter(TextBlock.ForegroundProperty, new WpfBrush(WpfColor.FromRgb(120,120,120))));
            return s;
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Parameter select dialog (sheets only)
    // ═════════════════════════════════════════════════════════════════════════

    public class ParamSelectDialog : Window
    {
        private readonly List<(SheetParam P, CheckBox Cb)> _rows = new();

        public ParamSelectDialog(List<SheetParam> allParams, List<string> selectedKeys)
        {
            Title = "Select Parameters"; Width = 320;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;

            var root = new StackPanel { Margin = new Thickness(12) };

            root.Children.Add(new TextBlock { Text="Sheet parameters:", FontWeight=FontWeights.SemiBold, Margin=new Thickness(0,0,0,6) });
            foreach (var p in allParams.Where(x => x.ForSheets))
            {
                var cb = new CheckBox { Content=p.DisplayName, IsChecked=selectedKeys.Contains(p.Key), Margin=new Thickness(8,3,0,3) };
                _rows.Add((p,cb));
                root.Children.Add(cb);
            }

            var btnRow = new StackPanel { Orientation=Orientation.Horizontal, HorizontalAlignment=HorizontalAlignment.Right, Margin=new Thickness(0,12,0,0) };
            var ok = new Button { Content="OK", Width=70, Height=26, Margin=new Thickness(0,0,6,0) };
            ok.Click += (_,__)=>DialogResult=true;
            var cancel = new Button { Content="Cancel", Width=70, Height=26 };
            cancel.Click += (_,__)=>DialogResult=false;
            btnRow.Children.Add(ok); btnRow.Children.Add(cancel);
            root.Children.Add(btnRow);
            Content = root;
        }

        public List<string> GetSelectedKeys() =>
            _rows.Where(x => x.Cb.IsChecked==true).Select(x => x.P.Key).ToList();
    }

    // ═════════════════════════════════════════════════════════════════════════
    // New sheet dialog
    // ═════════════════════════════════════════════════════════════════════════

    public class NewSheetDialog : Window
    {
        public class Result { public string SheetNumber; public string SheetName; public ElementId TitleBlockId; }

        private WpfTextBox _numBox, _nameBox;
        private WpfComboBox _tbCombo;
        private readonly List<FamilySymbol> _titleBlocks;
        private Result _result;

        public NewSheetDialog(Document doc)
        {
            _titleBlocks = new FilteredElementCollector(doc)
                .OfCategory(BuiltInCategory.OST_TitleBlocks)
                .WhereElementIsElementType()
                .Cast<FamilySymbol>()
                .OrderBy(f => f.Family.Name).ThenBy(f => f.Name)
                .ToList();

            Title = "New Sheet"; Width = 360;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;

            var root = new StackPanel { Margin = new Thickness(12) };

            root.Children.Add(new TextBlock { Text="Sheet Number:", Margin=new Thickness(0,0,0,2) });
            _numBox  = new WpfTextBox { Height=24, Margin=new Thickness(0,0,0,8) };
            root.Children.Add(_numBox);

            root.Children.Add(new TextBlock { Text="Sheet Name:", Margin=new Thickness(0,0,0,2) });
            _nameBox = new WpfTextBox { Height=24, Margin=new Thickness(0,0,0,8) };
            root.Children.Add(_nameBox);

            root.Children.Add(new TextBlock { Text="Title Block:", Margin=new Thickness(0,0,0,2) });
            _tbCombo = new WpfComboBox { Height=26, Margin=new Thickness(0,0,0,12) };
            _tbCombo.Items.Add("(None / Placeholder)");
            foreach (var tb in _titleBlocks) _tbCombo.Items.Add($"{tb.Family.Name} : {tb.Name}");
            _tbCombo.SelectedIndex = _titleBlocks.Count > 0 ? 1 : 0;
            root.Children.Add(_tbCombo);

            var btnRow = new StackPanel { Orientation=Orientation.Horizontal, HorizontalAlignment=HorizontalAlignment.Right };
            var ok = new Button { Content="Create", Width=70, Height=26, Margin=new Thickness(0,0,6,0) };
            ok.Click += OnCreate;
            var cancel = new Button { Content="Cancel", Width=70, Height=26 };
            cancel.Click += (_,__)=>DialogResult=false;
            btnRow.Children.Add(ok); btnRow.Children.Add(cancel);
            root.Children.Add(btnRow);
            Content = root;
            _numBox.Focus();
        }

        private void OnCreate(object s, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(_numBox.Text)) { MessageBox.Show("Sheet Number is required."); return; }
            int tbIdx = _tbCombo.SelectedIndex - 1;
            _result = new Result
            {
                SheetNumber  = _numBox.Text.Trim(),
                SheetName    = _nameBox.Text.Trim(),
                TitleBlockId = tbIdx >= 0 ? _titleBlocks[tbIdx].Id : ElementId.InvalidElementId
            };
            DialogResult = true;
        }

        public Result GetResult() => _result;
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Simple text input dialog
    // ═════════════════════════════════════════════════════════════════════════

    public class SimpleInputDialog : Window
    {
        private readonly WpfTextBox _input;
        public string Value { get; private set; }

        public SimpleInputDialog(string title, string prompt, string defaultValue="")
        {
            Title = title; Width = 300;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;

            var root = new StackPanel { Margin=new Thickness(12) };
            root.Children.Add(new TextBlock { Text=prompt, Margin=new Thickness(0,0,0,6) });
            _input = new WpfTextBox { Text=defaultValue, Height=24, Margin=new Thickness(0,0,0,10) };
            root.Children.Add(_input);

            var btnRow = new StackPanel { Orientation=Orientation.Horizontal, HorizontalAlignment=HorizontalAlignment.Right };
            var ok = new Button { Content="OK", Width=70, Height=26, Margin=new Thickness(0,0,6,0) };
            ok.Click += (_,__) => { Value=_input.Text; DialogResult=true; };
            var cancel = new Button { Content="Cancel", Width=70, Height=26 };
            cancel.Click += (_,__)=>DialogResult=false;
            btnRow.Children.Add(ok); btnRow.Children.Add(cancel);
            root.Children.Add(btnRow);
            Content = root;

            Loaded += (_,__)=>{ _input.Focus(); _input.SelectAll(); };
        }
    }
}
