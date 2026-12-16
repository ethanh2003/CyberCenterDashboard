# CyberCenter Dashboard

A Windows desktop dashboard for 20 VNC workstations. It loads view-only previews in parallel, supports adjustable refresh intervals and opens a selected live feed full screen. Staff can take keyboard and mouse control of the selected workstation after confirming. The grid shows each console username and previews, with session and machine details on hover. An optional connection to the existing Access issue log can flag prior patron issues for staff.

Built with WPF on .NET 10 and a separate LibVNCClient helper. The dashboard connects to existing VNC endpoints that allow a shared connection without a password.

See [SETUP.md](SETUP.md) for publishing, configuring a local roster and running a pilot. The checked-in roster uses reserved example domains.
