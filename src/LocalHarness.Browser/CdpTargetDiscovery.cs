using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace LocalHarness.Browser
{
    public sealed class CdpTargetDiscovery
    {
        private readonly HttpClient _http;

        public CdpTargetDiscovery()
        {
            _http = new HttpClient();
            _http.Timeout = TimeSpan.FromSeconds(5);
        }

        public async Task<IList<CdpTarget>> FindChatGptPagesAsync(CancellationToken cancellationToken)
        {
            string json = await _http.GetStringAsync("http://127.0.0.1:9222/json/list").ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();

            var serializer = new JavaScriptSerializer();
            var rows = serializer.DeserializeObject(json) as object[];
            if (rows == null)
                throw new InvalidOperationException("CDP_TARGET_LIST_INVALID");

            var targets = new List<CdpTarget>();
            foreach (var item in rows)
            {
                var row = item as Dictionary<string, object>;
                if (row == null) continue;

                string type = Get(row, "type");
                string url = Get(row, "url");
                string ws = Get(row, "webSocketDebuggerUrl");
                Uri page;

                if (!String.Equals(type, "page", StringComparison.Ordinal) ||
                    !Uri.TryCreate(url, UriKind.Absolute, out page))
                    continue;
                if (!String.Equals(page.Scheme, "https", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!String.Equals(page.Host, "chatgpt.com", StringComparison.OrdinalIgnoreCase) &&
                    !String.Equals(page.Host, "chat.openai.com", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (String.IsNullOrWhiteSpace(ws)) continue;

                CdpEndpointPolicy.ValidateWebSocketUri(ws);
                targets.Add(new CdpTarget(Get(row, "title"), url, ws));
            }

            return targets;
        }

        public async Task<CdpTarget> FindChatGptPageAsync(CancellationToken cancellationToken)
        {
            IList<CdpTarget> targets = await FindChatGptPagesAsync(cancellationToken).ConfigureAwait(false);
            if (targets.Count == 0)
                throw new InvalidOperationException("CHATGPT_PAGE_NOT_FOUND_START_EDGE_WITH_CDP");
            return targets[0];
        }

        private static string Get(Dictionary<string, object> row, string key)
        {
            object value;
            return row.TryGetValue(key, out value) && value != null
                ? Convert.ToString(value)
                : String.Empty;
        }
    }
}