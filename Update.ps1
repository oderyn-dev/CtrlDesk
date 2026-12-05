[CmdletBinding()]
param([string] $Branch, [switch] $SkipChecks)

# Pulls the newest commits into this clone, builds CtrlDesk and reinstalls it in place.
# CtrlDesk starts this itself from tray -> "새 버전 업데이트"; running it by hand works the same way.
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
try {
    $current = (& git rev-parse --abbrev-ref HEAD).Trim()
    if (-not $Branch) { $Branch = $current }
    if ($current -ne $Branch) { throw "이 폴더는 '$current' 브랜치예요. '$Branch'로 바꾼 뒤 다시 실행하세요." }
    Write-Host "CtrlDesk 업데이트: $Branch 최신 코드를 가져오는 중..." -ForegroundColor Cyan
    & git pull --ff-only origin $Branch
    if ($LASTEXITCODE -ne 0) { throw 'git pull이 실패했어요. 이 폴더에 직접 고친 파일이 있는지 확인하세요.' }
    if (-not $SkipChecks) {
        # A quick subset of Tests\Run.ps1 so a broken pull is caught before it replaces the working install.
        Write-Host '기본 검사를 실행하는 중... (-SkipChecks로 건너뛸 수 있어요)' -ForegroundColor Cyan
        & (Join-Path $PSScriptRoot 'Tests\Run.ps1') -Suite WorkspaceChecks, CircuitChecks, DesignChecks | Out-Null
    }
    Write-Host '빌드하는 중...' -ForegroundColor Cyan
    $exe = & (Join-Path $PSScriptRoot 'Build.ps1') -OutputDirectory (Join-Path $PSScriptRoot 'dist') | Select-Object -Last 1
    Write-Host '설치하고 다시 시작하는 중... (일정과 설정은 그대로예요)' -ForegroundColor Cyan
    Start-Process -FilePath $exe -ArgumentList '--update'
    Start-Sleep -Seconds 2
}
catch {
    Write-Host $_ -ForegroundColor Red
    Read-Host '업데이트하지 못했어요. Enter를 누르면 닫힙니다'
    exit 1
}
