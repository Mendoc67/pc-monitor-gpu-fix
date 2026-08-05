# Elevated restore: stops the app, restores the ORIGINAL exe from the saved
# backup, restarts the app. Use this to undo the patch.
#
# Run as Administrator:
#   Start-Process powershell -Verb RunAs -ArgumentList '-ExecutionPolicy','Bypass','-File','D:\pc-monitor-gpu-fix\scripts\restore.ps1'

param(
    [string]$AppExe = "C:\Program Files (x86)\Default Company Name\PC Monitor Setup\PC Monitor.exe",
    [string]$BackupExe
)

$appDir = Split-Path -Parent $AppExe
$appFile = [IO.Path]::GetFileName($AppExe)
$appName = [IO.Path]::GetFileNameWithoutExtension($AppExe)
if (-not $BackupExe) { $BackupExe = Join-Path $appDir "$appFile.installed.bak" }

$id = [System.Security.Principal.WindowsIdentity]::GetCurrent()
$pr = New-Object System.Security.Principal.WindowsPrincipal($id)
if (-not $pr.IsInRole([System.Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Write-Error "Run this script as Administrator."
    exit 1
}

if (-not (Test-Path $AppExe))   { Write-Error "App not found: $AppExe"; exit 1 }
if (-not (Test-Path $BackupExe)) { Write-Error "Backup not found: $BackupExe"; exit 1 }

Write-Host "Restoring $appName from:"
Write-Host "  $BackupExe"
Write-Host "  -> $AppExe"

taskkill /IM "$appFile" /F 2>&1 | Out-Null
Start-Sleep -Seconds 2
Write-Host "stopped $appName"

Copy-Item $BackupExe $AppExe -Force
Write-Host "restored original exe"

Start-Process -FilePath $AppExe
Write-Host "restarted $appName (expect a UAC prompt on direct launch)"
Write-Host "RESTORE=OK"
