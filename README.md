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
| LocalHarness.Tools | Workspace path policy and file service |

## Safety notes

- The application connects to a browser instance explicitly started with a local CDP debugging port.
- It does not implement credential or cookie extraction.
- Review generated file changes before applying them.
- Do not run untrusted generated scripts or executables.

## Build

The GitHub Actions workflow builds the solution on a Windows runner and uploads the Release output as an artifact.
