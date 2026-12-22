# LocalHarness

LocalHarness is a Windows Forms desktop application that connects to a locally running Microsoft Edge Chromium instance through the Chrome DevTools Protocol (CDP).

## Requirements

- Windows
- Visual Studio 2022
- .NET Framework 4.8 Developer Pack
- C# language version 7.3
- Microsoft Edge (Chromium)

## Open and build

Open `LocalHarness.sln` in Visual Studio 2022, select **Release** or **Debug**, and build the solution.

The Windows application project is `src/LocalHarness.Windows/LocalHarness.Windows.csproj`.

## Current features

- Discover and connect to an existing local Edge CDP session at `127.0.0.1:9222`.
- Read the current ChatGPT page title, URL, and latest assistant response.
- Enter a task in the desktop app and submit it through the connected ChatGPT page.
- Wait for the assistant response, preserve code fences, and save the result under the LocalHarness workspace's `ChatGPT` folder.
- Parse `LOCALHARNESS_FILE` blocks from a response and preview current/proposed file contents.
- Apply `create` and `replace` operations only after explicit confirmation. Existing files are backed up under `.localharness-backups`; a failed batch attempts rollback.
- Browse workspace folders, preview approved text-file types, and search file names or text contents with bounded traversal.
- Add session-only quick-access favorites for workspace directories, with duplicate prevention and safe handling of stale entries.
- Inspect Git repository status, changed-file diffs, recent commits, and branches using the system-installed `git.exe`; V1.2 Git integration is read-only.
- Create workspace folders; rename files/folders; move multiple files with a destination preview and best-effort rollback. Copy multiple selected files with a destination preview, no-overwrite preflight, temporary-file staging, and explicit partial-completion reporting.
- Delete selected files to the Windows Recycle Bin only after a batch preview and explicit confirmation; folders are excluded from batch deletion.
- Search by filename or text with an optional extension filter; content matches show the first matching line and a shortened context excerpt, and selecting a result jumps the read-only preview to that line. Text previews detect BOM-based encodings and apply lightweight syntax coloring for common source formats.
- Browse `.localharness-backups` snapshots and restore approved text-file backups after confirmation; an existing target is backed up before restoration.
- Show line numbers in both side-by-side Diff panes.

## File change protocol

A response may include one or more blocks in this format:

```text
<<<LOCALHARNESS_FILE
path: src/Example.cs
action: replace
>>>
完整文件源码
<<<END_LOCALHARNESS_FILE>>>
```

Only text files with approved extensions are accepted. Paths are resolved inside the workspace and checked for traversal and reparse-point escapes. Deletion, shell commands, scripts, and generated executables are not automatically run or applied.

## Edge startup

The desktop toolbar provides **一键启动 Edge**. Workspace, Edge user-data, and log-directory configuration are grouped under **设置**.

- Browser executable: `C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe`
- Default dedicated user-data directory: `%LOCALAPPDATA%\LocalHarness\ChromeProfile` (for the default Windows account path, `C:\Users\asc\AppData\Local\LocalHarness\ChromeProfile`).
- A custom user-data directory can be selected and is saved in `%LOCALAPPDATA%\LocalHarness\edge-profile.path`.
- Startup opens ChatGPT and enables the CDP endpoint on `127.0.0.1:9222`. Sign in normally in the opened browser profile.

The dedicated profile keeps this automation session separate from the user's normal Edge profile. The app does not copy cookies or credentials from another browser profile.

## Application logs

- Open **设置 → 日志保存目录** to choose where the application writes its text logs.
- Default directory: `%LOCALAPPDATA%\LocalHarness\Logs`.
- Logs are appended to a daily file named `LocalHarness-yyyyMMdd.log` using UTF-8 without a BOM.
- The selected directory is saved in `%LOCALAPPDATA%\LocalHarness\log-directory.path` and remains in effect after restarting the app.
- Changing the directory does not move or delete existing log files. **清空日志** clears only the on-screen log view; it does not delete the disk log.
- If disk logging fails, the app keeps displaying messages in the on-screen log and reports the write failure there.

## Task templates

- Open **任务模板** from the main toolbar to save, edit, delete, import, export, and reuse task text.
- Templates are stored as XML in `%LOCALAPPDATA%\\LocalHarness\\task-templates.xml`; up to 100 templates are supported, with each task limited to 50,000 characters.
- Export writes the current template collection to an XML file. Import validates the file before changing the collection, rejects files over 5 MB, skips case-insensitive duplicate names, and requires confirmation before merging new templates.
- Loading a template only fills the task input box. It does not send the task, run a command, or bypass command approval.

## Session auto-approval levels

- Open **自动审批策略** to independently enable L0 (read-only queries), L1 (workspace build/test and Git staging), L2 (workspace cleanup/restore), and L3 (ordinary Git queries/staging and .NET build/test under non-protected directories in the current user's profile) for the current application session.
- All levels are disabled by default and reset when LocalHarness exits. Commands are auto-approved only when a local allowlist matches the Git/.NET executable type, argument pattern, real working directory, target paths, and enabled risk level; tool installation location is not used as an approval boundary.
- L0-L2 remain workspace-scoped. L3 is limited to the current user's profile and rejects AppData, credential/key stores, reparse points, the profile root itself, other users' profiles, and system/program locations.
- Unknown executables, shell/script hosts, Git clean/restore outside the workspace, .NET clean outside the workspace, system configuration, registry changes, installation/download, privilege elevation, and security-protection changes are never auto-approved by these levels.
- L1/L3 build/test commands may execute project-defined build targets. L2 cleanup/restore commands may remove uncommitted workspace content. L3 does not turn the command runner into a general-purpose shell or an OS sandbox.
- Every automatic approval is recorded in **命令历史** with its level and matched-rule reason. Commands that do not match a rule continue to require individual approval.

## Command history

- Open **命令历史** from the main toolbar to review command requests handled during the current application session.
- Search by command ID, executable, working directory, arguments, approval status, failure text, or captured stdout/stderr.
- Inspect each record's approval status, exit code, duration, timeout/cancellation state, and captured output.
- Copy the command request details or the full selected record. Arguments are displayed separately and are not presented as a shell command line.
- History is session-only and is cleared when LocalHarness exits. It is capped at the latest 100 records, with captured stdout/stderr limited per record to bound memory use.
- Viewing or copying history never re-executes a command and does not change the existing approval workflow.

## Safety

- The app does not extract cookies, passwords, or other login credentials.
- Task sending is initiated by a user click and uses the visible ChatGPT composer.
- It does not bypass sign-in, CAPTCHA, or security confirmations.
- File changes require a review and confirmation step; generated code is never executed automatically.

## Projects

| Project | Purpose |
| --- | --- |
| LocalHarness.Windows | WinForms application and entry point |
| LocalHarness.Browser | Edge CDP discovery and browser communication |
| LocalHarness.Core | Shared contracts, protocol and task state |
| LocalHarness.Persistence | Persistence initialization |
| LocalHarness.Tools | Workspace path policy, file protocol and guarded file application |

## Continuous integration

GitHub Actions builds the solution on Windows Server 2022 with MSBuild and uploads the Release output as a build artifact.

## V1.3 safety notes

- File and folder operations remain confined to the configured workspace and reject reparse-point paths.
- Batch move validates every target before starting and attempts to move already-processed files back if a later move fails.
- Batch deletion is limited to files and uses the Windows Recycle Bin; it does not recursively delete folders.
- Backup restoration is limited to approved text extensions and files up to 2 MB. Existing target content is copied to a new backup batch before replacement.

V1.3 manual validation cases are documented in `docs/V1.3-TEST-PLAN.md`.
