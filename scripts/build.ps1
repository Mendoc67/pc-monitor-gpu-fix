# Builds the patcher (dotnet) and the verifier (Framework csc, x86).
# Output goes to <repo>\artifacts\
$ErrorActionPreference = "Stop"
$repo = Split-Path -Parent $PSScriptRoot
$artifacts = Join-Path $repo "artifacts"
New-Item -ItemType Directory -Path $artifacts -Force | Out-Null

Write-Host "== Building Patcher (dotnet, net10.0) =="
dotnet publish (Join-Path $repo "src\Patcher\Patcher.csproj") -c Release -o $artifacts -nologo
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }

Write-Host "== Building Verify (csc, x86) =="
$csc = "$env:WINDIR\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) { throw "csc.exe not found at $csc (need .NET Framework 4.x)" }
$verifyOut = Join-Path $artifacts "verify.exe"
$verifySrc = Join-Path $repo "src\Verify\Verify.cs"
& $csc /nologo /target:exe /platform:x86 "/out:$verifyOut" $verifySrc
if ($LASTEXITCODE -ne 0) { throw "csc build failed" }

Write-Host ""
Write-Host "Done. Artifacts:"
Write-Host "  $artifacts\Patcher.exe"
Write-Host "  $artifacts\verify.exe"
