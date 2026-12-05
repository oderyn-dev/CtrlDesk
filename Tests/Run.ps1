[CmdletBinding()]
param([ValidateSet('CircuitChecks','DesignChecks','WorkspaceChecks','EquipmentChecks','SettingsScreens','FieldLifeChecks','PortableChecks','MeetingReviewChecks','CalendarMinutesChecks','SubscriptionChecks','DeletedItemsChecks','ReminderFlowChecks','WorkHoursChecks','CalendarKeysChecks','CalendarDragChecks','AppointmentZoneChecks','PlannerRecoveryChecks','DrawingRelinkChecks','MeetingOptionsChecks','RepeatScopeChecks','DeviceSyncChecks')] [string[]]$Suite = @('CircuitChecks','DesignChecks','WorkspaceChecks','EquipmentChecks','SettingsScreens','FieldLifeChecks','PortableChecks','MeetingReviewChecks','CalendarMinutesChecks','SubscriptionChecks','DeletedItemsChecks','ReminderFlowChecks','WorkHoursChecks','CalendarKeysChecks','CalendarDragChecks','AppointmentZoneChecks','PlannerRecoveryChecks','DrawingRelinkChecks','MeetingOptionsChecks','RepeatScopeChecks','DeviceSyncChecks'))

$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
if (!(Test-Path -LiteralPath $compiler -PathType Leaf)) {
    throw 'The Windows x64 .NET Framework compiler is required.'
}

$runDirectory = Join-Path $project ('obj\checks\' + [Guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $runDirectory -Force
$frameworkAssemblies = @(
    'System.Windows.Forms.dll', 'System.Drawing.dll', 'System.Net.Http.dll', 'System.Security.dll',
    'System.Web.dll', 'System.Web.Extensions.dll', 'System.Xaml.dll', 'WPF\WindowsBase.dll',
    'WPF\PresentationCore.dll', 'WPF\PresentationFramework.dll'
)
$references = $frameworkAssemblies | ForEach-Object { '/reference:' + (Join-Path $framework $_) }
$references = @($references) + @(& (Join-Path $project 'CalendarDependencies.ps1') -Framework $framework)
$sources = Get-ChildItem -File -LiteralPath (Join-Path $project 'Source') -Filter '*.cs' -Recurse |
    Sort-Object Name | Select-Object -ExpandProperty FullName
$references += '/resource:' + (Join-Path $project 'Source\MeetingMinutes.xlsx') + ',WorkCalendar.MeetingMinutes.xlsx'
$windowProbe = Join-Path $PSScriptRoot 'WindowProbe.cs'
$manifest = Join-Path $project 'app.manifest'

foreach ($suiteName in $Suite) {
    $executable = Join-Path $runDirectory ($suiteName + '.exe')
    $testSource = Join-Path $PSScriptRoot ($suiteName + '.cs')
    & $compiler /nologo /target:exe /platform:x64 /codepage:65001 /utf8output /warnaserror+ `
        "/main:$suiteName" "/win32manifest:$manifest" "/out:$executable" $references $sources $testSource $windowProbe
    if ($LASTEXITCODE -ne 0) { throw "$suiteName failed to compile." }

    if ($suiteName -eq 'EquipmentChecks') {
        foreach ($mode in 'model', 'ui', 'native') {
            & $executable $mode (Join-Path $runDirectory $mode)
            if ($LASTEXITCODE -ne 0) { throw ("{0} ({1}) failed with exit code 0x{2:X8}." -f $suiteName, $mode, $LASTEXITCODE) }
        }
    } else {
        & $executable $runDirectory
        if ($LASTEXITCODE -ne 0) { throw ("{0} failed with exit code 0x{1:X8}." -f $suiteName, $LASTEXITCODE) }
    }
}
Write-Output "All checks passed. Test output: $runDirectory"
