using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using System.Collections.Generic;

namespace RevitMcpAddin
{
    /// <summary>
    /// ExternalEventHandler that toggles a single link's visibility.
    /// Required for modeless window → Revit API calls.
    /// </summary>
    internal class LinkVisibilityHandler : IExternalEventHandler
    {
        public List<ElementId> LinkIds { get; set; }
        public bool            Show    { get; set; }
        public View            View    { get; set; }

        public void Execute(UIApplication app)
        {
            if (LinkIds == null || LinkIds.Count == 0 || View == null) return;
            var doc = app.ActiveUIDocument.Document;
            try
            {
                using var tx = new Transaction(doc, Show ? "Show Link" : "Hide Link");
                tx.Start();
                if (Show) View.UnhideElements(LinkIds);
                else      View.HideElements(LinkIds);
                tx.Commit();
            }
            catch { }
        }

        public string GetName() => "LinkVisibility";
    }
}
