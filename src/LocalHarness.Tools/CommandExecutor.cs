using System;
using System.Diagnostics;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace LocalHarness.Tools
{
    public sealed class CommandExecutor
    {
        private const int MaxCapturedChars = 1000000;

        public async Task<CommandExecutionResult> ExecuteAsync(
            CommandRequest request,
            CancellationToken cancellationToken,
            Action<CommandOutputLine> outputCallback)
        {
            if (request == null) throw new ArgumentNullException("request");
            cancellationToken.ThrowIfCancellationRequested();

            StringBuilder stdout = new StringBuilder();
            StringBuilder stderr = new StringBuilder();
            TaskCompletionSource<bool> exited = new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously);

            Process process = new Process();
            process.StartInfo = new ProcessStartInfo
            {
                FileName = request.Executable,
                Arguments = BuildArguments(request.Arguments),
                WorkingDirectory = request.WorkingDirectory,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = true
            };
            process.EnableRaisingEvents = true;
            process.Exited += delegate { exited.TrySetResult(true); };
            process.OutputDataReceived += delegate(object sender, DataReceivedEventArgs e)
            {
                if (e.Data == null) return;
                AppendBounded(stdout, e.Data);
                if (outputCallback != null)
                {
                    try { outputCallback(new CommandOutputLine { Text = e.Data, IsStandardError = false }); }
                    catch { }
                }
            };
            process.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs e)
            {
                if (e.Data == null) return;
                AppendBounded(stderr, e.Data);
                if (outputCallback != null)
                {
                    try { outputCallback(new CommandOutputLine { Text = e.Data, IsStandardError = true }); }
                    catch { }
                }
            };

            DateTime started = DateTime.Now;
            bool timedOut = false;
            bool cancelled = false;
            using (process)
            using (CancellationTokenRegistration registration = cancellationToken.Register(delegate
            {
                TryKill(process);
            }))
            {
                if (!process.Start())
                    throw new InvalidOperationException("COMMAND_PROCESS_START_FAILED");

                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
                process.StandardInput.Close();
                if (cancellationToken.IsCancellationRequested)
                    TryKill(process);

                Task timeoutTask = Task.Delay(TimeSpan.FromSeconds(request.TimeoutSeconds));
                Task completed = await Task.WhenAny(exited.Task, timeoutTask).ConfigureAwait(false);
                if (completed != exited.Task)
                {
                    timedOut = !cancellationToken.IsCancellationRequested;
                    cancelled = cancellationToken.IsCancellationRequested;
                    TryKill(process);
                }

                await exited.Task.ConfigureAwait(false);
                process.WaitForExit();

                return new CommandExecutionResult
                {
                    ExitCode = process.ExitCode,
                    StandardOutput = stdout.ToString(),
                    StandardError = stderr.ToString(),
                    WasCancelled = cancelled,
                    TimedOut = timedOut,
                    StartedAt = started,
                    FinishedAt = DateTime.Now
                };
            }
        }

        private static void AppendBounded(StringBuilder builder, string line)
        {
            lock (builder)
            {
                if (builder.Length >= MaxCapturedChars) return;
                int remaining = MaxCapturedChars - builder.Length;
                builder.Append(line.Length > remaining ? line.Substring(0, remaining) : line);
                builder.AppendLine();
            }
        }

        private static void TryKill(Process process)
        {
            try { if (!process.HasExited) process.Kill(); }
            catch { }
        }

        private static string BuildArguments(System.Collections.Generic.IList<string> arguments)
        {
            StringBuilder result = new StringBuilder();
            if (arguments == null) return String.Empty;
            foreach (string argument in arguments)
            {
                if (result.Length > 0) result.Append(' ');
                result.Append(QuoteArgument(argument ?? String.Empty));
            }
            return result.ToString();
        }

        // Windows command-line quoting compatible with CommandLineToArgvW conventions.
        private static string QuoteArgument(string value)
        {
            if (value.Length > 0 && value.IndexOfAny(new[] { ' ', '\t', '"' }) < 0)
                return value;

            StringBuilder quoted = new StringBuilder();
            quoted.Append('"');
            int slashes = 0;
            foreach (char ch in value)
            {
                if (ch == '\\')
                {
                    slashes++;
                    continue;
                }
                if (ch == '"')
                {
                    quoted.Append('\\', slashes * 2 + 1);
                    quoted.Append('"');
                    slashes = 0;
                    continue;
                }
                if (slashes > 0)
                {
                    quoted.Append('\\', slashes);
                    slashes = 0;
                }
                quoted.Append(ch);
            }
            if (slashes > 0) quoted.Append('\\', slashes * 2);
            quoted.Append('"');
            return quoted.ToString();
        }
    }
}
