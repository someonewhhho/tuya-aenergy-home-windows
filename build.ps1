param([string]$OutputName = 'TuyaDesk.exe')
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    $frameworkDir = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
    $metadataDir = Join-Path $env:WINDIR 'System32\WinMetadata'
    $references = @('/r:System.Web.Extensions.dll', '/r:System.Security.dll', '/r:System.Windows.Forms.DataVisualization.dll',
        '/r:Microsoft.Web.WebView2.Core.dll', '/r:Microsoft.Web.WebView2.WinForms.dll')
    foreach ($name in @('Windows.Devices', 'Windows.Foundation', 'Windows.Storage')) {
        $references += '/r:' + (Join-Path $metadataDir ($name + '.winmd'))
    }
    foreach ($name in @('System.Runtime', 'System.Runtime.WindowsRuntime', 'System.Runtime.InteropServices.WindowsRuntime')) {
        $references += '/r:' + (Join-Path $frameworkDir ($name + '.dll'))
    }
    & (Join-Path $frameworkDir 'csc.exe') /nologo /codepage:65001 /target:winexe /platform:x64 /optimize+ `
         ('/out:' + $OutputName) $references `
        HardwareOptions.cs ForecastPanel.cs FullRefreshRequest.cs JbdBleClient.cs SettingsWindow.cs AppStorage.cs TuyaCloud.cs TuyaLan.cs TuyaDesk.cs TuyaVisuals.cs SolarWindow.cs InverterLocal.cs TaskbarMeters.cs InverterBalance.cs AutonomyForecast.cs InverterNotifications.cs AppFeatures.cs ConnectionDiagnostics.cs
    if ($LASTEXITCODE -ne 0) { throw 'Не удалось собрать Tuya Desk' }
}
finally { Pop-Location }
