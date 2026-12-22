using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace LocalHarness.Core
{
    public interface IToolHandler
    {
        Task<object> ExecuteAsync(IDictionary<string, object> arguments, CancellationToken cancellationToken);
    }

    public sealed class ToolDefinition
    {
        public string Name { get; set; }
        public string Description { get; set; }
        public string RequiredCapability { get; set; }
        public bool RequiresApproval { get; set; }
        public IToolHandler Handler { get; set; }
    }

    public sealed class ToolRegistry
    {
        private readonly Dictionary<string, ToolDefinition> _tools =
            new Dictionary<string, ToolDefinition>(StringComparer.Ordinal);
        private bool _sealed;

        public void Register(ToolDefinition definition)
        {
            if (_sealed) throw new InvalidOperationException("Registry is sealed.");
            if (definition == null || String.IsNullOrWhiteSpace(definition.Name) || definition.Handler == null)
                throw new ArgumentException("Invalid tool definition.");
            if (_tools.ContainsKey(definition.Name)) throw new InvalidOperationException("Duplicate tool: " + definition.Name);
            _tools.Add(definition.Name, definition);
        }

        public void Seal() { _sealed = true; }

        public bool TryGet(string name, out ToolDefinition definition)
        {
            return _tools.TryGetValue(name, out definition);
        }

        public IList<ToolDefinition> GetAll()
        {
            return _tools.Values.OrderBy(x => x.Name, StringComparer.Ordinal).ToList();
        }
    }
}