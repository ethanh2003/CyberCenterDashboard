param(
    [string]$Published = (Join-Path $PSScriptRoot '..\dist\CyberCenterDashboard-win-x64'),
    [Parameter(Mandatory)][string]$First,
    [Parameter(Mandatory)][string]$Second
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes

function Wait-For($Condition, [string]$Description, [int]$Seconds = 15) {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    do {
        $value = & $Condition
        if ($null -ne $value) { return $value }
        Start-Sleep -Milliseconds 250
    } while ($timer.Elapsed.TotalSeconds -lt $Seconds)
    throw "Timed out waiting for $Description"
}

function Find-Named($Name, $ControlType) {
    $property = [Windows.Automation.AutomationElement]::NameProperty
    $condition = [Windows.Automation.PropertyCondition]::new($property, $Name)
    if ($null -ne $ControlType) {
        $type = [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::ControlTypeProperty, $ControlType)
        $condition = [Windows.Automation.AndCondition]::new($condition, $type)
    }
    $window.FindFirst([Windows.Automation.TreeScope]::Descendants, $condition)
}

function Invoke-Button($Button) {
    $Button.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
}

$exe = Join-Path $Published 'CyberCenterDashboard.exe'
$process = Start-Process -FilePath $exe -ArgumentList ("--pilot {0} {1}" -f $First, $Second) -PassThru
try {
    $handle = Wait-For {
        $process.Refresh()
        $candidate = $process.MainWindowHandle
        if ($candidate -ne [IntPtr]::Zero) { $candidate }
    } 'dashboard window'
    $window = [Windows.Automation.AutomationElement]::FromHandle($handle)
    $roster = Get-Content -Raw -LiteralPath (Join-Path $Published 'roster.json') | ConvertFrom-Json
    $null = Wait-For { Find-Named ($roster[-1].label) } 'roster'
    $tileCount = @($roster | Where-Object { $null -ne (Find-Named $_.label) }).Count
    if ($tileCount -ne 20) { throw "Found $tileCount tiles" }
    'PASS all 20 tiles found in pilot grid'

    $firstTile = Find-Named ($roster[0].label)
    $originalWidth = $firstTile.Current.BoundingRectangle.Width
    $slider = Find-Named 'Tile size' ([Windows.Automation.ControlType]::Slider)
    $slider.GetCurrentPattern([Windows.Automation.RangeValuePattern]::Pattern).SetValue(150)
    $null = Wait-For {
        if ($firstTile.Current.BoundingRectangle.Width -gt ($originalWidth * 1.3)) { $true }
    } 'larger tiles'
    Invoke-Button (Find-Named 'Fit tiles')
    $null = Wait-For {
        if ([Math]::Abs($originalWidth - $firstTile.Current.BoundingRectangle.Width) -lt 3) { $true }
    } 'tiles reset to fit'

    $columns = Find-Named 'Columns' ([Windows.Automation.ControlType]::Slider)
    $columns.GetCurrentPattern([Windows.Automation.RangeValuePattern]::Pattern).SetValue(7)
    $null = Wait-For {
        $sixthTile = Find-Named ($roster[5].label)
        if ([Math]::Abs($firstTile.Current.BoundingRectangle.Top - $sixthTile.Current.BoundingRectangle.Top) -lt 2) { $true }
    } 'seven-column grid'
    'PASS tile sizing, Fit and column layout controls'

    $tile = Wait-For {
        $element = Find-Named $Second
        if ($null -ne $element -and $element.Current.IsEnabled) { $element }
    } 'selected workstation preview'
    Invoke-Button $tile
    $dot = [char]0x00b7
    $liveLabel = "$Second  $dot  Live $dot View only"
    $null = Wait-For { Find-Named $liveLabel } 'selected workstation live view'
    'PASS selected workstation live view in dashboard window'

    Invoke-Button (Find-Named 'Back to grid')
    $tile = Wait-For {
        $element = Find-Named $Second
        if ($null -ne $element -and $element.Current.IsEnabled) { $element }
    } 'fresh selected workstation preview'
    'PASS return to grid and fresh selected workstation preview'

    Invoke-Button $tile
    $null = Wait-For { Find-Named $liveLabel } 'selected workstation live view after reopening'
    $helperIds = @(Get-CimInstance Win32_Process -Filter "ParentProcessId=$($process.Id) AND Name='CyberCenterVnc.exe'" |
        Select-Object -ExpandProperty ProcessId)
    if (!$helperIds.Count) { throw 'Live helper process was missing' }
    if (!$process.CloseMainWindow() -or !$process.WaitForExit(8000)) { throw 'Dashboard did not close cleanly' }
    if (@(Get-Process -Id $helperIds -ErrorAction SilentlyContinue).Count) { throw 'Viewer helper still running' }
    'PASS closing from live view releases all helper processes'
} finally {
    if (!$process.HasExited) {
        $null = $process.CloseMainWindow()
        if (!$process.WaitForExit(8000)) { Stop-Process -Id $process.Id }
    }
}
