[CmdletBinding()]
param()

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
$sources = Get-ChildItem -File -LiteralPath (Join-Path $project 'Source') -Filter '*.cs' |
    Sort-Object Name | Select-Object -ExpandProperty FullName
$manifest = Join-Path $project 'app.manifest'

foreach ($suite in 'CircuitChecks', 'DesignChecks', 'WorkspaceChecks', 'EquipmentChecks') {
    $executable = Join-Path $runDirectory ($suite + '.exe')
    $testSource = Join-Path $PSScriptRoot ($suite + '.cs')
    & $compiler /nologo /target:exe /platform:x64 /codepage:65001 /utf8output /warnaserror+ `
        "/main:$suite" "/win32manifest:$manifest" "/out:$executable" $references $sources $testSource
    if ($LASTEXITCODE -ne 0) { throw "$suite failed to compile." }

    if ($suite -eq 'EquipmentChecks') {
        foreach ($mode in 'model', 'ui', 'native') {
            & $executable $mode (Join-Path $runDirectory $mode)
            if ($LASTEXITCODE -ne 0) { throw "$suite ($mode) failed." }
        }
    } else {
        & $executable $runDirectory
        if ($LASTEXITCODE -ne 0) { throw "$suite failed." }
    }
}
Write-Output "All checks passed. Test output: $runDirectory"
