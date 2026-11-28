# Tuya + AEnergy: home

Windows desktop app for compatible Tuya devices, inverter and battery monitoring. MIT licensed; adaptable with AI.

[English](docs/ABOUT.en.md) · [Українська](docs/ABOUT.uk.md) · [Русский](docs/ABOUT.ru.md)

Управление совместимыми устройствами Tuya и мониторинг инвертора/аккумулятора из Windows — без пайки ESP и установки Linux/Home Assistant. **WSL для работы и встроенного поиска Tuya не нужен.** [Описание на русском](docs/ABOUT.ru.md).
Portable Windows desktop monitor and controller for selected Tuya LAN/Cloud devices, a compatible RWB1 inverter bridge and a JBD battery BMS. Russian WinForms UI, tray mode, movable widget, battery estimates, energy balance and configurable notifications.

**Open source under the MIT License.** See [LICENSE.md](LICENSE.md). Commercial use, modification, redistribution and sale are permitted with the required copyright and license notices. Hardware support is protocol-specific, not universal.

## Бесплатная настройка Tuya на Windows

Если Local Key неизвестен, основной маршрут — **WSL + бесплатный QR-вход через tuya-local-key**, без платной подписки и developer-проекта. [Пошаговая инструкция для пользователя и ИИ](docs/FREE_LOCAL_KEYS_WINDOWS.ru.md). После переноса ключа Tuya Desk работает в Windows без постоянно запущенного WSL.

## Download and run (no build required)

Download **Tuya-AEnergy-home-0.1.0-windows-x64-portable.zip** from [Windows releases](https://github.com/someonewhhho/tuya-aenergy-home/releases). Extract the whole folder and start **TuyaDesk.exe**. Node.js and Tuya LAN dependencies are included. No AI, npm, Linux or WSL is needed to launch. Windows 10/11 x64 with .NET Framework 4.7.2+ is required; WebView2 Runtime is needed only for the optional Solar browser. Settings stay in data/ beside the EXE. Read the [portable quick start](docs/PORTABLE.md), then configure your own equipment.

Скачайте **windows-x64-portable.zip**, распакуйте целиком и запустите **TuyaDesk.exe**. Сборка и ИИ для запуска не нужны. Настройки хранятся рядом с программой. WSL относится только к отдельному помощнику получения неизвестного Tuya Local Key.

## Build and first start (developers)
Windows 10/11 x64, .NET Framework 4.7.2+, Windows BLE stack and metadata, PowerShell, Node >=20 + npm on PATH. WebView2 runtime needed only for Solar; SDK DLLs needed to build/load this version. No Linux/WSL service required.
1. Put the repository in a user-writable directory, not Program Files.
2. Run `./scripts/bootstrap.ps1` in PowerShell. It downloads pinned WebView2 SDK from NuGet and installs locked LAN dependencies, then applies the documented compatibility patch.
3. Run `./build.ps1`, then `./scripts/verify.ps1`.
4. Start `./TuyaDesk.exe`. Integrations, widget and browser are off by default. Initial demonstration readings are simulated and must not be treated as hardware data.
5. Use Settings > Functions to enable only your integrations. Configure Tuya via Add, RWB1 via Connections. For JBD copy examples/hardware.json to data/hardware.json, fill your BMS address and/or ReferenceSocketName for the socket widget, restart and enable JBD. Never commit data/.

Read [installation](docs/INSTALL.md), [architecture](docs/ARCHITECTURE.md), [configuration](docs/CONFIGURATION.md), [AI adaptation](docs/AI_GUIDE.md), [discovery](docs/DISCOVERY.md), [validation](docs/VALIDATION.md), [security](docs/SECURITY.md), and [dependencies](THIRD_PARTY.md).

Example request for your AI:
> Inspect this repository and AGENTS.md. Install it without controlling physical devices. Identify my Windows network/Bluetooth adapters, ask which equipment I authorize, configure only supported read protocols and show a tested result. Ask privately for credentials, never commit them. Do not change inverter/BMS settings or switch power during testing.

Source code and Windows portable downloads: https://github.com/someonewhhho/tuya-aenergy-home. Read the validation limits before trusting equipment values. Maintainers can create a clean allowlisted ZIP with `./scripts/package.ps1` after bootstrap; generated data/ is never packaged.

## Provenance and commissioning
Read [docs/DEVELOPMENT_EVIDENCE.ru.md](docs/DEVELOPMENT_EVIDENCE.ru.md) before claiming a previously tested workflow. RWB1 AES commissioning is separate from Tuya keys: [docs/RWB1_SETUP.ru.md](docs/RWB1_SETUP.ru.md). Historical Docker QR success and newly documented WSL CLI are distinct evidence. Relay DP6 investigation does not mean production support.

Повторная сверка инструкций: [отчёт](docs/INSTRUCTION_AUDIT.ru.md). Offline RWB1 extractor проверяется командой `node scripts/test-rwb1-extractor.mjs` из корня репозитория; секреты нужны только для реальной настройки владельцем.
