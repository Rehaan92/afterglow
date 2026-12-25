# Packs Afterglow for the Microsoft Store: dist\store\Afterglow.msix. Needs the Windows SDK, which GitHub's computers have.
# The names in store\microsoft\identity.json come from Partner Center (Product identity). The Store signs the package itself.
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$out = Join-Path $root 'dist\store'; $files = Join-Path $out 'files'; $images = Join-Path $files 'Images'
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
dotnet publish (Join-Path $root 'src\Afterglow') -c Release -o $files -p:PublishSingleFile=false -p:EnableCompressionInSingleFile=false -p:IncludeNativeLibrariesForSelfExtract=false
if ($LASTEXITCODE) { throw 'The app could not be built.' }
Copy-Item (Join-Path $root 'LICENSE'), (Join-Path $root 'THIRD-PARTY-NOTICES.txt') $files

# Pictures, from the largest frame of the app's icon
Add-Type -AssemblyName System.Drawing
New-Item -ItemType Directory -Force $images | Out-Null
$ico = [IO.File]::ReadAllBytes((Join-Path $root 'src\Afterglow\Assets\afterglow.ico'))
$last = 6 + 16 * ([BitConverter]::ToUInt16($ico, 4) - 1)
$size = [BitConverter]::ToInt32($ico, $last + 8); $at = [BitConverter]::ToInt32($ico, $last + 12)
$tile = [Drawing.Image]::FromStream((New-Object IO.MemoryStream (, [byte[]]$ico[$at..($at + $size - 1)])))
function Save-Picture([string]$name, [int]$w, [int]$h, [double]$part) {
  $b = New-Object Drawing.Bitmap $w, $h, ([Drawing.Imaging.PixelFormat]::Format32bppArgb)
  $g = [Drawing.Graphics]::FromImage($b); $g.InterpolationMode = 'HighQualityBicubic'; $g.PixelOffsetMode = 'HighQuality'
  $s = [Math]::Min($w, $h) * $part
  $g.DrawImage($tile, [float](($w - $s) / 2), [float](($h - $s) / 2), [float]$s, [float]$s)
  $g.Dispose(); $b.Save((Join-Path $images "$name.png"), 'Png'); $b.Dispose()
}
foreach ($scale in 100, 200) {
  Save-Picture "StoreLogo.scale-$scale" (50 * $scale / 100) (50 * $scale / 100) 1
  Save-Picture "Square150x150Logo.scale-$scale" (150 * $scale / 100) (150 * $scale / 100) 0.6
  Save-Picture "Wide310x150Logo.scale-$scale" (310 * $scale / 100) (150 * $scale / 100) 0.6
  Save-Picture "Square44x44Logo.scale-$scale" (44 * $scale / 100) (44 * $scale / 100) 1
}
foreach ($n in 16, 24, 32, 48, 256) { foreach ($kind in 'unplated', 'lightunplated') { Save-Picture "Square44x44Logo.targetsize-${n}_altform-$kind" $n $n 1 } }

$id = Get-Content (Join-Path $root 'store\microsoft\identity.json') -Raw | ConvertFrom-Json
[xml]$project = Get-Content (Join-Path $root 'src\Afterglow\Afterglow.csproj')
$version = "$($project.Project.PropertyGroup.Version | Where-Object { $_ })".Trim() + '.0'      # the Store wants the last part to be 0
$manifest = [IO.File]::ReadAllText((Join-Path $root 'store\microsoft\AppxManifest.xml')).Replace('{Version}', $version)
foreach ($p in $id.PSObject.Properties) { $manifest = $manifest.Replace("{$($p.Name)}", [Security.SecurityElement]::Escape($p.Value)) }
[IO.File]::WriteAllText((Join-Path $files 'AppxManifest.xml'), $manifest)

$sdk = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\10.*\x64\makeappx.exe" -ErrorAction SilentlyContinue | Sort-Object { [version]$_.Directory.Parent.Name } | Select-Object -Last 1
if (-not $sdk) { throw 'The Windows SDK (makeappx.exe) is not on this computer. GitHub makes the package: see .github\workflows\store.yml.' }
Push-Location $files
try {
  & "$($sdk.DirectoryName)\makepri.exe" createconfig /cf "$out\pri.xml" /dq en-US /pv 10.0.0 /o; if ($LASTEXITCODE) { throw 'makepri createconfig failed' }
  & "$($sdk.DirectoryName)\makepri.exe" new /pr $files /cf "$out\pri.xml" /of "$files\resources.pri" /mn "$files\AppxManifest.xml" /o; if ($LASTEXITCODE) { throw 'makepri new failed' }
}
finally { Pop-Location }
& $sdk.FullName pack /d $files /p "$out\Afterglow.msix" /o | Select-Object -Last 3
if ($LASTEXITCODE) { throw 'makeappx failed' }
"Afterglow $version for the Store: $([int]((Get-Item "$out\Afterglow.msix").Length / 1MB)) MB"
