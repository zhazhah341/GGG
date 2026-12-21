using System;
using System.Threading;
using System.Threading.Tasks;

namespace LocalHarness.Core
{
    public interface IModelAdapter
    {
        string Name { get; }
        Task<bool> IsReadyAsync(CancellationToken cancellationToken);
        Task<string> SendAndWaitAsync(string message, TimeSpan timeout, CancellationToken cancellationToken);
    }

    public interface IApprovalService
    {
        Task<bool> RequestApprovalAsync(ApprovalRequest request, CancellationToken cancellationToken);
    }

    public sealed class ApprovalRequest
    {
        public string TaskId { get; set; }
        public string CallId { get; set; }
        public string ToolName { get; set; }
        public string Summary { get; set; }
        public string ArgumentsSha256 { get; set; }
    }

    public interface IAuditLogger
    {
        Task WriteAsync(string taskId, string callId, string eventName, string detail, CancellationToken cancellationToken);
    }

    public interface IPermissionService
    {
        bool HasPermission(string capability);
    }
}