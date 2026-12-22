using System;
using System.IO;
using System.Linq;

namespace LocalHarness.Tools
{
    public sealed class WorkspacePathPolicy
    {
        private readonly string _root;
        private readonly string _prefix;

        public WorkspacePathPolicy(string root)
        {
            if (String.IsNullOrWhiteSpace(root)) throw new ArgumentException("Workspace root required.");
            _root = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            _prefix = _root + Path.DirectorySeparatorChar;
            if (!Directory.Exists(_root)) Directory.CreateDirectory(_root);
        }

        public string Resolve(string relativePath)
        {
            if (String.IsNullOrWhiteSpace(relativePath) || relativePath.Length > 260)
                throw new InvalidOperationException("PATH_INVALID");
            string p = relativePath.Replace('/', '\\');
            if (p.StartsWith("\\\\", StringComparison.Ordinal) ||
                p.StartsWith("\\?\\", StringComparison.Ordinal) ||
                p.StartsWith("\\.\\", StringComparison.Ordinal) ||
                Path.IsPathRooted(p) || p.IndexOf(':') >= 0)
                throw new InvalidOperationException("PATH_ROOTED_OR_SPECIAL");

            string[] parts = p.Split('\\');
            foreach (string part in parts) ValidateSegment(part);
            string full = Path.GetFullPath(Path.Combine(_root, p.Replace('\\', Path.DirectorySeparatorChar)));
            if (!full.StartsWith(_prefix, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("PATH_OUTSIDE_WORKSPACE");
            return full;
        }

        private static void ValidateSegment(string part)
        {
            if (String.IsNullOrWhiteSpace(part) || part == "." || part == ".." ||
                part.EndsWith(".", StringComparison.Ordinal) || part.EndsWith(" ", StringComparison.Ordinal))
                throw new InvalidOperationException("PATH_SEGMENT_INVALID");
            foreach (char c in part)
                if (Char.IsControl(c) || "<>\"|?*:".IndexOf(c) >= 0)
                    throw new InvalidOperationException("PATH_CHARACTER_INVALID");
            string stem = part.Split('.')[0];
            string[] devices = { "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9" };
            if (devices.Contains(stem, StringComparer.OrdinalIgnoreCase))
                throw new InvalidOperationException("PATH_DEVICE_NAME");
        }

        public void RejectReparsePoints(string fullPath)
        {
            if (!fullPath.StartsWith(_prefix, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("PATH_OUTSIDE_WORKSPACE");
            string relative = fullPath.Substring(_prefix.Length);
            string current = _root;
            foreach (string part in relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
            {
                current = Path.Combine(current, part);
                if (!File.Exists(current) && !Directory.Exists(current)) continue;
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidOperationException("PATH_REPARSE_POINT");
            }
        }
    }
}