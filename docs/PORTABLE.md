# Windows portable release / Портативная версия

Download the **windows-x64-portable.zip** asset from [GitHub Releases](https://github.com/someonewhhho/tuya-aenergy-home/releases/latest). The GitHub “Source code” archives are for developers.

1. Extract the entire ZIP into a writable folder, for example D:\Apps\Tuya-AEnergy-home. Do not start the EXE inside the archive or copy it away from its DLLs and lan folder.
2. Start **TuyaDesk.exe**. No build, AI, Node/npm installation, Linux or WSL is needed to run the application. This is an unsigned community build; verify its published SHA256 and source before choosing whether to trust it.
3. Configure your own devices, then enable the required sources under Settings / Functions. Integrations and widget are initially disabled. Demonstration values are simulated, not equipment readings. The current interface is Russian.
4. Settings and credentials are created in **data/** beside the EXE. Move/back up the whole application folder. Before updating, exit through the tray and back up data; replace program files while retaining your own data. Never share data or portable.key.

**System requirements:** Windows 10/11 x64 with .NET Framework 4.7.2 or later. Windows Bluetooth LE support and a compatible adapter are needed only for BLE equipment. Node.js and the locked, patched Tuya LAN module are included. There is no background WSL service.

**Optional Solar browser:** requires the Microsoft Evergreen [WebView2 Runtime](https://developer.microsoft.com/en-us/microsoft-edge/webview2/). The ZIP includes the app's WebView2 SDK DLLs, not the browser runtime. Usually Windows 11 already has it. If missing, only the embedded Solar page needs that separate system component; Tuya LAN and BLE do not require it. Nothing is installed automatically.

**Initial Tuya key setup:** if your Local Key is unknown, the free QR helper route uses WSL as described in [FREE_LOCAL_KEYS_WINDOWS.ru.md](FREE_LOCAL_KEYS_WINDOWS.ru.md). This is a separate, one-time provisioning step. Built-in Windows discovery finds devices but does not extract their keys. Known keys can be entered without WSL. Inverter/BMS onboarding is separate and protocol-specific; read [CONFIGURATION.md](CONFIGURATION.md).

For the optional RWB1 offline helper, replace `node` in the source instructions with `./lan/runtime/node.exe`; the extractor is included under scripts/. Never publish the resulting private data file.

## Кратко по-русски

Скачайте архив **windows-x64-portable.zip** в Releases, распакуйте целиком и запустите **TuyaDesk.exe**. Устанавливать приложение, Node.js или обращаться к ИИ для запуска не нужно. Настройки остаются в папке **data** рядом с EXE. Для переноса сохраните всю папку. При обновлении сохраните свою data.

Нужна Windows 10/11 x64 с .NET Framework 4.7.2+. WebView2 Runtime нужен только встроенной странице Solar. WSL нужен отдельному бесплатному помощнику получения неизвестного Tuya Local Key, а не обычной работе приложения. Устройства надо настроить самостоятельно по инструкции; поддержка зависит от протокола. Первые демонстрационные цифры не являются реальными измерениями.

## Українською

Завантажте **windows-x64-portable.zip** з Releases, розпакуйте повністю й запустіть **TuyaDesk.exe**. Встановлювати Node.js або використовувати ШІ для запуску не потрібно. Налаштування зберігаються в **data** поруч з EXE. Під час перенесення збережіть усю папку, під час оновлення — власну data. Потрібна Windows 10/11 x64 з .NET Framework 4.7.2+. WebView2 Runtime потрібен лише вбудованій сторінці Solar; WSL — окремому безкоштовному помічнику отримання невідомого Tuya Local Key.
