# Registers a Task Scheduler entry that starts PC Monitor at logon with
# elevated privileges and WITHOUT a UAC prompt.
#
# The app's manifest requests requireAdministrator, so Windows shows a UAC
# prompt on every direct launch. A scheduled task with RunLevel=Highest runs
# the app in the user's interactive session at logon and does not prompt.
#
# Usage (run as Administrator once):
#   Start-Process powershell -Verb RunAs -ArgumentList '-ExecutionPolicy','Bypass','-File','D:\pc-monitor-gpu-fix\scripts\autostart.ps1'
# Remove again with:
#   ... -ArgumentList '-ExecutionPolicy','Bypass','-File','D:\pc-monitor-gpu-fix\scripts\autostart.ps1','-Uninstall'

param(
    [switch]$Uninstall,
    [string]$AppExe = "C:\Program Files (x86)\Default Company Name\PC Monitor Setup\PC Monitor.exe",
    [string]$TaskName = "PC Monitor"
)

if ($Uninstall) {
    Unregister-ScheduledTask -TaskName $TaskName -Confirm:$false -ErrorAction SilentlyContinue
    Write-Host "Removed scheduled task '$TaskName'."
    return
}

if (-not (Test-Path $AppExe)) { Write-Error "App not found: $AppExe"; exit 1 }

$id = [System.Security.Principal.WindowsIdentity]::GetCurrent()
$pr = New-Object System.Security.Principal.WindowsPrincipal($id)
if (-not $pr.IsInRole([System.Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Write-Error "Run this script as Administrator (needed once to register the task)."
    exit 1
}

$appDir = Split-Path -Parent $AppExe
$user = "$env:USERDOMAIN\$env:USERNAME"

$action = New-ScheduledTaskAction -Execute $AppExe -WorkingDirectory $appDir
$trigger = New-ScheduledTaskTrigger -AtLogOn -User $user
$principal = New-ScheduledTaskPrincipal -UserId $user -LogonType Interactive -RunLevel Highest
$settings = New-ScheduledTaskSettingsSet `
    -StartWhenAvailable `
    -AllowStartIfOnBatteries `
    -DontStopIfGoingOnBatteries `
    -ExecutionTimeLimit ([TimeSpan]::Zero) `
    -MultipleInstances IgnoreNew

Register-ScheduledTask -TaskName $TaskName -Action $action -Trigger $trigger -Principal $principal -Settings $settings -Force | Out-Null

Write-Host "Registered task '$TaskName':"
Write-Host "  Action : $AppExe (working dir $appDir)"
Write-Host "  Trigger: at logon of $user"
Write-Host "  RunLevel: Highest (no UAC prompt)"
Write-Host ""
Write-Host "Test it now without rebooting:"
Write-Host "  Start-ScheduledTask -TaskName '$TaskName'"
Write-Host "Remove it later:  -Uninstall"
