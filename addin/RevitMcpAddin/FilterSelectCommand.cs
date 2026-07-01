using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace RevitMcpAddin
{
    // ═══════════════════════════════════════════════════════════════════════════
    //  Data model
    // ═══════════════════════════════════════════════════════════════════════════
    public class FilterCatItem
    {
        public long   Id        { get; set; }
        public string Name      { get; set; }
        public int    Count     { get; set; }
        public bool   IsChecked { get; set; }
        public string Display   => $"{Name}  ({Count})";
    }

    // ═══════════════════════════════════════════════════════════════════════════
    //  Selection filter — only allow chosen categories
    // ═══════════════════════════════════════════════════════════════════════════
    internal class CategoryFilter : ISelectionFilter
    {
        private readonly HashSet<long> _ids;
        public CategoryFilter(HashSet<long> ids) => _ids = ids;
        public bool AllowElement(Element e) =>
            e?.Category != null && _ids.Contains(e.Category.Id.Value);
        public bool AllowReference(Reference r, XYZ p) => false;
    }

    // ═══════════════════════════════════════════════════════════════════════════
    //  ExternalEvent handler — runs Revit API on the UI thread
    // ═══════════════════════════════════════════════════════════════════════════
    internal class FilterSelectHandler : IExternalEventHandler
    {
        public enum Mode { Refresh, Pick }
        public Mode Op = Mode.Refresh;
        public HashSet<long> Allowed = new();
        public string PromptNames = "";
        public FilterSelectPanel Panel;

        public void Execute(UIApplication app)
        {
            var uidoc = app.ActiveUIDocument;
            if (uidoc == null) return;
            var doc = uidoc.Document;

            if (Op == Mode.Refresh)
            {
                var cats = CollectCategories(doc, uidoc.ActiveView);
                Panel?.Dispatcher.Invoke(() => Panel.PopulateCategories(cats));
                return;
            }

            // Pick
            if (Allowed.Count == 0) return;
            var filter = new CategoryFilter(Allowed);
            try
            {
                var picked = uidoc.Selection.PickElementsByRectangle(filter,
                    $"Drag a window to select: {PromptNames}");
                if (picked != null && picked.Count > 0)
                    uidoc.Selection.SetElementIds(picked.Select(e => e.Id).ToList());
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException) { }
            catch { }
        }

        public static List<FilterCatItem> CollectCategories(Document doc, View view)
        {
            return new FilteredElementCollector(doc, view.Id)
                .WhereElementIsNotElementType()
                .Where(e => e.Category != null &&
                            (e.Category.CategoryType == CategoryType.Model ||
                             e.Category.CategoryType == CategoryType.Annotation))
                .GroupBy(e => e.Category.Id.Value)
                .Select(g => new FilterCatItem
                {
                    Id    = g.Key,
                    Name  = g.First().Category.Name,
                    Count = g.Count(),
                })
                .OrderBy(c => c.Name)
                .ToList();
        }

        public string GetName() => "Filter Select";
    }

    // ═══════════════════════════════════════════════════════════════════════════
    //  Command — shows / focuses the modeless panel
    // ═══════════════════════════════════════════════════════════════════════════
    [Transaction(TransactionMode.Manual)]
    public class FilterSelectCommand : IExternalCommand
    {
        private static FilterSelectPanel _panel;

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            if (_panel == null || !_panel.IsLoaded)
            {
                _panel = new FilterSelectPanel();
                _panel.Show();
                _panel.RequestRefresh();   // populate from current view
            }
            else
            {
                _panel.Activate();
                if (_panel.WindowState == WindowState.Minimized)
                    _panel.WindowState = WindowState.Normal;
                _panel.RequestRefresh();
            }
            return Result.Succeeded;
        }
    }

    // ═══════════════════════════════════════════════════════════════════════════
    //  Modeless WPF panel — stays on screen like Rotate Tools
    // ═══════════════════════════════════════════════════════════════════════════
    public class FilterSelectPanel : Window
    {
        private readonly FilterSelectHandler _handler;
        private readonly ExternalEvent _event;

        private readonly StackPanel _listPanel;
        private readonly List<(CheckBox cb, FilterCatItem item)> _rows = new();

        // Remember checked category ids across refreshes / sessions.
        private static HashSet<long> _remembered = new();

        static SolidColorBrush C(string hex) =>
            new((System.Windows.Media.Color)new ColorConverter().ConvertFrom(hex));

        static readonly SolidColorBrush
            Base     = C("#1E1E2E"),
            Mantle   = C("#181825"),
            Surface0 = C("#313244"),
            Surface1 = C("#45475A"),
            SubText  = C("#A6ADC8"),
            TextCol  = C("#CDD6F4"),
            Blue     = C("#89B4FA"),
            Overlay  = C("#6C7086");

        public FilterSelectPanel()
        {
            _handler = new FilterSelectHandler { Panel = this };
            _event   = ExternalEvent.Create(_handler);

            Title                 = "Filter Select";
            Width                 = 250;
            MaxHeight             = 680;
            SizeToContent         = SizeToContent.Height;
            ResizeMode            = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            WindowStyle           = WindowStyle.ToolWindow;
            Topmost               = true;
            ShowInTaskbar         = false;
            Background            = Base;

            var root = new StackPanel();
            Content = root;

            // Header
            var header = new Border { Background = Mantle, Padding = new Thickness(14, 10, 14, 10) };
            var hRow = new StackPanel { Orientation = Orientation.Horizontal };
            hRow.Children.Add(new TextBlock
            {
                Text = "▣", FontSize = 15, Foreground = Blue,
                Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center,
            });
            hRow.Children.Add(new TextBlock
            {
                Text = "FILTER SELECT", FontSize = 11, FontWeight = FontWeights.Bold,
                Foreground = TextCol, VerticalAlignment = VerticalAlignment.Center,
            });
            header.Child = hRow;
            root.Children.Add(header);

            // Body
            var body = new StackPanel { Margin = new Thickness(12, 10, 12, 12) };
            root.Children.Add(body);

            body.Children.Add(new TextBlock
            {
                Text = "Keep only these categories:", FontSize = 11,
                Foreground = SubText, Margin = new Thickness(0, 0, 0, 6),
            });

            // All / None / Refresh row
            var topBtns = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            topBtns.Children.Add(MiniButton("All",     (_, __) => _rows.ForEach(r => r.cb.IsChecked = true)));
            topBtns.Children.Add(MiniButton("None",    (_, __) => _rows.ForEach(r => r.cb.IsChecked = false)));
            topBtns.Children.Add(MiniButton("Refresh", (_, __) => RequestRefresh()));
            body.Children.Add(topBtns);

            // Scrollable category list
            _listPanel = new StackPanel();
            body.Children.Add(new ScrollViewer
            {
                Content                     = _listPanel,
                MaxHeight                   = 420,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Margin                      = new Thickness(0, 0, 0, 10),
            });

            // Pick button (full width, accent)
            var pick = new Border
            {
                Background          = Surface0,
                CornerRadius        = new CornerRadius(10),
                Padding             = new Thickness(12, 10, 12, 10),
                Cursor              = Cursors.Hand,
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            var pickLbl = new TextBlock
            {
                Text = "⬚  Pick by Rectangle", FontSize = 12, FontWeight = FontWeights.Medium,
                Foreground = TextCol, HorizontalAlignment = HorizontalAlignment.Center,
            };
            pick.Child = pickLbl;
            pick.MouseEnter += (_, __) => { pick.Background = Surface1; pickLbl.Foreground = Blue; };
            pick.MouseLeave += (_, __) => { pick.Background = Surface0; pickLbl.Foreground = TextCol; };
            pick.MouseLeftButtonUp += (_, __) => DoPick();
            body.Children.Add(pick);

            body.Children.Add(new TextBlock
            {
                Text = "Choose categories, then drag a window in the view.",
                FontSize = 9, Foreground = Overlay, TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0),
            });
        }

        // Rebuild the checklist for the current view (called from handler via Dispatcher).
        public void PopulateCategories(List<FilterCatItem> cats)
        {
            _listPanel.Children.Clear();
            _rows.Clear();
            foreach (var item in cats)
            {
                item.IsChecked = _remembered.Contains(item.Id);
                var cb = new CheckBox
                {
                    Content    = item.Display,
                    IsChecked  = item.IsChecked,
                    FontSize   = 12,
                    Foreground = TextCol,
                    Margin     = new Thickness(2, 3, 2, 3),
                };
                _rows.Add((cb, item));
                _listPanel.Children.Add(cb);
            }
            if (cats.Count == 0)
                _listPanel.Children.Add(new TextBlock
                {
                    Text = "(no selectable elements in view)",
                    FontSize = 11, Foreground = Overlay, Margin = new Thickness(2, 4, 2, 4),
                });
        }

        public void RequestRefresh()
        {
            _handler.Op = FilterSelectHandler.Mode.Refresh;
            _event.Raise();
        }

        private void DoPick()
        {
            var allowed = new HashSet<long>();
            var names   = new List<string>();
            foreach (var (cb, item) in _rows)
                if (cb.IsChecked == true) { allowed.Add(item.Id); names.Add(item.Name); }

            if (allowed.Count == 0)
            {
                TaskDialog.Show("Filter Select", "Tick at least one category first.");
                return;
            }
            _remembered = allowed;
            _handler.Op          = FilterSelectHandler.Mode.Pick;
            _handler.Allowed     = allowed;
            _handler.PromptNames = string.Join(", ", names);
            _event.Raise();
        }

        private UIElement MiniButton(string text, MouseButtonEventHandler onClick)
        {
            var b = new Border
            {
                Background   = Surface0,
                CornerRadius = new CornerRadius(6),
                Padding      = new Thickness(10, 4, 10, 4),
                Margin       = new Thickness(0, 0, 6, 0),
                Cursor       = Cursors.Hand,
            };
            var t = new TextBlock { Text = text, FontSize = 10, Foreground = SubText };
            b.Child = t;
            b.MouseEnter += (_, __) => { b.Background = Surface1; t.Foreground = TextCol; };
            b.MouseLeave += (_, __) => { b.Background = Surface0; t.Foreground = SubText; };
            b.MouseLeftButtonUp += onClick;
            return b;
        }

        protected override void OnClosed(EventArgs e)
        {
            base.OnClosed(e);
            try { _event.Dispose(); } catch { }
        }
    }
}
