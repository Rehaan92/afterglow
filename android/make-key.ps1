# Makes the key that signs the Android app, and helps you give it to GitHub. Run it once and keep the folder it makes:
# phones only accept updates signed with the same key.
param([string]$Folder = (Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'Afterglow signing key'), [switch]$NoGitHub)
$ErrorActionPreference = 'Stop'

$key = Join-Path $Folder 'afterglow.p12'
$passwordFile = Join-Path $Folder 'password.txt'
if ((Test-Path $key) -and (Test-Path $passwordFile)) { "Using the key that is already in $Folder" }
else {
    $openssl = @((Get-Command openssl -ErrorAction SilentlyContinue).Source, "$env:ProgramFiles\Git\usr\bin\openssl.exe", "$env:ProgramFiles\Git\mingw64\bin\openssl.exe") |
        Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
    if (-not $openssl) { throw 'openssl was not found. It comes with Git for Windows.' }
    New-Item -ItemType Directory -Force $Folder | Out-Null
    $bytes = New-Object byte[] 24
    [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
    $env:AFTERGLOW_PASSWORD = -join ($bytes | ForEach-Object { $_.ToString('x2') })
    $private = Join-Path $Folder 'private.tmp'
    $public = Join-Path $Folder 'public.tmp'
    # openssl reports progress on the error stream, which must not count as a failure.
    $ErrorActionPreference = 'Continue'
    try {
        & $openssl req -x509 -newkey rsa:4096 -sha256 -days 12000 -subj '/CN=Afterglow' -passout env:AFTERGLOW_PASSWORD -keyout $private -out $public 2>$null
        if ($LASTEXITCODE -eq 0) { & $openssl pkcs12 -export -name afterglow -inkey $private -passin env:AFTERGLOW_PASSWORD -in $public -out $key -passout env:AFTERGLOW_PASSWORD 2>$null }
        $worked = $LASTEXITCODE -eq 0 -and (Test-Path $key)
        if ($worked) { [IO.File]::WriteAllText($passwordFile, $env:AFTERGLOW_PASSWORD) }
    }
    finally {
        Remove-Item $private, $public -ErrorAction SilentlyContinue
        Remove-Item Env:AFTERGLOW_PASSWORD
    }
    if (-not $worked) { throw 'openssl could not make the key.' }
    "Made the key in $Folder"
    'Keep a copy of that folder somewhere safe, and never share it.'
}
if ($NoGitHub) { return }

$page = 'https://github.com/Rehaan92/afterglow/settings/secrets/actions'
$values = [ordered]@{ ANDROID_KEY = [Convert]::ToBase64String([IO.File]::ReadAllBytes($key)); ANDROID_KEY_PASSWORD = [IO.File]::ReadAllText($passwordFile) }
$looks = @{ ANDROID_KEY = 'a very long text that fills the whole box and starts with MII'; ANDROID_KEY_PASSWORD = 'one line of 48 letters and numbers' }
Start-Process $page
foreach ($name in $values.Keys) {
    ''
    "---- $name ----"
    "On GitHub, click the pencil next to $name. If it is not in the list, choose New repository secret and type that name."
    'Click in the empty Secret box there, then come back here.'
    do {
        # Copied only now, so that something copied earlier cannot end up in the box.
        Read-Host 'Press Enter to copy the value' | Out-Null
        Set-Clipboard $values[$name]
        "Copied. Press Ctrl+V in the Secret box on GitHub. You should see $($looks[$name])."
        $answer = Read-Host 'Saved it on GitHub? Type y and press Enter. To copy it again, just press Enter'
    } until ($answer -match '^\s*y')
}
Set-Clipboard ' '
''
'Done. The app can now be signed and published.'
