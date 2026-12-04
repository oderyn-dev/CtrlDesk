[CmdletBinding()]
param([string] $OutputDirectory, [switch] $Distribution)

# Some Windows PowerShell 5.1 builds leave $PSScriptRoot empty inside param() defaults, so resolve it here.
if (!$OutputDirectory) { $OutputDirectory = Join-Path $PSScriptRoot 'dist' }

$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
if (!(Test-Path -LiteralPath $compiler)) {
    throw 'Building CtrlDesk requires the Windows .NET Framework 4.x compiler.'
}

$output = [IO.Path]::GetFullPath($OutputDirectory)
$null = New-Item -ItemType Directory -Path $output -Force
$referencePaths = @(
    (Join-Path $framework 'System.Windows.Forms.dll')
    (Join-Path $framework 'System.Drawing.dll')
    (Join-Path $framework 'System.Net.Http.dll')
    (Join-Path $framework 'System.Security.dll')
    (Join-Path $framework 'System.Web.dll')
    (Join-Path $framework 'System.Web.Extensions.dll')
    (Join-Path $framework 'WPF\WindowsBase.dll')
    (Join-Path $framework 'WPF\PresentationCore.dll')
    (Join-Path $framework 'WPF\PresentationFramework.dll')
    (Join-Path $framework 'System.Xaml.dll')
)
$referenceArguments = $referencePaths | ForEach-Object { '/reference:' + $_ }
$referenceArguments = @($referenceArguments) + @(& (Join-Path $PSScriptRoot 'CalendarDependencies.ps1') -Framework $framework)
$sourceFiles = Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'Source') -File -Filter '*.cs' -Recurse |
    Sort-Object Name | Select-Object -ExpandProperty FullName
# Stamp the clone, branch and commit so the app can later check this same clone for newer commits.
$stamp = Join-Path $PSScriptRoot 'obj\BuildStamp.cs'
$null = New-Item -ItemType Directory -Path (Split-Path -Parent $stamp) -Force
$commit = $null; $branch = $null
if (!$Distribution -and (Get-Command git -ErrorAction SilentlyContinue)) {
    $commit = (& git -C $PSScriptRoot rev-parse HEAD 2>$null)
    $branch = (& git -C $PSScriptRoot rev-parse --abbrev-ref HEAD 2>$null)
}
if (!$Distribution -and $LASTEXITCODE -eq 0 -and $commit -and $branch -and $branch -ne 'HEAD') {
    $repository = $PSScriptRoot.Replace('"', '""')
    $lines = @(
        "[assembly: System.Reflection.AssemblyMetadata(""CtrlDesk.Repository"", @""$repository"")]"
        "[assembly: System.Reflection.AssemblyMetadata(""CtrlDesk.Branch"", ""$($branch.Trim())"")]"
        "[assembly: System.Reflection.AssemblyMetadata(""CtrlDesk.Commit"", ""$($commit.Trim())"")]"
    )
    [IO.File]::WriteAllLines($stamp, $lines, (New-Object Text.UTF8Encoding $false))
    $sourceFiles = @($sourceFiles) + $stamp
}
$executable = Join-Path $output 'CtrlDesk.exe'
$manifest = Join-Path $PSScriptRoot 'app.manifest'
$icon = Join-Path $PSScriptRoot 'Source\Calendar.ico'
$compilerArguments = @('/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/warnaserror+', '/codepage:65001', '/utf8output',
    "/win32manifest:$manifest", "/win32icon:$icon", "/resource:$icon,WorkCalendar.Calendar.ico", ("/resource:" + (Join-Path $PSScriptRoot 'Source\MeetingMinutes.xlsx') + ',WorkCalendar.MeetingMinutes.xlsx'), "/out:$executable") + $referenceArguments + $sourceFiles

if ($Distribution) { $compilerArguments += '/define:CTRLDESK_RELEASE' }
& $compiler $compilerArguments
if ($LASTEXITCODE -ne 0) {
    throw "CtrlDesk compilation failed with exit code $LASTEXITCODE."
}
Write-Output $executable
