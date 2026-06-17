using System.Threading;

namespace RevitMcpAddin
{
    public class PendingRequest
    {
        public string Method { get; set; }
        public string Path { get; set; }
        public string Body { get; set; }
        public string Response { get; set; }
        public int StatusCode { get; set; } = 200;
        public readonly ManualResetEventSlim ResponseReady = new ManualResetEventSlim(false);
    }
}
