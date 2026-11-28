$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
$version='1.0.4314.35'
$cache=Join-Path $root 'packages'
New-Item -ItemType Directory -Force $cache | Out-Null
$archive=Join-Path $cache 'webview2.zip'
Invoke-WebRequest "https://api.nuget.org/v3-flatcontainer/microsoft.web.webview2/$version/microsoft.web.webview2.$version.nupkg" -OutFile $archive
$expanded=Join-Path $cache 'webview2'
Expand-Archive -LiteralPath $archive -DestinationPath $expanded -Force
foreach($name in @('Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll')){Copy-Item (Join-Path $expanded "lib/net462/$name") $root -Force}
Copy-Item (Join-Path $expanded 'runtimes/win-x64/native/WebView2Loader.dll') $root -Force
Push-Location (Join-Path $root 'lan')
try{ & npm.cmd ci --ignore-scripts;if($LASTEXITCODE -ne 0){throw 'npm ci failed'};& node.exe fix-nodetuya.cjs;if($LASTEXITCODE -ne 0){throw 'LAN patch failed'}}finally{Pop-Location}
