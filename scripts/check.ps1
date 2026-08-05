# Checks that the installed PC Monitor.exe is the patched build and compares
# its SHA-256 with the saved backup. Read-only; no admin required.
#
# Usage:
#   powershell -ExecutionPolicy Bypass -File scripts\check.ps1
#   powershell -ExecutionPolicy Bypass -File scripts\check.ps1 -AppExe "C:\path\PC Monitor.exe"

param(
    [string]$AppExe = "C:\Program Files (x86)\Default Company Name\PC Monitor Setup\PC Monitor.exe",
    [string]$PatcherExe,
    [string]$BackupExe
)

$repo = Split-Path -Parent $PSScriptRoot
if (-not $PatcherExe) { $PatcherExe = Join-Path $repo "artifacts\Patcher.exe" }
if (-not $BackupExe)  { $BackupExe = "$AppExe.installed.bak" }

function Get-Sha256($p) { (Get-FileHash -LiteralPath $p -Algorithm SHA256).Hash }

Write-Host "=== PC Monitor patch check $(Get-Date -Format o) ==="
if (-not (Test-Path $AppExe)) { Write-Error "installed exe not found: $AppExe"; exit 1 }

Write-Host "Installed : $AppExe"
Write-Host "  SHA-256 : $(Get-Sha256 $AppExe)"
if (Test-Path $BackupExe) {
    Write-Host "Backup    : $BackupExe"
    Write-Host "  SHA-256 : $(Get-Sha256 $BackupExe)"
    if ((Get-Sha256 $AppExe) -eq (Get-Sha256 $BackupExe)) {
        Write-Host "  => installed exe matches the backup (NOT patched)."
    } else {
        Write-Host "  => installed exe differs from the backup (patched build installed)."
    }
} else {
    Write-Warning "no backup found at: $BackupExe"
}

$fail = $false
if (Test-Path $PatcherExe) {
    Write-Host "--- structural check (Patcher --check) ---"
    & $PatcherExe --check $AppExe
    if ($LASTEXITCODE -eq 0) { Write-Host "=> structural check PASSED (all three features present)." }
    else { Write-Host "=> structural check FAILED (exit $LASTEXITCODE)." }
    if ($LASTEXITCODE -ne 0) { $fail = $true }
} else {
    Write-Warning "Patcher.exe not found: $PatcherExe (run scripts\build.ps1 first)"
}

if ($fail) { exit 1 }
exit 0
