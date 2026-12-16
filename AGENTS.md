# Repository Guidelines

## Project Structure

- `Dashboard/` contains the .NET 10 WPF app. Edit `App.xaml` and `MainWindow.xaml` for UI markup, their `.xaml.cs` files for code-behind, `ViewerSession.cs` for helper integration, and `Roster.cs` for roster validation.
- `Native/` contains the C source and CMake configuration for `CyberCenterVnc.exe`, the view-only LibVNCClient helper.
- `Verification/` contains the loopback verification executable and the `PilotUi.ps1` Windows UI smoke test. `Dashboard/roster.example.json` shows the public roster format.

## Build and Run

Use Windows, PowerShell, and the .NET 10 SDK. Publishing also requires CMake 3.31 and an x64 MinGW-w64 toolchain on PATH.

- `dotnet build .\Dashboard\CyberCenterDashboard.csproj` compiles the WPF app.
- `.\Publish.ps1` builds the helper and creates the self-contained Windows x64 package in `dist/CyberCenterDashboard-win-x64/`.
- From the published folder, place a local `roster.json` beside the executable and run `.\CyberCenterDashboard.exe --pilot DESK-01 DESK-02` with two labels from that roster. See [SETUP.md](SETUP.md) for the pilot procedure.

## Coding Style

Use four-space indentation. Follow the existing file-scoped namespaces and PascalCase types and methods in C#, camelCase locals, and snake_case functions in the C helper. Match the surrounding XAML layout and keep UI names consistent with their code-behind references.

## Testing

Build with `dotnet build .\Verification\Verification.csproj -o .\out\verification`, copy the published `CyberCenterVnc.exe` beside `Verification.dll`, then run `dotnet .\out\verification\Verification.dll`. Add loopback scenarios as descriptive `Check...` methods with assertions that identify the expected behavior. For UI changes, run `.\Verification\PilotUi.ps1 -First DESK-01 -Second DESK-02` with valid pilot labels.

## Commits and Pull Requests

Follow the [commit history](https://github.com/ethanh2003/CyberCenterDashboard/commits/main/) by starting with an imperative verb and naming the change in plain language, as in “Add view-only dashboard with adjustable grid layout.” In the PR, summarize the behavior change, link the related issue when available, and report the verification you ran. Attach screenshots for visible layout changes. Keep generated build output and site-specific rosters out of commits.
