# CyberCenter Dashboard setup

Keep the published folder together on the staff PC. The x64 package includes the Windows desktop runtime and a view-only VNC helper. The dashboard uses the local `roster.json` in the same folder.

For a pilot, run the following command from PowerShell in the published folder. Replace the example labels with two workstation labels from the local roster.

```powershell
.\CyberCenterDashboard.exe --pilot DESK-01 DESK-02
```

All 20 entries appear in pilot mode and the dashboard connects to the two selected workstations. After verifying the pilot, run CyberCenterDashboard.exe without arguments to enable all 20 entries.

## Layout and live view

- The grid automatically switches between four and five columns as the window changes size. The header shows how many enabled workstations are ready and how many previews are refreshing. Scroll vertically when the window is too short to show every row.
- Previews start immediately with up to eight active connections. The default interval is 30 seconds. Choose 15, 30, 60 or 120 seconds to suit the network and how often staff need updates. **Refresh now** queues a capture for every enabled workstation. Captures already running finish normally. Preview connections request 16-bit color to reduce traffic. Live views use full color.
- Select an available preview to open its live feed full screen. Press **Esc** to return to a windowed live view, or **F11** to switch modes. **Back to grid** closes the live feed and requests a fresh preview. After a disconnect, **Retry** reconnects the live view.
- Each tile shows the Windows console username. Hover over a tile for session state, sign-in time, idle time, Windows build, last boot, hardware model, memory, and system-drive space. The username and checked time reflect read-only background queries run under the staff account about once a minute. **User unknown** means the console session check failed. **No user signed in** means Windows returned an empty console username.
- If the local package has an issue-log source configured, an orange outline means the current console account has a prior issue on file. The hover panel identifies the flag. The check runs when the dashboard first sees a signed-in domain account or detects a console login change during its regular polling. Signing out or switching accounts clears the outline immediately once detected.
- The workstation details require Windows Remote Management read access. Extended session information also requires Windows session query permissions. Management data is kept in memory. The dashboard works when one or both queries are unavailable.
- Live sessions start in **View only**. Use **Take control** and confirm the named workstation to send keyboard and mouse input when the live image has focus. **Stop control**, **Esc**, or switching to another app returns to view-only mode. Returning to the grid or reconnecting also resets control.
- Close the window to end the dashboard's connections.

| Status | Meaning |
| --- | --- |
| Waiting | The preview has been scheduled and has yet to complete. |
| Available | The latest capture succeeded. |
| Stale | The last successful preview is more than two minutes old. The last refresh time also marks an old capture when a newer attempt has failed. |
| Unavailable | The workstation could not be reached, dropped its connection, or timed out. Its next scheduled preview will retry. |
| Unsupported | The workstation requires a VNC security mode this deployment cannot use. The dashboard connects to VNC servers that already allow access without a password. |
| Pilot paused | This workstation is outside the current pilot. |

The dashboard requests shared VNC sessions. Its helper holds images in memory and relays keyboard and mouse events only during confirmed live control. Actual input permissions come from the VNC server. The confirmation is a local safeguard and does not authenticate the operator. Clipboard and file transfers are disabled. Keep the existing VNC server configuration in place.

## Roster and pilot

Place your own `roster.json` beside the executable before launching a build made from the public source. There must be 20 entries, each with a unique label and hostname and a valid port. The example roster shows the format using reserved test domains.

1. From the staff PC, open an existing VNC viewer and leave it connected while opening and closing dashboard previews and live feeds. Confirm that the existing session stays connected. Verify that keyboard and mouse actions, pasting and resizing the dashboard cause no action while viewing. On an approved test endpoint, confirm control and verify keyboard and mouse input, then stop control and verify that viewing continues without input.
2. Launch the full roster after the pilot clears. Confirm reachability, preview cadence and that unreachable workstations leave the rest of the grid responsive. Record the result for each entry.

## Optional patron issue flags

Keep this feature on authorized staff PCs. To enable it, put an issue-log.json file beside the executable with these keys:

| Key | Value |
| --- | --- |
| accessFrontend | Full path to the existing Access staff frontend that links IssueLog |
| issueDatabase | Full path to the Access database containing IssueLog |
| accountDomain | Windows account domain prefix whose usernames correspond to patron account IDs |

The packaged lab configuration contains paths and the domain, with no credentials. The helper uses the existing Access link and opens the shared databases directly in non-exclusive, read-only mode. It uses one short-lived connection to query only whether an issue exists for each account in the batch. Access may use its normal shared lock file. The helper uses the 64-bit Access database engine already available on the staff PC. An unavailable lookup leaves the status unknown and retries on the next polling cycle. A sign-in must be observed in a polling cycle to trigger a check.

## Build and verify

Use the .NET 10 SDK, CMake 3.31 and an x64 MinGW-w64 toolchain on a development machine. Put CMake and MinGW on PATH and run `Publish.ps1` from the source folder. The build downloads LibVNCServer 0.9.15 if a local archive is unavailable and checks the pinned SHA-256.

Build the Verification project into a separate output folder, copy the published CyberCenterVnc.exe beside Verification.dll and run `dotnet Verification.dll`. The loopback fixture covers split frames, color and aspect ratio, live updates, shared session requests, ignored incoming clipboard text, control gating and key release, unsupported security, timeout cleanup and recovery.
