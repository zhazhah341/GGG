using System;
namespace LocalHarness.Browser
{
    public sealed class CdpTarget
    {
        public string Title { get; private set; }
        public string Url { get; private set; }
        public string WebSocketDebuggerUrl { get; private set; }
        public CdpTarget(string title, string url, string webSocketDebuggerUrl)
        { Title = title ?? String.Empty; Url = url ?? String.Empty; WebSocketDebuggerUrl = webSocketDebuggerUrl ?? String.Empty; }
    }
}