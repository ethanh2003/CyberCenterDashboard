# Open shared Access databases non-exclusively and read-only. Never print authentication or issue contents.
$ErrorActionPreference = 'Stop'
$utf8 = New-Object System.Text.UTF8Encoding($false)
[Console]::InputEncoding = $utf8
[Console]::OutputEncoding = $utf8

$front = $null
$back = $null
$query = $null
try {
    $request = ConvertFrom-Json -InputObject ([Console]::ReadLine())
    if ($request.UserIds.Count -lt 1 -or $request.UserIds.Count -gt 20) { exit 1 }
    $engine = New-Object -ComObject DAO.DBEngine.120
    $front = $engine.OpenDatabase($request.AccessFrontend, $false, $true)
    if ($front.Updatable) { exit 1 }
    $table = $front.TableDefs.Item('IssueLog')
    if ($table.SourceTableName -ne 'IssueLog') { exit 1 }

    $linkedPath = [regex]::Match($table.Connect, '(?i)(?:^|;)DATABASE=([^;]+)').Groups[1].Value
    if ([IO.Path]::GetFileName($linkedPath) -ne [IO.Path]::GetFileName($request.IssueDatabase)) { exit 1 }

    $authentication = [regex]::Match($table.Connect, '(?i)(?:^|;)PWD=[^;]+').Value
    $back = $engine.OpenDatabase($request.IssueDatabase, $false, $true, $authentication)
    $authentication = $null
    if ($back.Updatable) { exit 1 }

    $sql = 'PARAMETERS [WindowsUserId] Text (255);
SELECT TOP 1 True AS HasPriorIssue
FROM [IssueLog]
WHERE [Patron] = [WindowsUserId];'
    $query = $back.CreateQueryDef('', $sql)
    foreach ($userId in $request.UserIds) {
        if ($userId -isnot [string] -or [string]::IsNullOrWhiteSpace($userId) -or $userId.Length -gt 255) {
            continue
        }

        $query.Parameters.Item('WindowsUserId').Value = $userId
        $record = $query.OpenRecordset(4)
        try {
            $hasIssue = !$record.EOF -and [bool]$record.Fields.Item('HasPriorIssue').Value
        } finally { $record.Close() }
        [Console]::WriteLine(([pscustomobject]@{ UserId = $userId; HasPriorIssue = $hasIssue } | ConvertTo-Json -Compress))
    }
} catch {
    # Avoid leaking connection details or patron data through diagnostics.
    exit 1
} finally {
    if ($query) { $query.Close() }
    if ($back) { $back.Close() }
    if ($front) { $front.Close() }
}
