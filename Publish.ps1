param(
    [string]$Dotnet = 'dotnet',
    [string]$CMake = 'cmake',
    [string]$Generator = 'MinGW Makefiles',
    [string]$LibVncServerArchive = (Join-Path $PSScriptRoot 'third-party\libvncserver-0.9.15.tar.gz'),
    [string]$NativeBuild = (Join-Path $PSScriptRoot 'out\native'),
    [string]$Destination = (Join-Path $PSScriptRoot 'dist\CyberCenterDashboard-win-x64')
)

$ErrorActionPreference = 'Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'

if (!(Test-Path -LiteralPath $LibVncServerArchive)) {
    $cache = Join-Path $NativeBuild 'downloads'
    New-Item -ItemType Directory -Force -Path $cache | Out-Null
    $LibVncServerArchive = Join-Path $cache 'libvncserver-0.9.15.tar.gz'
    if (!(Test-Path -LiteralPath $LibVncServerArchive)) {
        Invoke-WebRequest -UseBasicParsing -Uri 'https://codeload.github.com/LibVNC/libvncserver/tar.gz/refs/tags/LibVNCServer-0.9.15' -OutFile $LibVncServerArchive
    }
}
$LibVncServerArchive = (Resolve-Path -LiteralPath $LibVncServerArchive).Path

& $CMake -S (Join-Path $PSScriptRoot 'Native') -B $NativeBuild -G $Generator -DCMAKE_BUILD_TYPE=Release "-DLIBVNCSERVER_ARCHIVE=$LibVncServerArchive"
if ($LASTEXITCODE -ne 0) { throw 'Native configuration failed.' }
& $CMake --build $NativeBuild --config Release --target CyberCenterVnc --parallel 4
if ($LASTEXITCODE -ne 0) { throw 'Native build failed.' }

& $Dotnet publish (Join-Path $PSScriptRoot 'Dashboard') -c Release -r win-x64 --self-contained true -o $Destination
if ($LASTEXITCODE -ne 0) { throw 'Dashboard publish failed.' }

$helper = Join-Path $NativeBuild 'CyberCenterVnc.exe'
if (!(Test-Path -LiteralPath $helper)) { $helper = Join-Path $NativeBuild 'Release\CyberCenterVnc.exe' }
Copy-Item -LiteralPath $helper -Destination $Destination
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'SETUP.md') -Destination $Destination
if (Test-Path -LiteralPath (Join-Path $PSScriptRoot 'ROLLOUT.md')) {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'ROLLOUT.md') -Destination $Destination
}
$license = Join-Path $NativeBuild '_deps\libvncserver-src\COPYING'
$licenseDirectory = Join-Path $Destination 'licenses'
New-Item -ItemType Directory -Force -Path $licenseDirectory | Out-Null
Copy-Item -LiteralPath $license -Destination (Join-Path $licenseDirectory 'LibVNCClient-GPL-2.0.txt')
$sourceDirectory = Join-Path $Destination 'helper-source'
New-Item -ItemType Directory -Force -Path $sourceDirectory | Out-Null
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Native') -Destination $sourceDirectory -Recurse -Force
Copy-Item -LiteralPath $LibVncServerArchive -Destination (Join-Path $sourceDirectory 'libvncserver-0.9.15.tar.gz')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'HELPER-SOURCE.md') -Destination $sourceDirectory
Write-Output "Published $Destination"
