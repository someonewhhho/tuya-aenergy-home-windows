param([string]$Version='0.1.0',[string]$OutputDirectory='')
$ErrorActionPreference='Stop'
if($Version -notmatch '^\d+\.\d+\.\d+$'){throw 'Expected numeric release version'}
$root=Split-Path $PSScriptRoot -Parent
$out=if($OutputDirectory){[IO.Path]::GetFullPath($OutputDirectory)}else{Join-Path $root 'release-output'}
$name="Tuya-AEnergy-home-$Version-windows-x64-portable"
$stage=Join-Path $out $name
if(Test-Path $stage){throw "Stage already exists: $stage. Use a fresh output directory."}
New-Item $out -ItemType Directory -Force | Out-Null
$nodeVersion='24.22.3'
$nodeHash='e612af99f626ab415ea225af6bce5c971feb448cb5cae250bb1c3fa50c5f7d9f'
$cache=Join-Path $root 'packages'
New-Item $cache -ItemType Directory -Force | Out-Null
$download=Join-Path $cache "node-v$nodeVersion-win-x64.zip"
if(-not(Test-Path $download)){
 Invoke-WebRequest "https://nodejs.org/dist/v$nodeVersion/node-v$nodeVersion-win-x64.zip" -OutFile $download -UseBasicParsing
}
if((Get-FileHash $download -Algorithm SHA256).Hash.ToLowerInvariant() -ne $nodeHash){throw 'Node archive checksum mismatch'}
$expanded=Join-Path $cache "node-v$nodeVersion-win-x64"
if(-not(Test-Path $expanded)){Expand-Archive $download -DestinationPath $cache}
& (Join-Path $root 'build.ps1')
if(-not(Test-Path (Join-Path $root 'lan/node_modules/@apocaliss92/nodetuya/dist/index.js'))){throw 'Run scripts/bootstrap.ps1 first'}
New-Item $stage -ItemType Directory | Out-Null
foreach($file in @('TuyaDesk.exe','Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll','WebView2Loader.dll','LICENSE.md','THIRD_PARTY.md','README.md')){
 Copy-Item (Join-Path $root $file) $stage
}
foreach($dir in @('docs','examples','third-party')){Copy-Item (Join-Path $root $dir) $stage -Recurse}
New-Item (Join-Path $stage 'lan/runtime') -ItemType Directory -Force | Out-Null
New-Item (Join-Path $stage 'lan/node_modules/@apocaliss92') -ItemType Directory -Force | Out-Null
Copy-Item (Join-Path $root 'lan/bridge.cjs') (Join-Path $stage 'lan')
New-Item (Join-Path $stage 'scripts') -ItemType Directory -Force | Out-Null
Copy-Item (Join-Path $root 'scripts/extract-rwb1-config.mjs') (Join-Path $stage 'scripts')
Copy-Item (Join-Path $root 'lan/node_modules/@apocaliss92/nodetuya') (Join-Path $stage 'lan/node_modules/@apocaliss92') -Recurse
Copy-Item (Join-Path $expanded 'node.exe') (Join-Path $stage 'lan/runtime')
Copy-Item (Join-Path $expanded 'LICENSE') (Join-Path $stage 'third-party/Node-LICENSE.txt')
$start=Get-Content (Join-Path $root 'docs/PORTABLE.md') -Raw -Encoding UTF8
foreach($doc in @('FREE_LOCAL_KEYS_WINDOWS.ru.md','CONFIGURATION.md')){$start=$start.Replace(']('+$doc+')','](docs/'+$doc+')')}
$start | Set-Content (Join-Path $stage 'START-HERE.md') -Encoding UTF8
@("Tuya + AEnergy: home $Version",'Windows x64 portable',"Node.js $nodeVersion",'nodetuya 0.2.1 (documented compatibility patch)','WebView2 SDK 1.0.4314.35',"Node archive SHA256: $nodeHash") | Set-Content (Join-Path $stage 'VERSION.txt') -Encoding UTF8
if(Test-Path (Join-Path $stage 'data')){throw 'Private data must never be packaged'}
$inventory=Get-ChildItem $stage -Recurse -File | Sort-Object FullName | ForEach-Object {
 $relative=$_.FullName.Substring($stage.Length+1).Replace('\','/')
 '{0}  {1}' -f (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant(),$relative
}
$inventory | Set-Content (Join-Path $stage 'FILES.sha256') -Encoding ASCII
$zip=Join-Path $out ($name+'.zip')
Compress-Archive -LiteralPath $stage -DestinationPath $zip
'{0}  {1}' -f (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant(),(Split-Path $zip -Leaf) | Set-Content ($zip+'.sha256') -Encoding ASCII
Write-Output $zip
