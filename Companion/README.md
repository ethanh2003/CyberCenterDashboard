# Cyber Center Companion

Standalone .NET 10 WPF application for patron intake, registration, workstation administration, issue tracking and reporting. This project builds independently of Dashboard.

From this folder on Windows x64 with the .NET 10 SDK, publish with `dotnet publish -c Release -o bin/Portable` and run `bin\Portable\CyberCenterCompanion.exe --practice`. Practice requires the 64-bit Access database engine with ACE and DAO. Use Ctrl+K to search and F5 to refresh.

This public snapshot uses example server paths, workstation names, directory settings, database names and integrity checks. Live deployment requires local configuration and verification of permissions, backups, trusted file hashes and database mappings. Test using isolated copies before enabling writes. The full --check suite includes read-only site connection checks.

Restart warnings show the delay and scheduled local time for each selected computer and ask the patron to save all work. The Windows restart timer is unchanged.