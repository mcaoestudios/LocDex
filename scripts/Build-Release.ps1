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
# Setup packages everything in the publish directory. Reject machine state or unrelated files.
$root=(Resolve-Path -LiteralPath 'bin\public').Path
$allowed=@('LocDex.exe','LocDex.deps.json','LocDex.runtimeconfig.json','createdump.exe','Install-Sandbox.ps1','VoiceNotices.txt',
    'Assets\favicon.ico','Assets\ggml-base.en-q5_1.bin')
foreach($asset in @('Apache-2.0.txt','OrtLicense.txt','OrtNotices.txt','SHA256.txt','tokenizer.json','model_quantized.onnx',
    'gb_gold.json','gb_silver.json','us_gold.json','us_silver.json')){
    $allowed+="Assets\Kokoro\$asset"
}
foreach($voice in @('af_bella','af_heart','am_fenrir','am_michael','bf_alice','bf_emma','bm_daniel','bm_george')){
    $allowed+="Assets\Kokoro\$voice.bin"
    $allowed+="Assets\Kokoro\Previews\$voice.pcm"
}
foreach($item in Get-ChildItem -LiteralPath $root -File -Force -Recurse){
    $relative=$item.FullName.Substring($root.Length+1)
    if($item.Extension -in '.xml','.pdb'){continue}
    if($relative -match '^(?:(?:runtimes\\win-x64(?:\\native)?|[a-z]{2}(?:-[a-z]+)?)\\)?[^\\]+\.dll$'){continue}
    if($relative -notin $allowed){throw "Unexpected file in publish output. Review before packaging: $relative"}
}
foreach($relative in $allowed){
    if(!(Test-Path -LiteralPath (Join-Path $root $relative) -PathType Leaf)){throw "Missing application file: $relative"}
}
& $compiler /Q installer\LocDex.iss
if($LASTEXITCODE){throw 'Setup compile failed'}
$setup=Get-Item -LiteralPath 'installer\LocDex-Setup-x64.exe'
$hash=(Get-FileHash -Algorithm SHA256 -LiteralPath $setup.FullName).Hash.ToLowerInvariant()
Set-Content -LiteralPath ($setup.FullName+'.sha256') -Value ($hash+'  '+$setup.Name) -Encoding Ascii
Write-Output $hash
