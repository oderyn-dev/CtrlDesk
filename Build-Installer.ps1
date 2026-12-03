[CmdletBinding()]
param(
    [string] $OutputDirectory = (Join-Path $PSScriptRoot 'dist'),
    [ValidatePattern('^CtrlDesk-SetupTest-[0-9a-f]{32}$')] [string] $TestInstance
)

$ErrorActionPreference = 'Stop'
$cache = Join-Path $PSScriptRoot 'obj\setup-tools'
$package = Join-Path $cache 'nsis-tool.3.13.0.nupkg'
$hash = '11B9880836E6D25389A63D2D3F547FD8638C094E5BED4B7AE436E252F8511E3C'
$output = [IO.Path]::GetFullPath($OutputDirectory)
$payloadDir = if ($TestInstance) { Join-Path $output 'payload' } else { Join-Path $PSScriptRoot 'obj\setup-payload' }
[void][IO.Directory]::CreateDirectory($cache)
[void][IO.Directory]::CreateDirectory($output)

if (!(Test-Path -LiteralPath $package) -or (Get-FileHash -LiteralPath $package).Hash -ne $hash) {
    $pending = $package + '.' + [Guid]::NewGuid().ToString('N')
    try {
        [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
        Invoke-WebRequest -UseBasicParsing -TimeoutSec 60 -OutFile $pending -Uri 'https://api.nuget.org/v3-flatcontainer/nsis-tool/3.13.0/nsis-tool.3.13.0.nupkg'
        if ((Get-FileHash -LiteralPath $pending).Hash -ne $hash) { throw 'NSIS package checksum mismatch.' }
        [IO.File]::Copy($pending,$package,$true)
    } finally {
        if ([IO.File]::Exists($pending)) { [IO.File]::Delete($pending) }
    }
}
Add-Type -AssemblyName System.IO.Compression.FileSystem
$toolDir = Join-Path $cache 'nsis-3.13.0'
if (!(Test-Path -LiteralPath $toolDir)) {
    $expanded = Join-Path $cache ('expand-' + [Guid]::NewGuid().ToString('N'))
    [IO.Compression.ZipFile]::ExtractToDirectory($package,$expanded)
    [IO.Directory]::Move($expanded,$toolDir)
}
$compiler = Join-Path $toolDir 'tools\Bin\makensis.exe'
$null = & (Join-Path $PSScriptRoot 'Build.ps1') -Distribution -OutputDirectory $payloadDir
$exe = Get-Item -LiteralPath (Join-Path $payloadDir 'CtrlDesk.exe')
$info = $exe.VersionInfo
$version = '{0}.{1}.{2}' -f $info.FileMajorPart,$info.FileMinorPart,$info.FileBuildPart
$setup = Join-Path $output 'CtrlDesk-Setup.exe'
$pendingSetup = Join-Path $output ('CtrlDesk-Setup.' + [Guid]::NewGuid().ToString('N') + '.exe')
$options = @('/V2', '/WX', '/INPUTCHARSET', 'UTF8', "/DVERSION=$version", "/DVERSION4=$version.0",
    "/DSIZE_KIB=$([math]::Ceiling($exe.Length/1024))", "/DPAYLOAD=$($exe.FullName)", "/DSETUP_OUT=$pendingSetup")
if ($TestInstance) { $options += "/DTEST_INSTANCE=$TestInstance" }
try {
    & $compiler $options (Join-Path $PSScriptRoot 'Installer\CtrlDesk.nsi')
    if ($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath $pendingSetup)) { throw "Setup compilation failed with exit code $LASTEXITCODE." }
    if ([IO.File]::Exists($setup)) { [IO.File]::Replace($pendingSetup,$setup,[System.Management.Automation.Language.NullString]::Value) }
    else { [IO.File]::Move($pendingSetup,$setup) }
} finally {
    if ([IO.File]::Exists($pendingSetup)) { [IO.File]::Delete($pendingSetup) }
}
Write-Output $setup
