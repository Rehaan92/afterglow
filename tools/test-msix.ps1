# Installs the package made by make-msix.ps1 on a throwaway computer (GitHub's) and tries it. It switches on developer mode, so do not run it on your own.
$ErrorActionPreference = 'Stop'
if (-not $env:GITHUB_ACTIONS) { throw 'Only for GitHub Actions: this changes Windows settings.' }
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path; $files = Join-Path $root 'dist\store\files'; $out = Join-Path $root 'dist\store'
$script:failed = 0; $lines = New-Object Collections.Generic.List[string]
function Note([string]$t) { $lines.Add($t); Write-Host $t }
function Check([string]$name, [bool]$ok, [string]$more = '') { if (-not $ok) { $script:failed++ }; Note "$(if ($ok) { '  ok  ' } else { ' FAIL ' }) $name $more" }

reg add HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\AppModelUnlock /t REG_DWORD /v AllowDevelopmentWithoutDevLicense /d 1 /f | Out-Null
# The checks go into the installed copy only, so that they run with the app's own identity.
dotnet publish (Join-Path $root 'tests\Afterglow.Checks') -c Release -r win-x64 --self-contained -o "$out\checks" -p:PublishSingleFile=false | Select-Object -Last 1
$copy = Join-Path $out 'installed'; Copy-Item $files $copy -Recurse
New-Item -ItemType Directory "$copy\checks" | Out-Null; Copy-Item "$out\checks\*" "$copy\checks" -Recurse
Add-AppxPackage -Register "$copy\AppxManifest.xml"
$p = Get-AppxPackage | Where-Object InstallLocation -eq $copy
Check 'installs' ($null -ne $p) $p.PackageFullName

$log = Join-Path $out 'store-checks.txt'
Invoke-CommandInDesktopPackage -PackageFamilyName $p.PackageFamilyName -AppId Afterglow -Command cmd.exe -Args "/c `"`"$copy\checks\Afterglow.Checks.exe`" store > `"$log`" 2>&1`""
foreach ($i in 1..40) { Start-Sleep 1; if ((Test-Path $log) -and (Get-Content $log -Raw) -match 'passed, \d+ failed') { break } }
$text = if (Test-Path $log) { Get-Content $log } else { 'no output' }
$text | ForEach-Object { Note $_ }
Check 'the checks inside the package passed' ("$text" -match '[1-9]\d* passed, 0 failed')

Start-Process explorer.exe "shell:AppsFolder\$($p.PackageFamilyName)!Afterglow"
foreach ($i in 1..40) { Start-Sleep 1; $run = Get-Process Afterglow -ErrorAction SilentlyContinue; if ($run) { break } }
Start-Sleep 12
$run = Get-Process Afterglow -ErrorAction SilentlyContinue
Check 'opens from the Start menu and keeps running' ($null -ne $run -and $run.Path -like "$copy*")
$appLog = "$env:LOCALAPPDATA\Packages\$($p.PackageFamilyName)\LocalState\log.txt"
if (Test-Path $appLog) { Get-Content $appLog -Tail 12 | ForEach-Object { Note "       log: $_" } }
Check 'nothing unhandled in its log' (-not ((Test-Path $appLog) -and (Select-String $appLog -Pattern 'Unhandled|Media controls' -Quiet)))
if ($run) { Stop-Process -Id $run.Id }
Remove-AppxPackage $p.PackageFullName
if ($script:failed) { "::error title=Store package::$(($lines -join '%0A'))"; exit 1 }
"::notice title=Store package::$(($lines -join '%0A'))"
