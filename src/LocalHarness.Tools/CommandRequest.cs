using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace LocalHarness.Tools
{
    public sealed class CommandRequest
    {
        public string Id { get; set; }
        public string Executable { get; set; }
        public string WorkingDirectory { get; set; }
        public IList<string> Arguments { get; set; }
        public int TimeoutSeconds { get; set; }
        public string Reason { get; set; }

        public CommandRequest()
        {
            Arguments = new List<string>();
            TimeoutSeconds = 120;
        }
    }

    public sealed class CommandExecutionResult
    {
        public int ExitCode { get; set; }
        public string StandardOutput { get; set; }
        public string StandardError { get; set; }
        public bool WasCancelled { get; set; }
        public bool TimedOut { get; set; }
        public DateTime StartedAt { get; set; }
        public DateTime FinishedAt { get; set; }
        public TimeSpan Duration { get { return FinishedAt - StartedAt; } }
    }

    public sealed class CommandOutputLine
    {
        public string Text { get; set; }
        public bool IsStandardError { get; set; }
    }

    public sealed class CommandRequestParser
    {
        private static readonly Regex Blocks = new Regex(
            @"<<<LOCALHARNESS_COMMAND\\s*\\r?\\n(?<body>.*?)\\r?\\n<<<END_LOCALHARNESS_COMMAND>>>",
            RegexOptions.Compiled | RegexOptions.Singleline | RegexOptions.IgnoreCase);

        public IList<CommandRequest> Parse(string assistantReply)
        {
            List<CommandRequest> requests = new List<CommandRequest>();
            if (String.IsNullOrEmpty(assistantReply)) return requests;

            foreach (Match match in Blocks.Matches(assistantReply))
            {
                string body = match.Groups["body"].Value;
                CommandRequest request = new CommandRequest();
                string currentSection = String.Empty;
                foreach (string rawLine in body.Replace("\\r\\n", "\\n").Replace("\\r", "\\n").Split('\\n'))
                {
                    string line = rawLine.TrimEnd();
                    if (String.IsNullOrWhiteSpace(line)) continue;

                    if (line.StartsWith("  - ", StringComparison.Ordinal) || line.StartsWith("- ", StringComparison.Ordinal))
                    {
                        if (!String.Equals(currentSection, "arguments", StringComparison.Ordinal))
                            throw new FormatException("COMMAND_ARGUMENTS_OUTSIDE_SECTION");
                        request.Arguments.Add(Unquote(line.TrimStart().Substring(1).Trim()));
                        continue;
                    }

                    int colon = line.IndexOf(':');
                    if (colon <= 0) throw new FormatException("COMMAND_FIELD_INVALID: " + line);
                    string key = line.Substring(0, colon).Trim().ToLowerInvariant();
                    string value = Unquote(line.Substring(colon + 1).Trim());
                    currentSection = key;

                    switch (key)
                    {
                        case "id": request.Id = value; break;
                        case "executable": request.Executable = value; break;
                        case "working_directory": request.WorkingDirectory = value; break;
                        case "arguments":
                            if (!String.IsNullOrEmpty(value))
                                throw new FormatException("COMMAND_ARGUMENTS_MUST_BE_LIST");
                            break;
                        case "timeout_seconds":
                            int seconds;
                            if (!Int32.TryParse(value, out seconds) || seconds < 1 || seconds > 600)
                                throw new FormatException("COMMAND_TIMEOUT_MUST_BE_1_TO_600_SECONDS");
                            request.TimeoutSeconds = seconds;
                            break;
                        case "reason": request.Reason = value; break;
                        default: throw new FormatException("COMMAND_FIELD_NOT_SUPPORTED: " + key);
                    }
                }

                Validate(request);
                requests.Add(request);
            }
            return requests;
        }

        private static void Validate(CommandRequest request)
        {
            if (String.IsNullOrWhiteSpace(request.Id) || request.Id.Length > 80)
                throw new FormatException("COMMAND_ID_REQUIRED");
            if (String.IsNullOrWhiteSpace(request.Executable) || request.Executable.Length > 260 ||
                request.Executable.IndexOfAny(new[] { '\\0', '\\r', '\\n' }) >= 0)
                throw new FormatException("COMMAND_EXECUTABLE_INVALID");
            if (String.IsNullOrWhiteSpace(request.WorkingDirectory) || request.WorkingDirectory.Length > 1024)
                throw new FormatException("COMMAND_WORKING_DIRECTORY_REQUIRED");
            if (!Directory.Exists(request.WorkingDirectory))
                throw new DirectoryNotFoundException("COMMAND_WORKING_DIRECTORY_NOT_FOUND: " + request.WorkingDirectory);
            if (request.Arguments.Count > 64)
                throw new FormatException("COMMAND_TOO_MANY_ARGUMENTS");
            foreach (string argument in request.Arguments)
            {
                if (argument == null || argument.Length > 8192 ||
                    argument.IndexOfAny(new[] { '\\0', '\\r', '\\n' }) >= 0)
                    throw new FormatException("COMMAND_ARGUMENT_INVALID");
            }
            if (String.IsNullOrWhiteSpace(request.Reason) || request.Reason.Length > 1000)
                throw new FormatException("COMMAND_REASON_REQUIRED");
        }

        private static string Unquote(string value)
        {
            if (value == null || value.Length < 2) return value ?? String.Empty;
            if ((value[0] == '"' && value[value.Length - 1] == '"') ||
                (value[0] == '\'' && value[value.Length - 1] == '\''))
                return value.Substring(1, value.Length - 2);
            return value;
        }
    }
}
