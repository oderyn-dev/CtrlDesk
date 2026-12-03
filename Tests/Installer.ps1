[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$id = 'CtrlDesk-SetupTest-' + [Guid]::NewGuid().ToString('N')
$run = Join-Path $project ('obj\checks\' + $id)
$install = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) ('Programs\' + $id)
$links = Join-Path $env:TEMP $id
$arp = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\' + $id
$runKey = 'HKCU:\Software\' + $id + '\Run'
$exe = Join-Path $install 'CtrlDesk.exe'
$remove = Join-Path $install 'Uninstall.exe'
$desktop = Join-Path $links 'Desktop.lnk'
$start = Join-Path $links 'Start.lnk'
$keep = Join-Path $install 'user-owned-file.txt'

function Confirm-Check([bool] $Condition, [string] $Label) {
    if (!$Condition) { throw $Label }
    Write-Output "PASS $Label"
}
function Invoke-Setup([string] $Path) {
    $p = Start-Process -FilePath $Path -ArgumentList '/S' -WindowStyle Hidden -PassThru
    if (!$p.WaitForExit(30000)) { throw 'Setup timed out.' }
    if ($p.ExitCode -ne 0) { throw "Setup returned $($p.ExitCode)." }
}
if ((Test-Path -LiteralPath $install) -or (Test-Path -LiteralPath $arp) -or (Test-Path -LiteralPath $links)) { throw 'Test identity already exists.' }
[void][IO.Directory]::CreateDirectory($links)
function Test-Package {
    $setup = & (Join-Path $project 'Build-Installer.ps1') -OutputDirectory $run -TestInstance $id
    Invoke-Setup $setup
    $payload = Join-Path $run 'payload\CtrlDesk.exe'
    Confirm-Check ((Get-FileHash -LiteralPath $payload).Hash -eq (Get-FileHash -LiteralPath $exe).Hash) 'installer extracts the exact offline payload'
    $wsh = New-Object -ComObject WScript.Shell
    foreach ($shortcut in $desktop,$start) {
        $link = $wsh.CreateShortcut($shortcut)
        Confirm-Check ($link.TargetPath -eq $exe -and $link.Arguments -eq '') ('calendar shortcut in ' + [IO.Path]::GetFileName($shortcut))
    }
    $entry = Get-ItemProperty -LiteralPath $arp
    Confirm-Check ($entry.DisplayVersion -eq [Reflection.AssemblyName]::GetAssemblyName($exe).Version.ToString(3) -and $entry.UninstallString -eq ('"' + $remove + '"')) 'registered version and standard uninstaller'
    Confirm-Check ((Get-ItemPropertyValue -LiteralPath $runKey -Name $id) -eq ('"' + $exe + '" --desktop-only')) 'per-user startup target'
    $metadata = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($exe)).GetCustomAttributesData() | Where-Object {$_.AttributeType.Name -eq 'AssemblyMetadataAttribute'}
    Confirm-Check (@($metadata | Where-Object {$_.ConstructorArguments[0].Value -eq 'CtrlDesk.Channel' -and $_.ConstructorArguments[1].Value -eq 'Release'}).Count -eq 1 -and
        @($metadata | Where-Object {$_.ConstructorArguments[0].Value -eq 'CtrlDesk.Repository'}).Count -eq 0) 'release has no build-machine path'

    # Reproduce a legacy installation with both optional settings switched off.
    [IO.File]::WriteAllText($keep, 'user material')
    Remove-Item -LiteralPath $desktop
    Remove-ItemProperty -LiteralPath $runKey -Name $id
    Set-ItemProperty -LiteralPath $arp -Name UninstallString -Value ('"' + $exe + '" --uninstall')
    $ready = [Threading.EventWaitHandle]::new($false,[Threading.EventResetMode]::ManualReset,('Local\' + $id + '.Ready'))
    $worker = Start-Job -ArgumentList $id -ScriptBlock {
        param($name)
        $mutex = [Threading.Mutex]::new($true,('Local\' + $name + '.Desktop'))
        $stop = [Threading.EventWaitHandle]::new($false,[Threading.EventResetMode]::AutoReset,('Local\' + $name + '.Exit'))
        $readySignal = [Threading.EventWaitHandle]::OpenExisting(('Local\' + $name + '.Ready'))
        try { [void]$readySignal.Set(); if (!$stop.WaitOne(25000)) { throw 'No graceful shutdown request received.' } }
        finally { $mutex.ReleaseMutex(); $readySignal.Dispose(); $stop.Dispose(); $mutex.Dispose() }
    }
    try {
        if (!$ready.WaitOne(12000)) { throw 'Test calendar did not start.' }
        Invoke-Setup $setup
        $null = Wait-Job -Job $worker -Timeout 3
        Receive-Job -Job $worker -ErrorAction Stop
        Confirm-Check ($worker.State -eq 'Completed') 'upgrade closes an active calendar gracefully'
    } finally {
        $ready.Dispose()
        Remove-Job -Job $worker -Force
    }
    Confirm-Check (!(Test-Path -LiteralPath $desktop) -and !(Get-Item -LiteralPath $runKey).GetValue($id)) 'upgrade preserves disabled shortcut and startup options'
    Confirm-Check ((Get-ItemPropertyValue -LiteralPath $arp -Name UninstallString) -eq ('"' + $remove + '"') -and (Test-Path -LiteralPath $start)) 'upgrade takes over the legacy Apps entry'
    Invoke-Setup $remove
    # The NSIS uninstaller relaunches its own temporary copy before removing itself.
    $deadline = [DateTime]::UtcNow.AddSeconds(15)
    while (((Test-Path -LiteralPath $remove) -or (Test-Path -LiteralPath $arp)) -and [DateTime]::UtcNow -lt $deadline) { Start-Sleep -Milliseconds 150 }
    Confirm-Check (!(Test-Path -LiteralPath $exe) -and !(Test-Path -LiteralPath $remove) -and !(Test-Path -LiteralPath $start) -and !(Test-Path -LiteralPath $arp)) 'uninstall removes program, shortcuts and Apps registration'
    Confirm-Check ([IO.File]::ReadAllText($keep) -eq 'user material') 'uninstall keeps user-owned files'
}
try { Test-Package } finally {
    if (Test-Path -LiteralPath $remove -PathType Leaf) {
        Invoke-Setup $remove
        $deadline = [DateTime]::UtcNow.AddSeconds(15)
        while ((Test-Path -LiteralPath $remove) -and [DateTime]::UtcNow -lt $deadline) { Start-Sleep -Milliseconds 150 }
    }
    [IO.File]::Delete($keep)
    if ([IO.Directory]::Exists($install)) { [IO.Directory]::Delete($install, $false) }
    if ([IO.Directory]::Exists($links)) { [IO.Directory]::Delete($links, $false) }
    if (Test-Path -LiteralPath $runKey) { Remove-Item -LiteralPath $runKey }
    if (Test-Path -LiteralPath ('HKCU:\Software\' + $id)) { Remove-Item -LiteralPath ('HKCU:\Software\' + $id) }
}
