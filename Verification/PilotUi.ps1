param(
    [string]$Published = (Join-Path $PSScriptRoot '..\dist\CyberCenterDashboard-win-x64'),
    [Parameter(Mandatory)][string]$First,
    [Parameter(Mandatory)][string]$Second
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms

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
    function Get-RefreshTime($Tile) {
        $name = [Windows.Automation.AutomationElement]::NameProperty
        $type = [Windows.Automation.AutomationElement]::ControlTypeProperty
        $textOnly = [Windows.Automation.PropertyCondition]::new($type, [Windows.Automation.ControlType]::Text)
        $Tile.FindAll([Windows.Automation.TreeScope]::Descendants, $textOnly) |
            ForEach-Object { $_.GetCurrentPropertyValue($name) } |
            Where-Object { $_ -like 'Last *' } |
            Select-Object -First 1
    }

    $previousRefresh = Wait-For { Get-RefreshTime $tile } 'last preview refresh time'
    Start-Sleep -Milliseconds 1100
    Invoke-Button (Find-Named 'Refresh now')
    $null = Wait-For {
        $currentRefresh = Get-RefreshTime $tile
        if ($currentRefresh -and $currentRefresh -ne $previousRefresh) { $true }
    } 'manual preview refresh' 10
    'PASS Refresh now immediately requests another preview'

    Invoke-Button $tile
    $dot = [char]0x00b7
    $liveLabel = "$Second  $dot  Live $dot View only"
    $null = Wait-For { Find-Named $liveLabel } 'selected workstation live view'
    $exitFullScreen = Wait-For { Find-Named 'Exit full screen' } 'full-screen live view'
    $screen = [Windows.Forms.Screen]::FromHandle($handle).Bounds
    $null = Wait-For {
        $rect = $window.Current.BoundingRectangle
        if ($rect.Left -le $screen.Left + 2 -and $rect.Top -le $screen.Top + 2 -and
            $rect.Right -ge $screen.Right - 2 -and $rect.Bottom -ge $screen.Bottom - 2) { $true }
    } 'live window covering the monitor'
    Invoke-Button $exitFullScreen
    $enterFullScreen = Wait-For { Find-Named 'Full screen' } 'windowed live view'
    Invoke-Button $enterFullScreen
    $null = Wait-For { Find-Named 'Exit full screen' } 'full-screen live view after toggle'
    $null = Wait-For { Find-Named $liveLabel } 'live view did not disconnect while switching modes'
    'PASS clicking a preview opens full screen and toggling preserves the live view'

    function Answer-ControlConfirmation($answer) {
        Invoke-Button (Find-Named 'Take control' ([Windows.Automation.ControlType]::Button))
        $null = Wait-For { Find-Named "Send your keyboard and mouse input to ${Second}?" } 'named workstation confirmation'
        $button = Wait-For { Find-Named $answer ([Windows.Automation.ControlType]::Button) } 'confirmation action'
        Invoke-Button $button
    }

    Answer-ControlConfirmation 'Cancel'
    $null = Wait-For { Find-Named $liveLabel } 'declining control preserves view-only mode'
    Answer-ControlConfirmation 'Confirm control'
    $null = Wait-For { Find-Named "$Second  $dot  Live $dot Controlling" } 'confirmed control mode'
    Invoke-Button (Find-Named 'Stop control' ([Windows.Automation.ControlType]::Button))
    $null = Wait-For { Find-Named $liveLabel } 'view-only mode restored'
    'PASS confirmation can decline or enable control and Stop control restores view-only mode'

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
