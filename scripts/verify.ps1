$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
foreach($flag in @('--hardware-self-test','--self-test','--settings-self-test','--refresh-self-test','--jbd-self-test','--autonomy-self-test','--notifications-self-test','--balance-self-test','--diagnostics-self-test')){
 $p=Start-Process (Join-Path $root 'TuyaDesk.exe') -ArgumentList $flag -PassThru -WindowStyle Hidden
 if(-not $p.WaitForExit(30000)){Stop-Process -Id $p.Id;throw "Timeout $flag"}
 if($p.ExitCode -ne 0){throw "Failed $flag code $($p.ExitCode)"}
 Write-Output "$flag PASS"
}

& node.exe (Join-Path $PSScriptRoot "test-rwb1-extractor.mjs")
if($LASTEXITCODE -ne 0){throw "Offline extractor test failed"}
