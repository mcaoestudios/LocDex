param([string]$Package)
$ErrorActionPreference='Stop'
$dest=Join-Path $env:LOCALAPPDATA 'LocDex\Runtime\0.177.4'
$exe=Join-Path $dest 'codex.exe'
$hash='A7E945068D6EEE4C2F6FFBAF0E7532FB1F2FBEE787F87C967C0303D81A19B03B'
if ((Test-Path -LiteralPath $exe) -and (Get-FileHash $exe -Algorithm SHA256).Hash -eq $hash) { return }
$stage=New-Item -ItemType Directory (Join-Path $env:TEMP ("LocDex-runtime-"+[guid]::NewGuid()))
try {
    if (!$Package) {
        $Package=Join-Path $stage.FullName 'codex.tgz'
        Invoke-WebRequest -UseBasicParsing 'https://registry.npmjs.org/@openai/codex/-/codex-0.177.4-win32-x64.tgz' -OutFile $Package
    }
    $integrity='DYswDG//5F6E1/a5g16ymZV5lx5/zdhiY0tIMGqj2mYOD2/LO3/ymubqjP/HFdMfYv3Lx30mYrz8Fx/YscL+dg=='
    $expected=[BitConverter]::ToString([Convert]::FromBase64String($integrity)).Replace('-','')
    if ((Get-FileHash $Package -Algorithm SHA512).Hash -ne $expected){throw 'Sandbox package failed integrity check.'}
    & "$env:WINDIR\System32\tar.exe" -xf $Package -C $stage.FullName --strip-components 4 package/vendor/x86_64-pc-windows-msvc/bin/codex.exe
    $file=Join-Path $stage.FullName 'codex.exe'
    if ($LASTEXITCODE -ne 0 -or (Get-FileHash $file -Algorithm SHA256).Hash -ne $hash){throw 'Sandbox binary failed integrity check.'}
    New-Item -ItemType Directory -Force $dest | Out-Null
    Copy-Item -LiteralPath $file -Destination $exe -Force
} finally {
    if ($stage.FullName -eq (Join-Path ([IO.Path]::GetFullPath($env:TEMP)) $stage.Name) -and $stage.Name.StartsWith('LocDex-runtime-')) {
        Remove-Item -LiteralPath $stage.FullName -Recurse -Force
    }
}
