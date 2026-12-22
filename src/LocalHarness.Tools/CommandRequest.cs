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
            @"<<<LOCALHARNESS_COMMAND\b(?<body>[\s\S]*?)<<<END_LOCALHARNESS_COMMAND>{2,3}",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly Regex Fields = new Regex(
            @"(?:^|\s)(?<key>id|executable|working_directory|arguments|timeout_seconds|reason)\s*:",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        public IList<CommandRequest> Parse(string assistantReply)
        {
            List<CommandRequest> requests = new List<CommandRequest>();
            if (String.IsNullOrWhiteSpace(assistantReply)) return requests;

            MatchCollection matches = Blocks.Matches(assistantReply);
            bool hasStartMarker = assistantReply.IndexOf("<<<LOCALHARNESS_COMMAND", StringComparison.OrdinalIgnoreCase) >= 0;
            if (hasStartMarker && matches.Count == 0)
                throw new FormatException("COMMAND_BLOCK_END_MARKER_NOT_FOUND");

            foreach (Match match in matches)
            {
                string body = match.Groups["body"].Value;
                MatchCollection fields = Fields.Matches(body);
                if (fields.Count == 0)
                    throw new FormatException("COMMAND_BLOCK_HAS_NO_FIELDS");

                Dictionary<string, string> values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < fields.Count; i++)
                {
                    Match field = fields[i];
                    string key = field.Groups["key"].Value.ToLowerInvariant();
                    int valueStart = field.Index + field.Length;
                    int valueEnd = i + 1 < fields.Count ? fields[i + 1].Index : body.Length;
                    string value = body.Substring(valueStart, valueEnd - valueStart).Trim();
                    value = TrimMarkdownDelimiters(value);
                    if (values.ContainsKey(key))
                        throw new FormatException("COMMAND_FIELD_DUPLICATE: " + key);
                    values.Add(key, value);
                }

                CommandRequest request = new CommandRequest();
                request.Id = GetRequired(values, "id");
                request.Executable = GetRequired(values, "executable");
                request.WorkingDirectory = GetRequired(values, "working_directory");
                request.Reason = GetRequired(values, "reason");

                string timeoutValue;
                int parsedTimeout;
                if (!values.TryGetValue("timeout_seconds", out timeoutValue) ||
                    !Int32.TryParse(timeoutValue, out parsedTimeout) ||
                    parsedTimeout < 1 || parsedTimeout > 600)
                    throw new FormatException("COMMAND_TIMEOUT_MUST_BE_1_TO_600_SECONDS");
                request.TimeoutSeconds = parsedTimeout;

                string argumentsText;
                if (values.TryGetValue("arguments", out argumentsText) &&
                    !String.IsNullOrWhiteSpace(argumentsText))
                {
                    string[] lines = argumentsText.Replace("\r\n", "\n").Replace("\r", "\n").Split('\n');
                    foreach (string rawLine in lines)
                    {
                        string line = rawLine.Trim();
                        if (line.Length == 0 || line == "`" || line == "```") continue;
                        if (line.StartsWith("- ", StringComparison.Ordinal))
                            request.Arguments.Add(Unquote(TrimMarkdownDelimiters(line.Substring(2).Trim())));
                        else if (line.StartsWith("-\t", StringComparison.Ordinal))
                            request.Arguments.Add(Unquote(TrimMarkdownDelimiters(line.Substring(2).Trim())));
                        else
                            throw new FormatException("COMMAND_ARGUMENTS_MUST_BE_LIST: " + line);
                    }
                }

                Validate(request);
                requests.Add(request);
            }
            return requests;
        }

        private static string GetRequired(IDictionary<string, string> values, string key)
        {
            string value;
            if (!values.TryGetValue(key, out value) || String.IsNullOrWhiteSpace(value))
                throw new FormatException("COMMAND_FIELD_REQUIRED: " + key);
            return Unquote(TrimMarkdownDelimiters(value.Trim()));
        }

        private static string TrimMarkdownDelimiters(string value)
        {
            string result = (value ?? String.Empty).Trim();
            while (result.Length > 0 && (result[0] == '`' || result[0] == '\'' ))
                result = result.Substring(1).TrimStart();
            while (result.Length > 0 && (result[result.Length - 1] == '`' || result[result.Length - 1] == '\'' ))
                result = result.Substring(0, result.Length - 1).TrimEnd();
            return result;
        }

        private static void Validate(CommandRequest request)
        {
            if (String.IsNullOrWhiteSpace(request.Id) || request.Id.Length > 80)
                throw new FormatException("COMMAND_ID_REQUIRED");
            if (String.IsNullOrWhiteSpace(request.Executable) || request.Executable.Length > 260 ||
                request.Executable.IndexOfAny(new[] { '\0', '\r', '\n' }) >= 0)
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
                    argument.IndexOfAny(new[] { '\0', '\r', '\n' }) >= 0)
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
