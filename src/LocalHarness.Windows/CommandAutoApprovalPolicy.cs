using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace LocalHarness.Windows
{
    internal enum CommandRiskLevel
    {
        None = 0,
        L0 = 1,
        L1 = 2,
        L2 = 3
    }

    internal sealed class CommandAutoApprovalDecision
    {
        public CommandRiskLevel Level { get; set; }
        public string Reason { get; set; }
        public bool IsEligible { get; set; }
    }

    internal static class CommandAutoApprovalPolicy
    {
        public static CommandAutoApprovalDecision Evaluate(
            LocalHarness.Tools.CommandRequest request, string workspace)
        {
            CommandAutoApprovalDecision denied = new CommandAutoApprovalDecision
            {
                Level = CommandRiskLevel.None,
                IsEligible = false,
                Reason = "命令不在内置自动审批白名单中"
            };
            if (request == null || String.IsNullOrWhiteSpace(workspace) ||
                String.IsNullOrWhiteSpace(request.Executable) ||
                String.IsNullOrWhiteSpace(request.WorkingDirectory))
                return denied;

            string root;
            string working;
            try
            {
                root = Path.GetFullPath(workspace).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                working = Path.GetFullPath(request.WorkingDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            }
            catch { return denied; }

            if (!IsWithin(working, root) || HasReparsePointBetween(working, root))
            {
                denied.Reason = "工作目录不在真实工作区路径内";
                return denied;
            }

            // 按可执行文件名识别命令类型，不对工具的安装位置、绝对路径或目录做白名单判断。
            // 自动审批边界由下方的命令参数模式、工作目录和目标路径检查决定。
            string executable = request.Executable.Trim();
            string name;
            try { name = Path.GetFileName(executable).ToLowerInvariant(); }
            catch { return denied; }
            if (name.Length == 0 || executable.IndexOfAny(new[] { '\r', '\n', '\0' }) >= 0)
            {
                denied.Reason = "无法识别允许的 Git/.NET 命令类型";
                return denied;
            }

            // 不限制 Git/.NET 工具的安装目录；只识别允许的工具类型，
            // 并对工作目录及命令实际指定的工作区目标路径进行边界检查。
            bool isGit = name == "git.exe";
            bool isDotnet = name == "dotnet.exe";
            if (!isGit && !isDotnet)
            {
                denied.Reason = "仅允许 Git/.NET 命令类型；其他可执行文件必须人工审批";
                return denied;
            }

            // L0：只允许固定查询子命令；拒绝解释器、脚本宿主及任意 shell。
            if (isGit)
            {
                if (IsGitReadOnly(request.Arguments, working, root))
                    return Allow(CommandRiskLevel.L0, "Git 只读查询子命令白名单");
                if (IsGitAdd(request.Arguments, working, root))
                    return Allow(CommandRiskLevel.L1, "Git 暂存操作；目标路径位于工作区内");
                if (IsGitCleanOrRestore(request.Arguments, working, root))
                    return Allow(CommandRiskLevel.L2, "Git 清理或工作区恢复操作；目标路径位于工作区内");
            }

            if (isDotnet)
            {
                IList<string> args = request.Arguments ?? new List<string>();
                if (args.Count == 1 &&
                    (Eq(args[0], "--info") || Eq(args[0], "--list-sdks") || Eq(args[0], "--list-runtimes")))
                    return Allow(CommandRiskLevel.L0, ".NET 环境信息只读查询");
                if (args.Count > 0 && (Eq(args[0], "build") || Eq(args[0], "test")) &&
                    !ContainsRiskyDotnetSwitch(args) && AreSafeDotnetTargetPaths(args, working, root))
                    return Allow(CommandRiskLevel.L1, ".NET build/test；显式项目目标须位于工作区内（项目构建目标仍可能运行项目代码）");
                if (args.Count > 0 && Eq(args[0], "clean") &&
                    !ContainsRiskyDotnetSwitch(args) && AreSafeDotnetTargetPaths(args, working, root))
                    return Allow(CommandRiskLevel.L2, ".NET clean；显式项目目标须位于工作区内");
            }

            denied.Reason = "可执行文件、参数模式或风险级别未命中白名单；脚本宿主和未知命令必须人工审批";
            return denied;
        }

        private static CommandAutoApprovalDecision Allow(CommandRiskLevel level, string reason)
        {
            return new CommandAutoApprovalDecision { Level = level, IsEligible = true, Reason = reason };
        }

        private static bool IsGitReadOnly(IList<string> args, string working, string root)
        {
            if (args == null || args.Count == 0) return false;
            string sub = args[0].ToLowerInvariant();
            if (sub == "status" || sub == "diff" || sub == "log" || sub == "show")
                return !args.Any(IsGitOptionWithValueThatCouldExecute) &&
                    !args.Any(a => a == "--ext-diff" || a == "--textconv" || a == "--output" || a == "--no-index") &&
                    args.Skip(1).Where(a => !a.StartsWith("-", StringComparison.Ordinal) && a != "--")
                        .All(a => IsSafeWorkspacePathArgument(a, working, root));
            if (sub == "branch")
                return args.Skip(1).All(a => a == "--show-current" || a == "-v" || a == "-vv" || a == "--list" || a == "--no-color");
            return false;
        }

        private static bool IsGitAdd(IList<string> args, string working, string root)
        {
            if (args == null || args.Count < 2 || !Eq(args[0], "add")) return false;
            if (args.Any(a => a == "--force" || a == "-f" || a == "--intent-to-add")) return false;
            return args.Skip(1).All(a => IsSafeWorkspacePathArgument(a, working, root));
        }

        private static bool IsGitCleanOrRestore(IList<string> args, string working, string root)
        {
            if (args == null || args.Count < 2) return false;
            if (Eq(args[0], "clean"))
                return args.Skip(1).All(a => a == "-f" || a == "-fd" || a == "-df" || a == "-n" || a == "-x" || a == "-X" || a == "--" || IsSafeWorkspacePathArgument(a, working, root))
                    && args.Any(a => a == "-f" || a == "-fd" || a == "-df");
            if (Eq(args[0], "restore"))
            {
                int separator = -1;
                for (int i = 1; i < args.Count; i++) if (args[i] == "--") { separator = i; break; }
                return separator >= 0 && args.Take(separator).Any(a => a == "--worktree") &&
                    !args.Take(separator).Any(a => a == "--staged") &&
                    args.Skip(separator + 1).Count() > 0 &&
                    args.Skip(separator + 1).All(a => IsSafeWorkspacePathArgument(a, working, root));
            }
            return false;
        }

        private static bool IsSafeWorkspacePathArgument(string value, string working, string root)
        {
            if (String.IsNullOrWhiteSpace(value) || value.StartsWith("-", StringComparison.Ordinal) ||
                value.StartsWith(":(", StringComparison.Ordinal) || Path.IsPathRooted(value))
                return false;

            string normalized = value.Replace('/', '\\');
            if (normalized.IndexOfAny(new[] { '\r', '\n', '\0' }) >= 0 ||
                normalized.Split('\\').Any(part => part == ".."))
                return false;

            try
            {
                string target = Path.GetFullPath(Path.Combine(working, normalized));
                return IsWithin(target, root) && !HasReparsePointInExistingPath(target, root);
            }
            catch { return false; }
        }

        private static bool AreSafeDotnetTargetPaths(IList<string> args, string working, string root)
        {
            for (int i = 1; i < args.Count; i++)
            {
                string arg = args[i];
                if (arg == "--project" || arg == "--solution")
                {
                    if (i + 1 >= args.Count || !IsSafeWorkspacePathArgument(args[i + 1], working, root))
                        return false;
                    i++;
                    continue;
                }

                if (arg.StartsWith("--project=", StringComparison.OrdinalIgnoreCase) ||
                    arg.StartsWith("--solution=", StringComparison.OrdinalIgnoreCase))
                {
                    int equals = arg.IndexOf('=');
                    if (!IsSafeWorkspacePathArgument(arg.Substring(equals + 1), working, root))
                        return false;
                    continue;
                }

                string extension = Path.GetExtension(arg);
                bool projectFile = Eq(extension, ".csproj") || Eq(extension, ".fsproj") ||
                    Eq(extension, ".vbproj") || Eq(extension, ".sln") ||
                    Eq(extension, ".slnx") || Eq(extension, ".dll");
                bool existingRelativeTarget = false;
                if (!arg.StartsWith("-", StringComparison.Ordinal))
                {
                    try
                    {
                        string candidate = Path.GetFullPath(Path.Combine(working, arg));
                        existingRelativeTarget = File.Exists(candidate) || Directory.Exists(candidate);
                    }
                    catch { return false; }
                }

                if ((projectFile || existingRelativeTarget) &&
                    !IsSafeWorkspacePathArgument(arg, working, root))
                    return false;
            }
            return true;
        }

        private static bool HasReparsePointInExistingPath(string path, string root)
        {
            try
            {
                string current = Path.GetFullPath(path);
                while (IsWithin(current, root))
                {
                    if (File.Exists(current) || Directory.Exists(current))
                    {
                        if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                            return true;
                    }

                    if (String.Equals(current.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                        root, StringComparison.OrdinalIgnoreCase))
                        return false;

                    current = Path.GetDirectoryName(current);
                    if (String.IsNullOrWhiteSpace(current)) return true;
                }
            }
            catch { return true; }
            return true;
        }

        private static bool ContainsRiskyDotnetSwitch(IList<string> args)
        {
            return args.Any(a => a == "--verbosity" || a == "-v" || a == "--source" ||
                a == "--configfile" || a == "--runtime" || a == "--arch" ||
                a == "--os" || a == "--property" || a == "-p" ||
                a == "--target" || a == "-t" || a == "--logger" || a == "-l" ||
                a == "--output" || a == "-o" || a == "--artifacts-path" ||
                a.StartsWith("-p:", StringComparison.OrdinalIgnoreCase) ||
                a.StartsWith("--property:", StringComparison.OrdinalIgnoreCase) ||
                Path.IsPathRooted(a) || a.Replace('/', '\\').Split('\\').Any(part => part == ".."));
        }

        private static bool IsGitOptionWithValueThatCouldExecute(string arg)
        {
            return arg == "-c" || arg == "--exec-path" || arg == "--upload-pack" ||
                arg == "--receive-pack" || arg == "--config-env";
        }


        private static bool IsWithin(string path, string root)
        {
            if (String.Equals(path, root, StringComparison.OrdinalIgnoreCase)) return true;
            return path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }

        private static bool HasReparsePointBetween(string path, string root)
        {
            try
            {
                DirectoryInfo current = new DirectoryInfo(path);
                while (current != null)
                {
                    if ((current.Attributes & FileAttributes.ReparsePoint) != 0) return true;
                    if (String.Equals(current.FullName.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                        root, StringComparison.OrdinalIgnoreCase)) return false;
                    current = current.Parent;
                }
            }
            catch { return true; }
            return true;
        }

        private static bool Eq(string left, string right)
        {
            return String.Equals(left, right, StringComparison.OrdinalIgnoreCase);
        }
    }
}