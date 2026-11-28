# Tuya + AEnergy: home

**English** · [Українська](docs/ABOUT.uk.md) · [Русский](docs/ABOUT.ru.md)

Control compatible Tuya devices and monitor supported inverters and batteries from your Windows PC — without soldering ESP modules or setting up a Linux/Home Assistant server.

A portable desktop app with tray mode, a movable widget and configurable notifications. Enable only the integrations you need. The current application interface is in Russian; the language links above switch the documentation language.

## Features

- Control supported Tuya sockets, switches and LED strips over LAN or an optional cloud connection.
- View power, voltage, current and supported temperature/humidity sensor readings.
- Read compatible RWB1 inverter modules and JBD battery BMS over Bluetooth LE.
- Estimate battery runtime and time to full charge, and inspect the energy balance.
- Configure notifications for battery charge, grid voltage, outages and connection changes.
- Customize widget fields, labels, order, appearance and position.
- Keep settings beside the EXE for portable use.

Support depends on the model and protocol. RWB1 and JBD BLE are the implemented inverter/BMS integrations; other modules may require a new adapter. This is not a full Home Assistant replacement and does not collect readings while the PC is off.

## Download and run

1. Download **Tuya-AEnergy-home-0.1.0-windows-x64-portable.zip** from [GitHub Releases](https://github.com/someonewhhho/tuya-aenergy-home/releases/latest). The “Source code” archives are for developers.
2. Extract the entire ZIP into a writable folder and start **TuyaDesk.exe**. Keep the DLLs and the `lan` folder beside it.
3. Configure your own equipment, then enable the required integrations in Settings → Functions. Connections and the widget are disabled initially; demo readings are explicitly simulated.

**No build, AI, Node.js installation or npm is needed to run the release.** Node.js and Tuya LAN dependencies are included. Settings are saved in `data/` beside the EXE. Move the whole folder to transfer the app; preserve your own `data/` when updating.

**Requirements:** Windows 10/11 x64 with .NET Framework 4.7.2 or later. BLE integrations need a compatible Bluetooth LE adapter. Only the optional embedded Solar page needs a separately installed Microsoft WebView2 Runtime. The community EXE is unsigned.

Read the [portable quick start](docs/PORTABLE.md) and [configuration reference](docs/CONFIGURATION.md). Initial device setup is still required; the archive contains no device keys or account credentials.

## Free Tuya setup on Windows

**WSL is not needed to run the app or discover Tuya devices on your LAN.** Built-in discovery runs on Windows and finds endpoints, not Local Keys.

If your Local Key is unknown, the documented free setup route uses **WSL and the tuya-local-key QR-login helper**, without a paid developer subscription or developer project. Approve login on your phone, then transfer the keys privately. WSL is only the helper's setup environment and need not remain running afterward. Known keys can be entered directly.

See the [Windows Local Key guide (Russian)](docs/FREE_LOCAL_KEYS_WINDOWS.ru.md). Availability depends on the account, device and upstream service. RWB1 uses a separate procedure: [RWB1 setup (Russian)](docs/RWB1_SETUP.ru.md).

## Adapt it to your equipment

AI is optional. For equipment that needs investigation or code changes, give your AI the repository and [AGENTS.md](AGENTS.md):

> Help me set up Tuya + AEnergy: home on Windows for my equipment. Identify the models and investigate free, authorized connection options. Configure supported integrations or implement and test a dedicated adapter where feasible. Verify read-only measurements and connection recovery. Keep credentials private. Do not switch physical loads, change inverter/BMS settings, flash firmware or purchase subscriptions without my approval.

Alternative Wi-Fi/Ethernet, Bluetooth, USB/serial, Modbus or API connections are investigation options, not built-in support claims. See the [AI adaptation guide](docs/AI_GUIDE.md) and [development evidence and limitations (Russian)](docs/DEVELOPMENT_EVIDENCE.ru.md).

## Build from source

Development requires Windows 10/11 x64, .NET Framework 4.7.2+, Windows BLE metadata, PowerShell, and Node.js 20+ with npm on PATH.

1. Place the repository in a writable directory.
2. Run `./scripts/bootstrap.ps1` to restore the pinned WebView2 SDK and locked LAN dependencies, then apply the documented compatibility patch.
3. Run `./build.ps1` and `./scripts/verify.ps1`.
4. Start `./TuyaDesk.exe` and configure your own equipment.

Maintainers can create a clean portable ZIP with `./scripts/package.ps1` after bootstrap. Generated `data/` is excluded from releases and must never be committed.

## Documentation

- [Installation and updates](docs/INSTALL.md) · [Configuration](docs/CONFIGURATION.md) · [Device discovery](docs/DISCOVERY.md)
- [Architecture](docs/ARCHITECTURE.md) · [Validation](docs/VALIDATION.md) · [Security](docs/SECURITY.md)
- [Dependencies and notices](THIRD_PARTY.md) · [Instruction audit (Russian)](docs/INSTRUCTION_AUDIT.ru.md)

Battery forecasts are estimates. The first binary release was checked on the development Windows PC; a fresh second computer, long-duration operation and renewed hardware commissioning remain unverified.

## License

[MIT](LICENSE.md). Free to use, modify and redistribute, including commercially, with the required copyright and license notices. Third-party dependencies retain their own terms.
