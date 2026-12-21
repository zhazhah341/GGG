# LocalHarness

LocalHarness is a Windows Forms application for connecting to a locally running Microsoft Edge Chromium instance through the Chrome DevTools Protocol (CDP).

## Requirements

- Windows
- Visual Studio 2022
- .NET Framework 4.8 Developer Pack
- C# language version 7.3
- Microsoft Edge (Chromium)

## Open the solution

Open `LocalHarness.sln` in Visual Studio 2022. Select **Release** or **Debug**, then build the solution.

The Windows application project is `src/LocalHarness.Windows/LocalHarness.Windows.csproj`.

## Projects

| Project | Purpose |
| --- | --- |
| LocalHarness.Windows | WinForms application and entry point |
| LocalHarness.Browser | Edge CDP discovery and browser communication |
| LocalHarness.Core | Shared contracts, protocol and task state |
| LocalHarness.Persistence | Persistence initialization |
| LocalHarness.Tools | Workspace path policy, file protocol parser and guarded file updates |

## Safety notes

- The application connects to a browser instance explicitly started with a local CDP debugging port.
- It does not implement credential or cookie extraction.
- Review generated file changes before applying them.
- Do not run untrusted generated scripts or executables.

## Build

The GitHub Actions workflow builds the solution on a Windows runner and uploads the Release output as an artifact.

## Current workflow

1. Start Edge with the local debugging endpoint enabled, for example:

   `msedge.exe --remote-debugging-port=9222 --user-data-dir="%LOCALAPPDATA%\\LocalHarness\\EdgeProfile" https://chatgpt.com/`

2. Sign in to ChatGPT in that Edge window yourself.
3. Start LocalHarness, connect to ChatGPT, enter one task, and click **发送任务并等待回复**. The application asks for confirmation before sending.
4. When the reply contains `LOCALHARNESS_FILE` blocks, LocalHarness lists the proposed file changes in a review window. Nothing is written unless you choose **确认应用变更**.

Supported file instructions use this format:

```text
<<<LOCALHARNESS_FILE
path: src/Example.cs
action: replace
>>>
完整文件内容
<<<END_LOCALHARNESS_FILE>>>
```

Use `action: create` for a new file and `action: replace` for an existing file. Paths are relative to the LocalHarness workspace under the current user's LocalAppData folder. Only selected source/config/document extensions are accepted. Replaced files are backed up under `.localharness-backups`. Deletion instructions are not applied.

The app does not bypass sign-in, CAPTCHA, or security prompts, and it does not execute generated code, scripts, or commands.
