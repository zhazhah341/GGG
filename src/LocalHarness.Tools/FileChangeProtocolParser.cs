using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace LocalHarness.Tools
{
    public sealed class ProposedFileChange
    {
        public string RelativePath { get; set; }
        public string Action { get; set; }
        public string Content { get; set; }
    }

    public sealed class FileChangeProtocolParser
    {
        private const string StartMarker = "<<<LOCALHARNESS_FILE";
        private const string EndMarker = "<<<END_LOCALHARNESS_FILE";
        private const int MaxFiles = 50;
        private const int MaxFileChars = 2000000;
        private static readonly HashSet<string> AllowedExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".cs", ".csproj", ".sln", ".config", ".json", ".xml", ".md",
            ".txt", ".yml", ".yaml", ".props", ".targets", ".resx", ".settings",
            ".manifest", ".editorconfig", ".gitignore"
        };

        public IList<ProposedFileChange> Parse(string response, WorkspacePathPolicy pathPolicy)
        {
            if (response == null) throw new ArgumentNullException("response");
            if (pathPolicy == null) throw new ArgumentNullException("pathPolicy");

            List<ProposedFileChange> changes = new List<ProposedFileChange>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int cursor = 0;

            while (cursor < response.Length)
            {
                int start = response.IndexOf(StartMarker, cursor, StringComparison.Ordinal);
                if (start < 0) break;
                int headerEnd = response.IndexOf(">>>", start, StringComparison.Ordinal);
                if (headerEnd < 0) throw new InvalidDataException("FILE_PROTOCOL_HEADER_NOT_TERMINATED");
                int bodyStart = headerEnd + 3;
                int end = response.IndexOf(EndMarker, bodyStart, StringComparison.Ordinal);
                if (end < 0) throw new InvalidDataException("FILE_PROTOCOL_END_MARKER_MISSING");
                string header = response.Substring(start + StartMarker.Length, headerEnd - start - StartMarker.Length);
                string body = response.Substring(bodyStart, end - bodyStart);
                if (body.StartsWith("\r\n", StringComparison.Ordinal)) body = body.Substring(2);
                else if (body.StartsWith("\n", StringComparison.Ordinal)) body = body.Substring(1);
                if (body.EndsWith("\r\n", StringComparison.Ordinal)) body = body.Substring(0, body.Length - 2);
                else if (body.EndsWith("\n", StringComparison.Ordinal)) body = body.Substring(0, body.Length - 1);

                string path = null;
                string action = null;
                string[] lines = header.Replace("\r\n", "\n").Split('\n');
                foreach (string raw in lines)
                {
                    string line = raw.Trim();
                    if (line.StartsWith("path:", StringComparison.OrdinalIgnoreCase))
                        path = line.Substring(5).Trim();
                    else if (line.StartsWith("action:", StringComparison.OrdinalIgnoreCase))
                        action = line.Substring(7).Trim().ToLowerInvariant();
                }

                if (String.IsNullOrWhiteSpace(path)) throw new InvalidDataException("FILE_PROTOCOL_PATH_REQUIRED");
                if (action != "create" && action != "replace") throw new InvalidDataException("FILE_PROTOCOL_ACTION_INVALID");
                if (body.Length > MaxFileChars) throw new InvalidDataException("FILE_PROTOCOL_CONTENT_TOO_LARGE");
                string extension = Path.GetExtension(path);
                if (!AllowedExtensions.Contains(extension)) throw new InvalidDataException("FILE_PROTOCOL_EXTENSION_BLOCKED: " + extension);
                pathPolicy.Resolve(path);
                if (!seen.Add(path)) throw new InvalidDataException("FILE_PROTOCOL_DUPLICATE_PATH: " + path);
                changes.Add(new ProposedFileChange { RelativePath = path, Action = action, Content = body });
                if (changes.Count > MaxFiles) throw new InvalidDataException("FILE_PROTOCOL_TOO_MANY_FILES");
                cursor = end + EndMarker.Length;
            }

            return changes.AsReadOnly();
        }
    }
}