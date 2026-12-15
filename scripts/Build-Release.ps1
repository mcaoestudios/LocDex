$ErrorActionPreference='Stop'
Set-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
if(Test-Path -LiteralPath 'bin\public'){throw 'Use a clean release checkout so stale files cannot enter setup.'}
$compiler=Get-Command ISCC.exe -ErrorAction SilentlyContinue
if($compiler){$compiler=$compiler.Source}else{$compiler=Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe'}
if(!(Test-Path -LiteralPath $compiler)){throw 'Install Inno Setup 6.'}
dotnet publish -c Release -r win-x64 --self-contained true -p:DebugType=None -p:DebugSymbols=false -o bin/public
if($LASTEXITCODE){throw 'Publish failed'}
dotnet bin/public/LocDex.dll --check
if($LASTEXITCODE){throw 'Self-check failed'}
& $compiler /Q installer\LocDex.iss
if($LASTEXITCODE){throw 'Setup compile failed'}
$setup=Get-Item -LiteralPath 'installer\LocDex-Setup-x64.exe'
$hash=(Get-FileHash -Algorithm SHA256 -LiteralPath $setup.FullName).Hash.ToLowerInvariant()
Set-Content -LiteralPath ($setup.FullName+'.sha256') -Value ($hash+'  '+$setup.Name) -Encoding Ascii
Write-Output $hash
