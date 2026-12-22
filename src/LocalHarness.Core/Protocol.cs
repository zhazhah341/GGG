using System;
using System.Collections.Generic;

namespace LocalHarness.Core
{
    public sealed class ToolCallMessage
    {
        public string Type { get; set; }
        public string CallId { get; set; }
        public string Tool { get; set; }
        public IDictionary<string, object> Arguments { get; set; }
    }

    public sealed class TaskCompleteMessage
    {
        public string Type { get; set; }
        public string Message { get; set; }
    }

    public sealed class ProtocolException : Exception
    {
        public ProtocolException(string message) : base(message) { }
    }
}