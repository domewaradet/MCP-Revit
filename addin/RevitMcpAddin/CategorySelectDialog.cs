using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RevitMcpAddin
{
    // ── Data models ───────────────────────────────────────────────────────────

    public class TagFamilyItem
    {
        public string Name       { get; set; }
        public int    Id         { get; set; }   // ElementId.IntegerValue
        public override string ToString() => Name;
    }

    public class CategoryItem
    {
        public string              Name              { get; set; }
        public int                 Count             { get; set; }
        public bool                IsChecked         { get; set; }
        /// <summary>False when no elements exist in view → row is greyed out.</summary>
        public bool                IsEnabled         { get; set; } = true;
        public List<TagFamilyItem> TagFamilies       { get; set; } = new();
        public TagFamilyItem       SelectedTagFamily { get; set; }
        public string              Display           => Count > 0
                                                        ? $"{Name}  ({Count})"
                                                        : $"{Name}  (not in view)";
    }

    public class TagDialogResult
    {
        public bool              Confirmed   { get; set; }
        public List<CategoryItem> Categories { get; set; } = new();
        public double            OffsetMm    { get; set; } = 500;
        public bool              HasLeader   { get; set; } = false;
    }

    // ── Dialog ────────────────────────────────────────────────────────────────

    public class CategorySelectDialog : Window
    {
        private readonly List<CategoryItem> _items;

        // Per-row UI controls
        private readonly List<CheckBox>  _checks = new();
        private readonly List<ComboBox>  _combos = new();

        private TextBox  _offsetBox;
        private CheckBox _leaderBox;
        private TagDialogResult _result;

        // colours
        private static readonly SolidColorBrush ColBg       = new(Color.FromRgb(245, 246, 248));
        private static readonly SolidColorBrush ColAccent   = new(Color.FromRgb(0, 120, 215));
        private static readonly SolidColorBrush ColRow      = new(Color.FromRgb(255, 255, 255));
        private static readonly SolidColorBrush ColRowAlt   = new(Color.FromRgb(240, 242, 245));
        private static readonly SolidColorBrush ColDisabled = new(Color.FromRgb(160, 160, 160));

        public CategorySelectDialog(List<CategoryItem> items)
        {
            _items = items;

            Title                 = "Tag All — Select Categories";
            Width                 = 480;
            SizeToContent         = SizeToContent.Height;
            ResizeMode            = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background            = ColBg;

            var root = new StackPanel { Margin = new Thickness(16) };

            // ── Title ─────────────────────────────────────────────────────
            root.Children.Add(new TextBlock
            {
                Text       = "Select categories and tag families:",
                FontWeight = FontWeights.SemiBold,
                FontSize   = 13,
                Margin     = new Thickness(0, 0, 0, 10)
            });

            // ── Column headers ────────────────────────────────────────────
            var header = MakeRow(null, isHeader: true);
            root.Children.Add(header);

            // ── Category rows ─────────────────────────────────────────────
            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                var row  = MakeRow(item, isHeader: false, altRow: i % 2 == 1);
                root.Children.Add(row);
            }

            // ── Separator ─────────────────────────────────────────────────
            root.Children.Add(new Separator { Margin = new Thickness(0, 12, 0, 10) });

            // ── Options ───────────────────────────────────────────────────
            var optGrid = new Grid { Margin = new Thickness(0, 0, 0, 12) };
            optGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(140) });
            optGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
            optGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var lblOffset = new TextBlock
            {
                Text              = "Tag offset (mm):",
                VerticalAlignment = VerticalAlignment.Center,
                FontSize          = 12
            };
            Grid.SetColumn(lblOffset, 0);

            _offsetBox = new TextBox
            {
                Text    = "500",
                FontSize = 12,
                Padding = new Thickness(4, 2, 4, 2)
            };
            Grid.SetColumn(_offsetBox, 1);

            _leaderBox = new CheckBox
            {
                Content           = "Show leader line",
                IsChecked         = false,
                FontSize          = 12,
                VerticalAlignment = VerticalAlignment.Center,
                Margin            = new Thickness(16, 0, 0, 0)
            };
            Grid.SetColumn(_leaderBox, 2);

            optGrid.Children.Add(lblOffset);
            optGrid.Children.Add(_offsetBox);
            optGrid.Children.Add(_leaderBox);
            root.Children.Add(optGrid);

            // ── Buttons ───────────────────────────────────────────────────
            var btnRow = new StackPanel
            {
                Orientation         = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right
            };

            var btnAll = new Button
            {
                Content  = "Select All",
                Width    = 80,
                Height   = 26,
                FontSize = 11,
                Margin   = new Thickness(0, 0, 6, 0)
            };
            btnAll.Click += (_, __) => _checks.ForEach(cb => { if (cb.IsEnabled) cb.IsChecked = true; });

            var btnNone = new Button
            {
                Content  = "None",
                Width    = 60,
                Height   = 26,
                FontSize = 11,
                Margin   = new Thickness(0, 0, 16, 0)
            };
            btnNone.Click += (_, __) => _checks.ForEach(cb => cb.IsChecked = false);

            var btnOk = new Button
            {
                Content         = "Place Tags",
                Width           = 90,
                Height          = 28,
                FontSize        = 12,
                Background      = ColAccent,
                Foreground      = Brushes.White,
                BorderThickness = new Thickness(0),
                Margin          = new Thickness(0, 0, 8, 0)
            };
            btnOk.Click += (_, __) =>
            {
                var selected = new List<CategoryItem>();
                for (int i = 0; i < _items.Count; i++)
                {
                    if (_checks[i].IsChecked == true)
                    {
                        _items[i].IsChecked         = true;
                        _items[i].SelectedTagFamily = _combos[i].SelectedItem as TagFamilyItem;
                        selected.Add(_items[i]);
                    }
                }
                _result = new TagDialogResult
                {
                    Confirmed = true,
                    Categories = selected,
                    OffsetMm   = double.TryParse(_offsetBox.Text, out double v) ? v : 500,
                    HasLeader  = _leaderBox.IsChecked == true,
                };
                DialogResult = true;
            };

            var btnCancel = new Button { Content = "Cancel", Width = 70, Height = 28, FontSize = 12 };
            btnCancel.Click += (_, __) => DialogResult = false;

            btnRow.Children.Add(btnAll);
            btnRow.Children.Add(btnNone);
            btnRow.Children.Add(btnOk);
            btnRow.Children.Add(btnCancel);
            root.Children.Add(btnRow);

            Content = root;
        }

        // ── Row builder ───────────────────────────────────────────────────────

        private UIElement MakeRow(CategoryItem item, bool isHeader, bool altRow = false)
        {
            var grid = new Grid
            {
                Background = isHeader ? ColBg : (altRow ? ColRowAlt : ColRow),
                Margin     = new Thickness(0, 0, 0, 1)
            };

            // Columns: checkbox(22) | name+count(160) | tag family combo(*)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            if (isHeader)
            {
                AddText(grid, "", 0, FontWeights.SemiBold);
                AddText(grid, "Category", 1, FontWeights.SemiBold);
                AddText(grid, "Tag Family", 2, FontWeights.SemiBold);
                return grid;
            }

            // Checkbox — disabled (greyed) when no elements in view
            var cb = new CheckBox
            {
                IsChecked         = item.IsChecked,
                IsEnabled         = item.IsEnabled,
                VerticalAlignment = VerticalAlignment.Center,
                Margin            = new Thickness(4, 4, 0, 4)
            };
            _checks.Add(cb);
            Grid.SetColumn(cb, 0);
            grid.Children.Add(cb);

            // Category name + count
            var lbl = new TextBlock
            {
                Text              = item.Display,
                FontSize          = 12,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground        = item.IsEnabled ? SystemColors.ControlTextBrush : ColDisabled,
                Margin            = new Thickness(4, 4, 8, 4)
            };
            Grid.SetColumn(lbl, 1);
            grid.Children.Add(lbl);

            // Tag family combo
            var combo = new ComboBox
            {
                FontSize = 11,
                Margin   = new Thickness(0, 3, 8, 3),
                Height   = 22,
                VerticalContentAlignment = VerticalAlignment.Center
            };

            if (item.TagFamilies.Count == 0)
            {
                combo.Items.Add(new TagFamilyItem
                {
                    Name = item.IsEnabled ? "(no tag family loaded)" : "(no tag family loaded)",
                    Id   = -1
                });
                combo.IsEnabled = false;
            }
            else
            {
                combo.Items.Add(new TagFamilyItem { Name = "(auto)", Id = -1 });
                foreach (var tf in item.TagFamilies)
                    combo.Items.Add(tf);

                combo.SelectedIndex = item.SelectedTagFamily != null
                    ? item.TagFamilies.IndexOf(item.SelectedTagFamily) + 1
                    : 1;   // first real family

                // Disable combo (but keep contents visible) if no elements in view
                if (!item.IsEnabled) combo.IsEnabled = false;
            }

            _combos.Add(combo);
            Grid.SetColumn(combo, 2);
            grid.Children.Add(combo);

            return grid;
        }

        private static void AddText(Grid g, string text, int col, FontWeight weight)
        {
            var tb = new TextBlock
            {
                Text              = text,
                FontWeight        = weight,
                FontSize          = 11,
                VerticalAlignment = VerticalAlignment.Center,
                Margin            = new Thickness(4, 4, 4, 4)
            };
            Grid.SetColumn(tb, col);
            g.Children.Add(tb);
        }

        public TagDialogResult GetResult() => _result ?? new TagDialogResult { Confirmed = false };
    }
}
