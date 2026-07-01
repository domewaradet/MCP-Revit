using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace RevitMcpAddin
{
    [Transaction(TransactionMode.Manual)]
    public class ToggleLinkCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            var doc  = commandData.Application.ActiveUIDocument.Document;
            var view = doc.ActiveView;

            if (view.ViewType == ViewType.ProjectBrowser ||
                view.ViewType == ViewType.Schedule ||
                view.ViewType == ViewType.Undefined)
            {
                TaskDialog.Show("Link Visibility", "Please open a floor plan or section view first.");
                return Result.Cancelled;
            }

            var handler  = new LinkVisibilityHandler();
            var extEvent = ExternalEvent.Create(handler);

            // Show() = modeless — user can still interact with Revit
            new LinkVisibilityWindow(doc, view, handler, extEvent).Show();
            return Result.Succeeded;
        }
    }
}
