using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Autodesk.Revit.UI;

namespace RevitMcpAddin
{
    public class RevitHttpServer
    {
        private readonly HttpListener _listener;
        private readonly ExternalEvent _externalEvent;
        private CancellationTokenSource _cts;

        // Folder that holds the port files the MCP server reads.
        private static readonly string PortDir =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                         "RevitMCP");

        // "port.txt" = the most-recently-started Revit (default / single-instance).
        public static readonly string PortFile = Path.Combine(PortDir, "port.txt");

        // Revit version number e.g. "2024" — set by App before Start().
        public static string Version = "";

        // Per-version file e.g. "port_2024.txt" so two versions can run side by side.
        private static string VersionedPortFile =>
            string.IsNullOrEmpty(Version) ? null : Path.Combine(PortDir, $"port_{Version}.txt");

        public static int Port { get; private set; } = 0;

        public RevitHttpServer(ExternalEvent externalEvent)
        {
            _externalEvent = externalEvent;
            _listener = new HttpListener();
        }

        public void Start()
        {
            // Find a free port automatically using OS assignment
            int port = FindFreePort();

            _listener.Prefixes.Add($"http://localhost:{port}/");
            _listener.Start();
            Port = port;

            // Write port so the MCP server knows where to connect.
            // port.txt        → most-recently-started Revit (default)
            // port_<ver>.txt  → this specific version (for 2 versions side by side)
            Directory.CreateDirectory(PortDir);
            File.WriteAllText(PortFile, port.ToString());
            if (VersionedPortFile != null)
                File.WriteAllText(VersionedPortFile, port.ToString());

            _cts = new CancellationTokenSource();
            Task.Run(() => ListenLoop(_cts.Token));
        }

        public void Stop()
        {
            _cts?.Cancel();
            _listener.Stop();
            // Remove port files so the MCP server knows Revit is closed
            try { File.Delete(PortFile); } catch { }
            try { if (VersionedPortFile != null) File.Delete(VersionedPortFile); } catch { }
        }

        private static int FindFreePort()
        {
            var tcp = new TcpListener(IPAddress.Loopback, 0);
            tcp.Start();
            int port = ((IPEndPoint)tcp.LocalEndpoint).Port;
            tcp.Stop();
            return port;
        }

        private async Task ListenLoop(CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                HttpListenerContext context;
                try
                {
                    context = await _listener.GetContextAsync();
                }
                catch
                {
                    break;
                }

                _ = Task.Run(() => HandleRequest(context));
            }
        }

        private void HandleRequest(HttpListenerContext context)
        {
            var req = context.Request;
            var res = context.Response;

            res.Headers.Add("Access-Control-Allow-Origin", "*");
            res.Headers.Add("Access-Control-Allow-Methods", "GET, POST, OPTIONS");
            res.Headers.Add("Access-Control-Allow-Headers", "Content-Type");
            res.ContentType = "application/json; charset=utf-8";

            if (req.HttpMethod == "OPTIONS")
            {
                res.StatusCode = 204;
                res.Close();
                return;
            }

            // /ping ตอบตรงได้เลย ไม่ต้องรอ Revit thread
            if (req.Url.AbsolutePath == "/ping")
            {
                WriteResponse(res, 200, "{\"status\":\"ok\",\"revit\":true}");
                return;
            }

            string body = null;
            if (req.HasEntityBody)
            {
                using var reader = new StreamReader(req.InputStream, req.ContentEncoding);
                body = reader.ReadToEnd();
            }

            var pending = new PendingRequest
            {
                Method = req.HttpMethod,
                Path = req.Url.AbsolutePath,
                Body = body
            };

            RevitEventHandler.RequestQueue.Enqueue(pending);
            _externalEvent.Raise();

            // Wait up to 10s for Revit to process
            if (!pending.ResponseReady.Wait(TimeSpan.FromSeconds(10)))
            {
                pending.Response = "{\"error\": \"Revit request timed out\"}";
                pending.StatusCode = 504;
            }

            WriteResponse(res, pending.StatusCode, pending.Response ?? "{}");
        }

        private static void WriteResponse(HttpListenerResponse res, int statusCode, string json)
        {
            res.StatusCode = statusCode;
            var bytes = Encoding.UTF8.GetBytes(json);
            res.ContentLength64 = bytes.Length;
            res.OutputStream.Write(bytes, 0, bytes.Length);
            res.Close();
        }
    }
}
