using System;
using System.Net;

namespace LocalHarness.Browser
{
    public static class CdpEndpointPolicy
    {
        public static Uri ValidateWebSocketUri(string value)
        {
            Uri uri;
            if (!Uri.TryCreate(value, UriKind.Absolute, out uri))
                throw new InvalidOperationException("CDP_WS_URI_INVALID");

            IPAddress address;
            if (!String.Equals(uri.Scheme, "ws", StringComparison.OrdinalIgnoreCase) ||
                !IPAddress.TryParse(uri.Host, out address) ||
                !IPAddress.IsLoopback(address) ||
                uri.Port != 9222 ||
                !uri.AbsolutePath.StartsWith("/devtools/page/", StringComparison.Ordinal) ||
                !String.IsNullOrEmpty(uri.Query) ||
                !String.IsNullOrEmpty(uri.Fragment))
                throw new InvalidOperationException("CDP_WS_URI_NOT_ALLOWED");

            return uri;
        }
    }
}