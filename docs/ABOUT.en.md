# Tuya + AEnergy: home
[English — main README](../README.md) · [Українська](ABOUT.uk.md) · [Русский](ABOUT.ru.md)

Tuya Desk lets you control compatible Tuya devices and monitor supported inverters and battery systems directly from a Windows PC. It is intended for people who do not want to solder ESP modules, flash their devices, or deploy Linux and Home Assistant just to access everyday controls and readings.

## What it does
- Control supported Tuya sockets, switches and LED strips over LAN or through an optional cloud connection.
- Display electrical measurements and supported temperature/humidity sensor readings.
- Read compatible RWB1 inverter modules and JBD battery BMS over Bluetooth.
- Estimate battery runtime and time to full charge; display configurable notifications.
- Show selected readings in a tray-adjacent overlay or a movable floating widget.
- Keep settings beside the application. Enable only the integrations you need.

## Other equipment and AI-assisted adaptation
RWB1 and JBD BLE are the currently implemented inverter/BMS paths, not the only equipment an adaptation AI should consider. For another inverter, battery or communication module, the AI must identify the model, research available documentation and existing implementations, evaluate local Wi-Fi/Ethernet, Bluetooth, USB/serial, Modbus or an authorized API as appropriate, and implement a separate integration if feasible. Those alternatives are investigation targets, not built-in supported protocols. Verify actual read-only measurements and recovery behavior before claiming success. If connection is blocked, explain the specific limitation and continue investigating authorized free options. Do not change charging limits, BMS protection or firmware without separate owner approval. Compatibility with every device is not guaranteed.

## Free setup on Windows
A paid Tuya developer subscription is not a prerequisite for the documented local-key onboarding route. An external Tuya Local Key helper can use account QR authorization; the Windows guide includes a WSL CLI route, while Docker was used during this project's earlier development. The owner confirms login on their phone. The app's Windows LAN discovery finds endpoints, not secret keys. WSL is a setup environment for the Linux helper, not a required background service for Tuya Desk. The AI should prepare the free workflow, privately transfer the keys and verify local reading rather than simply telling the owner to buy API access. Availability depends on the account/device and upstream service; do not promise universal success.

## Getting started
Download the [portable Windows release](https://github.com/someonewhhho/tuya-aenergy-home/releases/latest), extract the entire **windows-x64-portable.zip** and run **TuyaDesk.exe**. Node.js and Tuya LAN dependencies are included. No build or AI is needed to launch. Configure your own equipment; settings stay in `data/` beside the EXE. See the [main README](../README.md) for requirements and setup.

For AI-assisted adaptation:

Read [README](../README.md) and [AGENTS.md](../AGENTS.md), then give your AI the repository link:
> Install Tuya Desk on Windows for my devices. Research the actual equipment and free authorized connection options, obtain my local keys through the documented workflow, and verify read-only data. Adapt the code if needed. Do not switch loads, alter battery/inverter settings, publish credentials or purchase subscriptions without my approval.

See the [Windows key guide](FREE_LOCAL_KEYS_WINDOWS.ru.md), [adaptation guide](AI_GUIDE.md), [evidence and limitations](DEVELOPMENT_EVIDENCE.ru.md) and [installation guide](INSTALL.md).

This is not a full Home Assistant replacement: there is no equivalent integration catalog or always-on collection while the PC is off. Predictions are estimates. Source is available under [MIT](../LICENSE.md), allowing commercial use and redistribution with the required notices.
