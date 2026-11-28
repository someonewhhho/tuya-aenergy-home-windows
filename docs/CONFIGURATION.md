# Configuration reference
All runtime files live beside the exe in data/. No file is needed to build. Folder must be writable. Examples are templates, not active configuration.

| File | Parameters / meaning |
|---|---|
| hardware.json | JbdAddress: optional12hex BLE address, colons/hyphens accepted; empty/invalid disables direct JBD reads. Restart after editing. No auto pairing/key extraction. |
| features.json | Inverter,Bms,TuyaPolling,Solar,Widget: enabled flags, defaultfalse in public build. Forecast,Balance,Notifications defaulttrue but require data. History/Graphs legacyfalse, no recorders. UI Functions saves these flags. |
| inverter-local.dat | Encrypted InverterConnection Address(6bytes),Key and IV(each16bytes encoded32hex). Configure through Connections; optional for Tuya-only. |
| lan.dat | Encrypted collection of LanProfile: Name,Id,Host IPv4,Key16UTF8 bytes,Version3.1..3.5,SwitchDp,Metering,DeviceType(0switch/1LED20..24/2LED1..5/3sensor),TemperatureDp,HumidityDp,TemperatureScale,HumidityScale. Use Add local device. |
| connection.dat | Encrypted cloud region index0..6,AccessID,AccessSecret,UID; use Add Cloud, save optional. Regions listed in TuyaCloud. |
| portable.key | Random64byte credential encryption/authentication key; created as needed. Keep with encrypted files for backup; do not publish. |
| autonomy.json | CapacityAh>0,NominalVoltage>0,ReservePct0..99,EfficiencyPct>0..100,IdleWatts>=0,Confirmed flag. UI validates ranges; values should come from owner's battery/inverter specs. Direct JBD uses measured remaining/full capacity when fresh. |
| notifications.json | Enabled; GridLost/GridBack/LinkLost/LinkBack; LowEnabled/LowPercent1..99; HighEnabled/HighPercent1..100; LowVoltageEnabled/LowVoltage and HighVoltageEnabled/HighVoltage (50..300V UI); DisplaySeconds3..120; CustomPosition,MonitorDevice,OffsetX,OffsetY; EventColors map event name to ARGB integer. Use UI rather than hand-edit locale-sensitive event keys. Lower enabled threshold must be below upper. |
| widget-fields.json | Schema3; InvMask9bits/RozeMask2bits; InvOrder/RozeOrder indexes; InvNames9/RozeNames2 (null default, empty no label); RozeSelected; CombineOutput; FontSize8..16,Bold,Spacing4..20,OpacityPercent30..100 floating only,ShowAge,TextArgb,AccentArgb. EmbeddingUnavailable legacy compatibility flag; native embedding is not exposed. |
| widget-layout.txt | floating boolean, X,Y, legacy embedding flag ignored. Position clamped to a working monitor. |
| solar-start.txt / solar-theme.txt | Optional portal URL and theme; permitted portal checks in SolarWindow.TryStartPage. No station URL shipped. |
| inverter-diagnostics.log | Local bounded error log; may contain device details. Export only after redaction. |

No special Wi-Fi adapter ID is required. Windows BLE adapter/driver must expose GATT. Different inverter/BMS protocols require code changes; changing only an address does not establish compatibility. Roze is a socket-view name convention in current Dashboard.UpdateTaskbarRoze; rename to Roze for automatic socket widget selection, or adapt selector before supporting multiple sockets. This is a remaining UX limitation, not a hidden device ID.

ReferenceSocketName in hardware.json: exact friendly name of the Tuya socket used by the socket widget. Empty disables that source. It is a name selector, not a deviceID; duplicate friendly names must be avoided. Restart after editing.
