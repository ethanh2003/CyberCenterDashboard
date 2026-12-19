param(
    [Parameter(Mandatory)]
    [ValidateSet('ExamplePatronsFormData','ExamplePatronsVolunteerTables','WorkstationMgr')]
    [string]$Database,
    [switch]$UseLinkedTables
)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Security
$folder=Join-Path $env:LOCALAPPDATA 'CyberCenterCompanion\Settings'
$file=Join-Path $folder ($Database+'.bin')
if ($UseLinkedTables) {
    if (Test-Path -LiteralPath $file) { Remove-Item -LiteralPath $file }
    return
}
$password=Read-Host "Authorized database password for $Database" -AsSecureString
if (!$password.Length) {throw 'No password entered'}
$pointer=[Runtime.InteropServices.Marshal]::SecureStringToBSTR($password)
try {
    $bytes=[Text.Encoding]::UTF8.GetBytes([Runtime.InteropServices.Marshal]::PtrToStringBSTR($pointer))
    $protected=[Security.Cryptography.ProtectedData]::Protect($bytes,$null,[Security.Cryptography.DataProtectionScope]::CurrentUser)
    [IO.Directory]::CreateDirectory($folder) | Out-Null
    [IO.File]::WriteAllBytes($file,$protected)
} finally {
    if ($bytes) {[Array]::Clear($bytes,0,$bytes.Length)}
    [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($pointer)
    $password.Dispose()
}