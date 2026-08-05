# Elevated deploy: stop the app -> verify the patched exe -> back up the
# installed exe -> install the patched exe -> restart the app.
#
# Run this as Administrator (it needs the SDK driver and a Program Files write):
#   Start-Process powershell -Verb RunAs -ArgumentList '-ExecutionPolicy','Bypass','-File','D:\pc-monitor-gpu-fix\scripts\deploy.ps1'
#
# Parameters:
#   -AppExe        Installed app exe (default below)
#   -PatchedExe    Exe produced by Patcher.exe
#   -VerifyExe     Built verifier (artifacts\verify.exe)
#   -ArtifactsDir  Directory holding the patched exe and verifier (defaults to <repo>\artifacts)
#   -ResultFile    Where the deploy/verify report is written

param(
    [string]$AppExe = "C:\Program Files (x86)\Default Company Name\PC Monitor Setup\PC Monitor.exe",
    [string]$PatchedExe,
    [string]$VerifyExe,
    [string]$ArtifactsDir,
    [string]$ResultFile
)

$ErrorActionPreference = "Continue"
$appDir = Split-Path -Parent $AppExe
$appName = [IO.Path]::GetFileNameWithoutExtension($AppExe)
$appFile = [IO.Path]::GetFileName($AppExe)

if (-not $ArtifactsDir) {
    $repo = Split-Path -Parent $PSScriptRoot
    $ArtifactsDir = Join-Path $repo "artifacts"
}
if (-not $PatchedExe) { $PatchedExe = Join-Path $ArtifactsDir "$appFile.patched" }
if (-not $VerifyExe)  { $VerifyExe  = Join-Path $ArtifactsDir "verify.exe" }
if (-not $ResultFile) { $ResultFile = Join-Path $ArtifactsDir "deploy_result.txt" }

$verifyResult = Join-Path $ArtifactsDir "verify_result.txt"
$backup = Join-Path $appDir "$appFile.installed.bak"

$log = New-Object System.Collections.Generic.List[string]
function W($m) { $script:log.Add($m) }

W "=== deploy started $(Get-Date -Format o) ==="
W "AppExe=$AppExe"
W "PatchedExe=$PatchedExe"
W "VerifyExe=$VerifyExe"

if (-not (Test-Path $AppExe)) { W "FATAL: app not found: $AppExe"; $log | Out-File -FilePath $ResultFile -Encoding UTF8; exit 1 }
if (-not (Test-Path $PatchedExe)) { W "FATAL: patched exe not found: $PatchedExe"; $log | Out-File -FilePath $ResultFile -Encoding UTF8; exit 1 }
if (-not (Test-Path $VerifyExe)) { W "FATAL: verify.exe not found: $VerifyExe"; $log | Out-File -FilePath $ResultFile -Encoding UTF8; exit 1 }

taskkill /IM "$appFile" /F 2>&1 | Out-Null
Start-Sleep -Seconds 2
W "stopped $appName"

Copy-Item (Join-Path $appDir "cpuidsdk.dll") $ArtifactsDir -Force
W "copied cpuidsdk.dll to $ArtifactsDir"

$p = Start-Process -FilePath $VerifyExe -ArgumentList "`"$PatchedExe`" `"$verifyResult`"" -Wait -PassThru
W "verify exit=$($p.ExitCode)"

$ok = $false
$okFan = $false
$gput0 = ""
if (Test-Path $verifyResult) {
    $content = Get-Content -Path $verifyResult -Raw -Encoding UTF8
    if ($content -match "GPUT\.Count=(\d+)") {
        $count = [int]$Matches[1]
        W "GPUT.Count=$count"
        if ($count -gt 0) { $ok = $true }
    }
    if ($content -match "FansRPM2\.Count=(\d+)") {
        $fcount = [int]$Matches[1]
        W "FansRPM2.Count=$fcount"
        if ($fcount -gt 0) { $okFan = $true }
    }
    if ($content -match "GPUT\[0\] sensor = (.+)") {
        $gput0 = $Matches[1]
        W "GPUT[0] sensor=$gput0"
    }
    foreach ($line in (Get-Content -Path $verifyResult -Encoding UTF8)) { W "  VERIFY: $line" }
} else {
    W "verify_result.txt missing"
}

$ok = $ok -and $okFan

if ($ok) {
    if (-not (Test-Path $backup)) {
        Copy-Item $AppExe $backup -Force
        W "backed up installed exe to $backup"
    } else {
        W "backup already exists: $backup"
    }
    Copy-Item $PatchedExe $AppExe -Force
    W "installed patched exe"
    Start-Process -FilePath $AppExe
    W "restarted $appName"
    W "DEPLOY=OK"
} else {
    W "verification failed; NOT deploying"
    Start-Process -FilePath $AppExe
    W "restarted original $appName"
    W "DEPLOY=FAIL_VERIFY"
}

W "=== deploy finished ==="
$log | Out-File -FilePath $ResultFile -Encoding UTF8
