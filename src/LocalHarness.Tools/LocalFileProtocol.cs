using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace LocalHarness.Tools
{
    public sealed class FileChangeInstruction
    {
        public string RelativePath { get; set; }
        public string Action { get; set; }
        public string Content { get; set; }
    }

    public sealed class LocalFileProtocolParser
    {
        private static readonly HashSet<string> AllowedExtensions =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                ".cs", ".csproj", ".sln", ".config", ".json", ".xml",
                ".md", ".txt", ".yml", ".yaml", ".props", ".targets",
                ".resx", ".xaml", ".sql", ".css", ".html"
            };

        private static readonly Regex Block = new Regex(
            @"<<<LOCALHARNESS_FILE\s*\r?\npath:\s*(?<path>[^\r\n]+)\r?\naction:\s*(?<action>create|replace)\s*\r?\n>>>\s*\r?\n?(?<content>.*?)\r?\n?<<<END_LOCALHARNESS_FILE>>>",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Singleline);

        public IList<FileChangeInstruction> Parse(string assistantReply, WorkspacePathPolicy policy)
        {
            if (policy == null) throw new ArgumentNullException("policy");
            var result = new List<FileChangeInstruction>();
            if (String.IsNullOrEmpty(assistantReply)) return result;

            MatchCollection matches = Block.Matches(assistantReply);
            foreach (Match match in matches)
            {
                string path = match.Groups["path"].Value.Trim();
                string action = match.Groups["action"].Value.Trim().ToLowerInvariant();
                string extension = Path.GetExtension(path);
                if (!AllowedExtensions.Contains(extension))
                    throw new InvalidOperationException("FILE_EXTENSION_NOT_ALLOWED: " + path);

                // Resolve performs traversal, rooted-path, reserved-name and length checks.
                policy.Resolve(path);
                string body = match.Groups["content"].Value;
                if (body.Length > 2 * 1024 * 1024)
                    throw new InvalidOperationException("FILE_CONTENT_TOO_LARGE: " + path);

                if (result.Any(x => String.Equals(x.RelativePath, path, StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidOperationException("DUPLICATE_FILE_INSTRUCTION: " + path);

                result.Add(new FileChangeInstruction
                {
                    RelativePath = path.Replace('\\', '/'),
                    Action = action,
                    Content = body
                });
            }
            return result;
        }
    }

    public sealed class WorkspaceChangeApplier
    {
        private readonly WorkspacePathPolicy _policy;
        private readonly string _root;

        public WorkspaceChangeApplier(string workspaceRoot, WorkspacePathPolicy policy)
        {
            _root = Path.GetFullPath(workspaceRoot);
            _policy = policy ?? throw new ArgumentNullException("policy");
        }

        public IList<string> ApplyAll(IList<FileChangeInstruction> changes)
        {
            if (changes == null) throw new ArgumentNullException("changes");
            if (changes.Count == 0) return new List<string>();

            // Validate the complete batch before changing any file.
            var targets = new List<string>();
            foreach (FileChangeInstruction change in changes)
            {
                if (change == null || String.IsNullOrWhiteSpace(change.RelativePath) ||
                    (change.Action != "create" && change.Action != "replace") || change.Content == null)
                    throw new InvalidOperationException("FILE_INSTRUCTION_INVALID");

                string target = _policy.Resolve(change.RelativePath);
                _policy.RejectReparsePoints(target);
                bool exists = File.Exists(target);
                if (change.Action == "create" && exists)
                    throw new IOException("CREATE_TARGET_ALREADY_EXISTS: " + change.RelativePath);
                if (change.Action == "replace" && !exists)
                    throw new FileNotFoundException("REPLACE_TARGET_NOT_FOUND: " + change.RelativePath);
                targets.Add(target);
            }

            string backupRoot = Path.Combine(_root, ".localharness-backups",
                DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + "_" + Guid.NewGuid().ToString("N"));
            var backups = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var created = new List<string>();
            var written = new List<string>();

            try
            {
                for (int i = 0; i < changes.Count; i++)
                {
                    FileChangeInstruction change = changes[i];
                    string target = targets[i];
                    string directory = Path.GetDirectoryName(target);
                    Directory.CreateDirectory(directory);
                    _policy.RejectReparsePoints(target);

                    if (change.Action == "replace")
                    {
                        string relativeBackup = ".localharness-backups/" +
                            Path.GetFileName(backupRoot) + "/" + change.RelativePath.Replace('\\', '/');
                        string backup = _policy.Resolve(relativeBackup);
                        Directory.CreateDirectory(Path.GetDirectoryName(backup));
                        _policy.RejectReparsePoints(backup);
                        File.Copy(target, backup, false);
                        backups[target] = backup;
                    }

                    string temp = Path.Combine(directory, ".lh-" + Guid.NewGuid().ToString("N") + ".tmp");
                    try
                    {
                        byte[] bytes = new UTF8Encoding(true).GetBytes(change.Content);
                        using (FileStream stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                        {
                            stream.Write(bytes, 0, bytes.Length);
                            stream.Flush(true);
                        }

                        if (change.Action == "create")
                        {
                            File.Move(temp, target);
                            created.Add(target);
                        }
                        else
                        {
                            File.Replace(temp, target, null);
                            written.Add(target);
                        }
                    }
                    finally
                    {
                        if (File.Exists(temp)) File.Delete(temp);
                    }
                }
            }
            catch
            {
                // Best-effort rollback of every already-written target.
                foreach (string target in created)
                {
                    try { if (File.Exists(target)) File.Delete(target); } catch { }
                }
                foreach (KeyValuePair<string, string> pair in backups)
                {
                    try
                    {
                        if (File.Exists(pair.Value))
                        {
                            string restoreTemp = pair.Key + ".lh-restore-" + Guid.NewGuid().ToString("N");
                            File.Copy(pair.Value, restoreTemp, false);
                            if (File.Exists(pair.Key)) File.Replace(restoreTemp, pair.Key, null);
                            else File.Move(restoreTemp, pair.Key);
                        }
                    }
                    catch { }
                }
                throw;
            }

            return backups.Values.ToList();
        }

        public string ReadTextForPreview(string relativePath)
        {
            string path = _policy.Resolve(relativePath);
            _policy.RejectReparsePoints(path);
            if (!File.Exists(path)) return "(新建文件)";
            FileInfo info = new FileInfo(path);
            if (info.Length > 1024 * 1024) return "(现有文件超过预览上限，应用前仍会备份)";
            return File.ReadAllText(path, Encoding.UTF8);
        }
    }
}
