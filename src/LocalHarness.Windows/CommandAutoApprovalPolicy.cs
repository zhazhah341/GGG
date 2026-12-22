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

            string executable = request.Executable.Trim();
            string name;
            string executablePath;
            try
            {
                executablePath = Path.GetFullPath(executable);
                name = Path.GetFileName(executablePath).ToLowerInvariant();
            }
            catch { return denied; }
            if (name.Length == 0 || !Path.IsPathRooted(executable) ||
                !File.Exists(executablePath) || HasFileReparsePoint(executablePath) ||
                executable.IndexOfAny(new[] { '\r', '\n', '\0' }) >= 0)
            {
                denied.Reason = "自动审批要求可验证的绝对可执行文件路径";
                return denied;
            }

            bool trustedGit = name == "git.exe" && IsTrustedGitPath(executablePath);
            bool trustedDotnet = name == "dotnet.exe" && IsTrustedDotnetPath(executablePath);
            if (!trustedGit && !trustedDotnet)
            {
                denied.Reason = "可执行文件不在受信任的 Git/.NET 安装目录";
                return denied;
            }

            // L0：只允许固定查询子命令；拒绝解释器、脚本宿主及任意 shell。
            if (trustedGit)
            {
                if (IsGitReadOnly(request.Arguments))
                    return Allow(CommandRiskLevel.L0, "Git 只读查询子命令白名单");
                if (IsGitAdd(request.Arguments))
                    return Allow(CommandRiskLevel.L1, "Git 暂存操作；工作目录位于工作区内");
                if (IsGitCleanOrRestore(request.Arguments))
                    return Allow(CommandRiskLevel.L2, "Git 清理或工作区恢复操作；目标范围限定在工作区");
            }

            if (trustedDotnet)
            {
                IList<string> args = request.Arguments ?? new List<string>();
                if (args.Count == 1 &&
                    (Eq(args[0], "--info") || Eq(args[0], "--list-sdks") || Eq(args[0], "--list-runtimes")))
                    return Allow(CommandRiskLevel.L0, ".NET 环境信息只读查询");
                if (args.Count > 0 && (Eq(args[0], "build") || Eq(args[0], "test")) &&
                    !ContainsRiskyDotnetSwitch(args))
                    return Allow(CommandRiskLevel.L1, ".NET build/test；仅在工作区内执行（项目构建目标仍可能运行项目代码）");
                if (args.Count > 0 && Eq(args[0], "clean") && !ContainsRiskyDotnetSwitch(args))
                    return Allow(CommandRiskLevel.L2, ".NET clean；清理工作区项目构建产物");
            }

            denied.Reason = "可执行文件、参数模式或风险级别未命中白名单；脚本宿主和未知命令必须人工审批";
            return denied;
        }

        private static CommandAutoApprovalDecision Allow(CommandRiskLevel level, string reason)
        {
            return new CommandAutoApprovalDecision { Level = level, IsEligible = true, Reason = reason };
        }

        private static bool IsGitReadOnly(IList<string> args)
        {
            if (args == null || args.Count == 0) return false;
            string sub = args[0].ToLowerInvariant();
            if (sub == "status" || sub == "diff" || sub == "log" || sub == "show")
                return !args.Any(IsGitOptionWithValueThatCouldExecute) &&
                    !args.Any(a => a == "--ext-diff" || a == "--textconv" || a == "--output" || a == "--no-index") &&
                    args.Skip(1).Where(a => !a.StartsWith("-", StringComparison.Ordinal) && a != "--")
                        .All(IsSafeWorkspacePathArgument);
            if (sub == "branch")
                return args.Skip(1).All(a => a == "--show-current" || a == "-v" || a == "-vv" || a == "--list" || a == "--no-color");
            return false;
        }

        private static bool IsGitAdd(IList<string> args)
        {
            if (args == null || args.Count < 2 || !Eq(args[0], "add")) return false;
            if (args.Any(a => a == "--force" || a == "-f" || a == "--intent-to-add")) return false;
            return args.Skip(1).All(IsSafeWorkspacePathArgument);
        }

        private static bool IsGitCleanOrRestore(IList<string> args)
        {
            if (args == null || args.Count < 2) return false;
            if (Eq(args[0], "clean"))
                return args.Skip(1).All(a => a == "-f" || a == "-fd" || a == "-df" || a == "-n" || a == "-x" || a == "-X" || a == "--" || IsSafeWorkspacePathArgument(a))
                    && args.Any(a => a == "-f" || a == "-fd" || a == "-df");
            if (Eq(args[0], "restore"))
            {
                int separator = -1;
                for (int i = 1; i < args.Count; i++) if (args[i] == "--") { separator = i; break; }
                return separator >= 0 && args.Take(separator).Any(a => a == "--worktree") &&
                    !args.Take(separator).Any(a => a == "--staged") &&
                    args.Skip(separator + 1).Count() > 0 &&
                    args.Skip(separator + 1).All(IsSafeWorkspacePathArgument);
            }
            return false;
        }

        private static bool IsSafeWorkspacePathArgument(string value)
        {
            if (String.IsNullOrWhiteSpace(value)) return false;
            if (value.StartsWith("-", StringComparison.Ordinal)) return false;
            if (Path.IsPathRooted(value)) return false;
            string normalized = value.Replace('/', '\\');
            return !normalized.Split('\\').Any(part => part == "..") &&
                normalized.IndexOfAny(new[] { '\r', '\n', '\0' }) < 0;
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


        private static bool HasFileReparsePoint(string path)
        {
            try { return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0; }
            catch { return true; }
        }

        private static bool IsTrustedGitPath(string path)
        {
            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            return IsUnderInstall(path, Path.Combine(pf, "Git", "cmd")) ||
                IsUnderInstall(path, Path.Combine(pf, "Git", "bin")) ||
                IsUnderInstall(path, Path.Combine(pf86, "Git", "cmd")) ||
                IsUnderInstall(path, Path.Combine(pf86, "Git", "bin"));
        }

        private static bool IsTrustedDotnetPath(string path)
        {
            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            return IsUnderInstall(path, Path.Combine(pf, "dotnet")) ||
                IsUnderInstall(path, Path.Combine(pf86, "dotnet"));
        }

        private static bool IsUnderInstall(string path, string directory)
        {
            if (String.IsNullOrWhiteSpace(directory)) return false;
            try
            {
                string root = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string full = Path.GetFullPath(path);
                return full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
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