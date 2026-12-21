using System.Threading;
using System.Threading.Tasks;
namespace LocalHarness.Browser
{
    public static class ChatGptConnectionFactory
    {
        public static async Task<CdpPage> ConnectReadOnlyAsync(CancellationToken token)
        {
            CdpTarget target = await new CdpTargetDiscovery().FindChatGptPageAsync(token).ConfigureAwait(false);
            var client = new CdpClient();
            try { await client.ConnectAsync(CdpEndpointPolicy.ValidateWebSocketUri(target.WebSocketDebuggerUrl), token).ConfigureAwait(false); await client.SendAsync("Page.enable", null, token).ConfigureAwait(false); await client.SendAsync("Runtime.enable", null, token).ConfigureAwait(false); return new CdpPage(client); }
            catch { client.Dispose(); throw; }
        }
    }
}