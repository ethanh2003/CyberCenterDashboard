# Reads approved roster hosts with the current Windows account. Results stay on stdout.
$ErrorActionPreference = 'Stop'
$utf8 = New-Object System.Text.UTF8Encoding($false)
[Console]::InputEncoding = $utf8
[Console]::OutputEncoding = $utf8

$hostsToQuery = ConvertFrom-Json -InputObject ([Console]::ReadLine())
if ($hostsToQuery.Count -gt 20 -or @($hostsToQuery | Where-Object {
    $_ -isnot [string] -or $_ -notmatch '^[A-Za-z0-9][A-Za-z0-9.-]{0,252}$'
}).Count -gt 0) {
    exit 1
}

$readHost = {
    param([string]$Computer)
    $ErrorActionPreference = 'Stop'

    function Read-ConsoleSession {
        $process = New-Object System.Diagnostics.Process
        $info = $process.StartInfo
        $info.FileName = Join-Path $env:SystemRoot 'System32\quser.exe'
        $info.Arguments = "/server:$Computer"
        $info.UseShellExecute = $false
        $info.CreateNoWindow = $true
        $info.RedirectStandardOutput = $true
        $info.RedirectStandardError = $true
        $info.StandardOutputEncoding = [Text.Encoding]::GetEncoding([Globalization.CultureInfo]::CurrentCulture.TextInfo.OEMCodePage)
        try {
            if (!$process.Start()) { return }
            $output = $process.StandardOutput.ReadToEndAsync()
            $errors = $process.StandardError.ReadToEndAsync()
            if (!$process.WaitForExit(4000)) {
                $process.Kill()
                $process.WaitForExit()
                return
            }

            $text = $output.GetAwaiter().GetResult()
            $null = $errors.GetAwaiter().GetResult()
            if ($process.ExitCode -ne 0) { return }

            foreach ($line in $text -split '\r?\n') {
                if ($line -match '^\s*>?\s*(?<user>\S+)\s+console\s+(?<id>\d+)\s+(?<state>\S+)\s+(?<idle>\S+)\s+(?<logon>.+?)\s*$') {
                    return [pscustomobject]@{
                        User = $Matches.user
                        Id = $Matches.id
                        State = $Matches.state
                        Idle = $Matches.idle
                        SignIn = $Matches.logon
                    }
                }
            }
        } finally {
            $process.Dispose()
        }
    }

    $data = [ordered]@{ Hostname = $Computer; ConsoleKnown = $false }
    $session = $null
    try {
        $option = New-CimSessionOption -Protocol Wsman
        $session = New-CimSession -ComputerName $Computer -SessionOption $option -OperationTimeoutSec 4

        try {
            $system = Get-CimInstance -CimSession $session -ClassName Win32_ComputerSystem -Property UserName,Manufacturer,Model,TotalPhysicalMemory -OperationTimeoutSec 4
            if ($system) {
                $data.ConsoleKnown = $true
                $data.Username = $system.UserName
                $data.Model = ("{0} {1}" -f $system.Manufacturer,$system.Model).Trim()
                $data.TotalMemoryBytes = $system.TotalPhysicalMemory
            }
        } catch { }

        try {
            $os = Get-CimInstance -CimSession $session -ClassName Win32_OperatingSystem -Property Caption,BuildNumber,LastBootUpTime,FreePhysicalMemory,SystemDrive -OperationTimeoutSec 4
            if ($os) {
                $data.WindowsEdition = $os.Caption
                $data.WindowsBuild = $os.BuildNumber
                $data.FreeMemoryKb = $os.FreePhysicalMemory
                if ($os.LastBootUpTime) {
                    $data.LastBoot = $os.LastBootUpTime.ToUniversalTime().ToString('o')
                }

                if ($os.SystemDrive -match '^[A-Za-z]:$') {
                    $disk = Get-CimInstance -CimSession $session -ClassName Win32_LogicalDisk -Filter ("DeviceID='{0}'" -f $os.SystemDrive) -Property Size,FreeSpace -OperationTimeoutSec 4
                    $data.SystemDrive = $os.SystemDrive
                    $data.DiskSizeBytes = $disk.Size
                    $data.DiskFreeBytes = $disk.FreeSpace
                }
            }
        } catch { }
    } catch { }
    finally {
        if ($session) { Remove-CimSession $session -ErrorAction SilentlyContinue }
    }

    $console = $null
    try {
        if (!$data.ConsoleKnown -or $data.Username) {
            $console = Read-ConsoleSession
        }
    } catch { }
    if ($console) {
        if (!$data.ConsoleKnown) {
            $data.ConsoleKnown = $true
            $data.Username = $console.User
        }
        if (($data.Username -split '\\')[-1] -eq $console.User) {
            $data.SessionId = $console.Id
            $data.SessionState = $console.State
            $data.Idle = $console.Idle
            $data.SignIn = $console.SignIn
        }
    }
    $data.CheckedAt = [DateTimeOffset]::UtcNow.ToString('o')
    [pscustomobject]$data | ConvertTo-Json -Compress
}

$pool = [RunspaceFactory]::CreateRunspacePool(1, 4)
$jobs = New-Object System.Collections.ArrayList
try {
    $pool.Open()
    foreach ($computer in $hostsToQuery) {
        $worker = [PowerShell]::Create()
        $worker.RunspacePool = $pool
        $null = $worker.AddScript($readHost.ToString()).AddArgument($computer)
        $null = $jobs.Add(@{ Worker = $worker; Result = $worker.BeginInvoke() })
    }
    while ($jobs.Count -gt 0) {
        for ($index = $jobs.Count - 1; $index -ge 0; $index--) {
            $job = $jobs[$index]
            if (!$job.Result.IsCompleted) { continue }
            try {
                foreach ($line in $job.Worker.EndInvoke($job.Result)) {
                    [Console]::WriteLine([string]$line)
                }
            } catch { }
            finally {
                $job.Worker.Dispose()
                $jobs.RemoveAt($index)
            }
        }
        if ($jobs.Count -gt 0) { Start-Sleep -Milliseconds 100 }
    }
} finally {
    foreach ($job in $jobs) { $job.Worker.Dispose() }
    $pool.Dispose()
}
