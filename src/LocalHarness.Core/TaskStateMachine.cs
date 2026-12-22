using System;
using System.Collections.Generic;

namespace LocalHarness.Core
{
    public enum TaskStatus
    {
        Created, Running, WaitingForAi, WaitingForApproval, ExecutingTool,
        Completed, Failed, Cancelled
    }

    public sealed class TaskStateMachine
    {
        private readonly object _sync = new object();
        private TaskStatus _status = TaskStatus.Created;
        private static readonly IDictionary<TaskStatus, TaskStatus[]> Allowed =
            new Dictionary<TaskStatus, TaskStatus[]>
            {
                { TaskStatus.Created, new[] { TaskStatus.Running, TaskStatus.Failed, TaskStatus.Cancelled } },
                { TaskStatus.Running, new[] { TaskStatus.WaitingForAi, TaskStatus.Completed, TaskStatus.Failed, TaskStatus.Cancelled } },
                { TaskStatus.WaitingForAi, new[] { TaskStatus.WaitingForApproval, TaskStatus.ExecutingTool, TaskStatus.Completed, TaskStatus.Failed, TaskStatus.Cancelled } },
                { TaskStatus.WaitingForApproval, new[] { TaskStatus.ExecutingTool, TaskStatus.Failed, TaskStatus.Cancelled } },
                { TaskStatus.ExecutingTool, new[] { TaskStatus.WaitingForAi, TaskStatus.Completed, TaskStatus.Failed, TaskStatus.Cancelled } },
                { TaskStatus.Completed, new TaskStatus[0] },
                { TaskStatus.Failed, new TaskStatus[0] },
                { TaskStatus.Cancelled, new TaskStatus[0] }
            };

        public TaskStatus Current { get { lock (_sync) return _status; } }

        public void MoveTo(TaskStatus next)
        {
            lock (_sync)
            {
                TaskStatus[] allowed;
                if (!Allowed.TryGetValue(_status, out allowed) || Array.IndexOf(allowed, next) < 0)
                    throw new InvalidOperationException("Invalid task state transition: " + _status + " -> " + next);
                _status = next;
            }
        }
    }
}