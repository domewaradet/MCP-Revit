using System;
using System.Collections.Concurrent;
using Autodesk.Revit.UI;

namespace RevitMcpAddin
{
    // Handles execution of Revit API calls on the main Revit thread via ExternalEvent
    public class RevitEventHandler : IExternalEventHandler
    {
        public static readonly ConcurrentQueue<PendingRequest> RequestQueue = new ConcurrentQueue<PendingRequest>();

        public void Execute(UIApplication app)
        {
            while (RequestQueue.TryDequeue(out var request))
            {
                try
                {
                    var result = RevitCommandRouter.Route(app, request.Method, request.Path, request.Body);
                    request.Response = result;
                    request.StatusCode = 200;
                }
                catch (Exception ex)
                {
                    request.Response = $"{{\"error\": \"{ex.Message.Replace("\"", "'")}\"}}";
                    request.StatusCode = 500;
                }
                finally
                {
                    request.ResponseReady.Set();
                }
            }
        }

        public string GetName() => "RevitMcpEventHandler";
    }
}
