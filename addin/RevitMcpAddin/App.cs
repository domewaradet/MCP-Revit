using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using System;
using System.IO;
using System.Reflection;
using System.Windows.Media.Imaging;

namespace RevitMcpAddin
{
    [Transaction(TransactionMode.Manual)]
    public class App : IExternalApplication
    {
        private RevitHttpServer _server;

        public Result OnStartup(UIControlledApplication application)
        {
            var handler       = new RevitEventHandler();
            var externalEvent = ExternalEvent.Create(handler);

            _server = new RevitHttpServer(externalEvent);
            RevitHttpServer.Version = application.ControlledApplication.VersionNumber;
            try
            {
                _server.Start();
            }
            catch (Exception ex)
            {
                // Show warning but still load the addin (ribbon buttons still work)
                TaskDialog.Show("Revit MCP — Warning",
                    $"Could not start MCP bridge (ports 8765-8770 all busy).\n\n" +
                    $"Claude AI connection will not work until Revit is restarted.\n\n" +
                    $"Detail: {ex.Message}");
            }

            BuildRibbon(application);
            return Result.Succeeded;
        }

        public Result OnShutdown(UIControlledApplication application)
        {
            _server?.Stop();
            return Result.Succeeded;
        }

        // ── Ribbon ────────────────────────────────────────────────────────────

        private static void BuildRibbon(UIControlledApplication app)
        {
            string asmPath  = Assembly.GetExecutingAssembly().Location;
            string iconDir  = Path.Combine(Path.GetDirectoryName(asmPath), "Icons");

            app.CreateRibbonTab("Revit MCP");
            var panelStatus     = app.CreateRibbonPanel("Revit MCP", "MCP");
            var panelAnnotation = app.CreateRibbonPanel("Revit MCP", "Annotation");
            var panelModel      = app.CreateRibbonPanel("Revit MCP", "Model");
            var panelSheets     = app.CreateRibbonPanel("Revit MCP", "Sheets");

            // ── MCP Status ──────────────────────────────────────────────────
            var btnStatus = new PushButtonData(
                "RevitMcpStatus", "MCP\nStatus",
                asmPath, typeof(StatusCommand).FullName)
            {
                ToolTip      = $"Show Revit MCP bridge status (port {RevitHttpServer.Port})",
                LargeImage   = LoadImage(iconDir, "logo_32.png"),
                Image        = LoadImage(iconDir, "logo_16.png"),
            };

            // ── Auto Dim ────────────────────────────────────────────────────
            var btnAutoDim = new PushButtonData(
                "AutoDim", "Auto\nDim",
                asmPath, typeof(AutoDimCommand).FullName)
            {
                ToolTip    = "Dimension walls in the active view. Select walls first to dimension only those; otherwise dimensions all visible walls.",
                LargeImage = LoadImage(iconDir, "auto_dim_32.png"),
                Image      = LoadImage(iconDir, "auto_dim_16.png"),
            };

            // ── Tag All ──────────────────────────────────────────────────────
            var btnTagAll = new PushButtonData(
                "TagAll", "Tag\nAll",
                asmPath, typeof(TagAllCommand).FullName)
            {
                ToolTip    = "Tag all doors, windows, rooms and walls visible in the active view.",
                LargeImage = LoadImage(iconDir, "tag_all_32.png"),
                Image      = LoadImage(iconDir, "tag_all_16.png"),
            };

            // ── Dim Grids ────────────────────────────────────────────────────
            var btnDimGrids = new PushButtonData(
                "DimGrids", "Dim\nGrids",
                asmPath, typeof(DimGridsCommand).FullName)
            {
                ToolTip    = "Create dimension chains across all grid lines in the active view.",
                LargeImage = LoadImage(iconDir, "dim_grids_32.png"),
                Image      = LoadImage(iconDir, "dim_grids_16.png"),
            };

            // ── Tag Pipes ────────────────────────────────────────────────────
            var btnTagPipes = new PushButtonData(
                "TagPipes", "Tag\nPipes",
                asmPath, typeof(TagPipesCommand).FullName)
            {
                ToolTip    = "Place one tag per pipe run (same direction + system + size). Skips already-tagged pipes.",
                LargeImage = LoadImage(iconDir, "tag_pipes_32.png"),
                Image      = LoadImage(iconDir, "tag_pipes_16.png"),
            };

            // ── Tag Ducts ────────────────────────────────────────────────────────
            var btnTagDucts = new PushButtonData(
                "TagDucts", "Tag\nDucts",
                asmPath, typeof(TagDuctsCommand).FullName)
            {
                ToolTip    = "Place one tag per duct run (same direction + system + size). Skips already-tagged ducts.",
                LargeImage = LoadImage(iconDir, "tag_ducts_32.png"),
                Image      = LoadImage(iconDir, "tag_ducts_16.png"),
            };

            // ── Rotate 90° ───────────────────────────────────────────────────────
            var btnRotate90 = new PushButtonData(
                "Rotate90", "Rotate\n90°",
                asmPath, typeof(Rotate90Command).FullName)
            {
                ToolTip    = "Rotate selected element(s) 90° clockwise. Works on pipes, ducts, fittings, equipment, etc.",
                LargeImage = LoadImage(iconDir, "rotate90_32.png"),
                Image      = LoadImage(iconDir, "rotate90_16.png"),
            };

            // ── Align Tags ───────────────────────────────────────────────────────
            var btnAlignTags = new PushButtonData(
                "AlignTags", "Align\nTags",
                asmPath, typeof(TagAlignerCommand).FullName)
            {
                ToolTip    = "Select tags → pick alignment mode & spacing → click column position.\nArranges tags in a neat column with consistent leader angles (Birdtools-style).",
                LargeImage = LoadImage(iconDir, "tag_pipes_32.png"),
                Image      = LoadImage(iconDir, "tag_pipes_16.png"),
            };

            // -- Sheet Manager ---------------------------------------------------
            var btnSheetMgr = new PushButtonData(
                "SheetManager", "Sheet\nManager",
                asmPath, typeof(SheetManagerCommand).FullName)
            {
                ToolTip    = "View and edit sheet/view parameters, import/export to CSV, create new sheets.",
                LargeImage = LoadImage(iconDir, "auto_dim_32.png"),
                Image      = LoadImage(iconDir, "auto_dim_16.png"),
            };

            // -- Rename Views ---------------------------------------------------
            var btnRenameViews = new PushButtonData(
                "RenameViews", "Rename\nViews",
                asmPath, typeof(RenameViewsCommand).FullName)
            {
                ToolTip    = "Rename views based on the sheet they are placed on.\nSupports tokens: {SheetNumber}, {SheetName}, {ViewName}, {ViewType}",
                LargeImage = LoadImage(iconDir, "auto_dim_32.png"),
                Image      = LoadImage(iconDir, "auto_dim_16.png"),
            };

            // ── MCP panel ────────────────────────────────────────────────────
            panelStatus.AddItem(btnStatus);

            // ── Annotation panel ─────────────────────────────────────────────
            panelAnnotation.AddItem(btnAutoDim);
            panelAnnotation.AddItem(btnDimGrids);
            panelAnnotation.AddSeparator();
            panelAnnotation.AddItem(btnTagAll);
            panelAnnotation.AddItem(btnTagPipes);
            panelAnnotation.AddItem(btnTagDucts);
            panelAnnotation.AddSeparator();
            panelAnnotation.AddItem(btnAlignTags);

            // ── Re-host Tags ─────────────────────────────────────────────────────
            var btnRehostTags = new PushButtonData(
                "RehostTags", "Re-host\nTags",
                asmPath, typeof(RehostTagsCommand).FullName)
            {
                ToolTip    = "Find orphaned tags in the active view and re-host each to the nearest matching element. Confirms every tag before changing it; tags with a valid host are never touched.",
                LargeImage = LoadImage(iconDir, "tag_all_32.png"),
                Image      = LoadImage(iconDir, "tag_all_16.png"),
            };
            panelAnnotation.AddItem(btnRehostTags);

            // ── Reconnect Pipes/Ducts ────────────────────────────────────────────
            var btnReconnect = new PushButtonData(
                "Reconnect", "Reconnect\nPipes/Ducts",
                asmPath, typeof(ReconnectCommand).FullName)
            {
                ToolTip    = "Select pipes, ducts, and fittings → finds open connectors within a snap tolerance and connects them automatically.",
                LargeImage = LoadImage(iconDir, "rotate90_32.png"),
                Image      = LoadImage(iconDir, "rotate90_16.png"),
            };

            // ── Filter Select ────────────────────────────────────────────────────
            var btnFilterSelect = new PushButtonData(
                "FilterSelect", "Filter\nSelect",
                asmPath, typeof(FilterSelectCommand).FullName)
            {
                ToolTip    = "Pick which categories to keep, then drag a window — only those categories get selected. Remembers your last choice.",
                LargeImage = LoadImage(iconDir, "dim_selected_32.png"),
                Image      = LoadImage(iconDir, "dim_selected_16.png"),
            };

            // ── Toggle Link ──────────────────────────────────────────────────
            var btnToggleLink = new PushButtonData(
                "ToggleLink", "Toggle\nLink",
                asmPath, typeof(ToggleLinkCommand).FullName)
            {
                ToolTip    = "Show/hide all linked Revit files in the active view. One click to toggle.",
                LargeImage = LoadImage(iconDir, "auto_dim_32.png"),
                Image      = LoadImage(iconDir, "auto_dim_16.png"),
            };

            // ── Model panel ──────────────────────────────────────────────────
            panelModel.AddItem(btnToggleLink);
            panelModel.AddItem(btnRotate90);
            panelModel.AddItem(btnReconnect);
            panelModel.AddItem(btnFilterSelect);

            // ── Sheets panel ─────────────────────────────────────────────────
            panelSheets.AddItem(btnSheetMgr);
            panelSheets.AddItem(btnRenameViews);
        }

        private static BitmapImage LoadImage(string iconDir, string filename)
        {
            string path = Path.Combine(iconDir, filename);
            if (!File.Exists(path)) return null;
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.UriSource  = new System.Uri(path);
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.EndInit();
            return bmp;
        }
    }

    // ── Status command ────────────────────────────────────────────────────────

    [Transaction(TransactionMode.ReadOnly)]
    public class StatusCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            TaskDialog.Show("Revit MCP",
                $"MCP Bridge is running on http://localhost:{RevitHttpServer.Port}\n\n" +
                "Connect Claude Desktop to control Revit via AI.\n\n" +
                "Ribbon buttons:\n" +
                "  Auto Dim Walls  — dimension all walls in active view\n" +
                "  Dim Selected    — dimension selected walls / grids\n" +
                "  Tag All         — tag elements in active view\n" +
                "  Dim Grids       — dimension all grid lines");
            return Result.Succeeded;
        }
    }
}
