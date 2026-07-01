using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WpfGrid  = System.Windows.Controls.Grid;
using WpfColor = System.Windows.Media.Color;

namespace RevitMcpAddin
{
    internal class LinkVisibilityWindow : Window
    {
        private readonly Document            _doc;
        private readonly View                _view;
        private readonly LinkVisibilityHandler _handler;
        private readonly ExternalEvent       _extEvent;

        // colours
        private static readonly SolidColorBrush BgMain   = Brush("#1E1E2E");
        private static readonly SolidColorBrush BgCard   = Brush("#2A2A3D");
        private static readonly SolidColorBrush BgHover  = Brush("#32324A");
        private static readonly SolidColorBrush Accent   = Brush("#7C6FFF");
        private static readonly SolidColorBrush TextPri  = Brush("#E8E8F0");
        private static readonly SolidColorBrush TextSec  = Brush("#8888AA");
        private static readonly SolidColorBrush Border   = Brush("#3A3A55");

        internal LinkVisibilityWindow(Document doc, View view,
            LinkVisibilityHandler handler, ExternalEvent extEvent)
        {
            _doc      = doc;
            _view     = view;
            _handler  = handler;
            _extEvent = extEvent;

            // Window chrome
            Title                 = "Link Visibility";
            Width                 = 340;
            SizeToContent         = SizeToContent.Height;
            ResizeMode            = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background            = BgMain;
            BorderBrush           = Border;
            BorderThickness       = new Thickness(1);

            var links = new FilteredElementCollector(doc)
                .OfClass(typeof(RevitLinkInstance))
                .Cast<RevitLinkInstance>()
                .OrderBy(l => LinkName(l))
                .ToList();

            var root = new StackPanel { Margin = new Thickness(16) };

            // ── Header ───────────────────────────────────────────────────────
            var header = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
            header.Children.Add(new TextBlock
            {
                Text       = "Linked Files",
                FontSize   = 15,
                FontWeight = FontWeights.SemiBold,
                Foreground = TextPri,
            });
            header.Children.Add(new TextBlock
            {
                Text       = view.Name,
                FontSize   = 11,
                Foreground = TextSec,
                Margin     = new Thickness(0, 2, 0, 0)
            });
            root.Children.Add(header);

            if (links.Count == 0)
            {
                root.Children.Add(new TextBlock
                {
                    Text       = "No linked files found in this project.",
                    Foreground = TextSec,
                    FontSize   = 12,
                    Margin     = new Thickness(0, 0, 0, 12)
                });
            }
            else
            {
                // Show All / Hide All
                var quickRow = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Margin      = new Thickness(0, 0, 0, 10)
                };
                quickRow.Children.Add(MakeQuickBtn("Show All",  () => SetAll(links, true)));
                quickRow.Children.Add(MakeQuickBtn("Hide All",  () => SetAll(links, false)));
                root.Children.Add(quickRow);

                // Link rows
                foreach (var link in links)
                    root.Children.Add(MakeLinkRow(link));
            }

            // ── Close ────────────────────────────────────────────────────────
            var closeBtn = new Button
            {
                Content             = "Close",
                Height              = 32,
                Margin              = new Thickness(0, 14, 0, 0),
                Background          = BgCard,
                Foreground          = TextPri,
                BorderBrush         = Border,
                BorderThickness     = new Thickness(1),
                Cursor              = System.Windows.Input.Cursors.Hand,
                FontSize            = 12,
            };
            closeBtn.Click += (_, __) => Close();
            root.Children.Add(closeBtn);

            Content = root;
        }

        // ── row per link ──────────────────────────────────────────────────────

        private UIElement MakeLinkRow(RevitLinkInstance link)
        {
            bool[] visible = { !link.IsHidden(_view) };

            var card = new Border
            {
                Background      = BgCard,
                CornerRadius    = new CornerRadius(6),
                BorderBrush     = Border,
                BorderThickness = new Thickness(1),
                Padding         = new Thickness(12, 8, 12, 8),
                Margin          = new Thickness(0, 0, 0, 6),
                Cursor          = System.Windows.Input.Cursors.Hand,
            };

            var row = new WpfGrid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // File name
            var label = new TextBlock
            {
                Text                = LinkName(link),
                Foreground          = TextPri,
                FontSize            = 12,
                VerticalAlignment   = VerticalAlignment.Center,
                TextTrimming        = TextTrimming.CharacterEllipsis,
            };
            WpfGrid.SetColumn(label, 0);
            row.Children.Add(label);

            // Toggle pill
            var toggle = MakeToggle(visible[0]);
            WpfGrid.SetColumn(toggle, 1);
            row.Children.Add(toggle);

            card.Child = row;

            // Click card → toggle (use local state — never call Revit API from UI thread)
            card.MouseLeftButtonUp += (_, __) =>
            {
                bool next = !visible[0];
                visible[0] = next;
                Apply(link, next);

                // update pill colour
                var pill   = (Border)toggle;
                var circle = (Border)((WpfGrid)pill.Child).Children[1];
                pill.Background = next ? Accent : Brush("#44444F");
                circle.HorizontalAlignment = next
                    ? HorizontalAlignment.Right
                    : HorizontalAlignment.Left;
            };

            // Hover effect
            card.MouseEnter += (_, __) => card.Background = BgHover;
            card.MouseLeave += (_, __) => card.Background = BgCard;

            return card;
        }

        private static Border MakeToggle(bool on)
        {
            var pill = new Border
            {
                Width           = 36,
                Height          = 20,
                CornerRadius    = new CornerRadius(10),
                Background      = on ? Accent : Brush("#44444F"),
                Padding         = new Thickness(2),
                Margin          = new Thickness(8, 0, 0, 0),
            };
            var inner = new WpfGrid();
            inner.ColumnDefinitions.Add(new ColumnDefinition());
            inner.ColumnDefinitions.Add(new ColumnDefinition());
            var circle = new Border
            {
                Width                  = 16,
                Height                 = 16,
                CornerRadius           = new CornerRadius(8),
                Background             = Brushes.White,
                HorizontalAlignment    = on ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                VerticalAlignment      = VerticalAlignment.Center,
            };
            inner.Children.Add(circle);
            pill.Child = inner;
            return pill;
        }

        private Button MakeQuickBtn(string text, Action action)
        {
            var btn = new Button
            {
                Content         = text,
                Height          = 28,
                Padding         = new Thickness(14, 0, 14, 0),
                Margin          = new Thickness(0, 0, 8, 0),
                Background      = BgCard,
                Foreground      = TextPri,
                BorderBrush     = Border,
                BorderThickness = new Thickness(1),
                FontSize        = 11,
                Cursor          = System.Windows.Input.Cursors.Hand,
            };
            btn.Click += (_, __) => action();
            return btn;
        }

        private void Apply(RevitLinkInstance link, bool show)
        {
            _handler.LinkIds = new List<ElementId> { link.Id };
            _handler.Show    = show;
            _handler.View    = _view;
            _extEvent.Raise();
        }

        private void SetAll(List<RevitLinkInstance> links, bool show)
        {
            _handler.LinkIds = links.Select(l => l.Id).ToList();
            _handler.Show    = show;
            _handler.View    = _view;
            _extEvent.Raise();
        }

        // ── utilities ─────────────────────────────────────────────────────────

        private static string LinkName(RevitLinkInstance link)
        {
            var name  = link.Name ?? link.Id.ToString();
            var colon = name.LastIndexOf(':');
            if (colon >= 0) name = name.Substring(0, colon).Trim();
            var slash = Math.Max(name.LastIndexOf('\\'), name.LastIndexOf('/'));
            if (slash >= 0) name = name.Substring(slash + 1);
            if (name.EndsWith(".rvt", StringComparison.OrdinalIgnoreCase))
                name = name.Substring(0, name.Length - 4);
            return name;
        }

        private static SolidColorBrush Brush(string hex)
        {
            hex = hex.TrimStart('#');
            byte r = Convert.ToByte(hex.Substring(0, 2), 16);
            byte g = Convert.ToByte(hex.Substring(2, 2), 16);
            byte b = Convert.ToByte(hex.Substring(4, 2), 16);
            return new SolidColorBrush(WpfColor.FromRgb(r, g, b));
        }
    }
}
