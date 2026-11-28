# Validation record — preparation candidate
## Executed in this preparation
- Original private repository: no tracked files, no HEAD commits. Public copy assembled by allowlist; private install/data not copied or modified.
- Dependency restore in separate public folder from pinned NuGet SDK and npm lockfile; npm reported zero known vulnerabilities for the two-package tree at restore time. This is not proof of absence of vulnerabilities.
- Public C# build succeeded using restored SDK dependencies, not private DLL copies.
- Eight public self-tests passed: protocol/demo signing, settings/layout/widget labels, refresh queue/control, JBD frame decoder, autonomy/charge/fallback, notification thresholds, balance, diagnostics. These are synthetic/local tests, not real device command tests.
- Public defaults disable inverter, BMS, Tuya polling, Solar and widget. Unconfigured JBD address stays empty. Battery passport default marked unconfirmed.
- A separate --smoke-test starts actual Dashboard with blank portable data and runs the UI loop15s, disposes it, writes ignored test-results/smoke.txt. No radio/device commands authorized; no private AppData migration. This checks startup/basic idle/dispose, not a memory leak soak test.
- Source manifest scan checks personal paths, literal MACs, station links and suspicious credential assignments. Heuristics and manual exclusion review are complementary.

## Earlier private installation evidence (not retested for this public candidate)
Concurrent RWB1/JBD readings and Tuya LAN socket readings were observed during development. Windows taskbar overlay was visually captured with live readings. Native taskbar embedding attached successfully but displayed blank: public UI does not offer it. This evidence is limited to one installation/protocol combination and is not certification for another model.

## Preparation run evidence
Pinned SDK download and npm ci/compatibility patch completed from upstream, without copying installed DLLs or user configuration. Nine CLI checks passed, including malformed/absent JBD configuration, parser, refresh, widget settings, estimates and policies. Safe demonstration Send uses DemoSocket, no equipment commands. A 15-second automatic clean-start smoke run exited0; end working set51,785,728bytes (~49MiB), not a soak test. Public smoke uses its own data folder and separate mutex; private app remained responsive. Heuristic privacy scan of publication manifest found0 matches. Scan is not a guarantee against all possible secret formats.

## NOT verified
Multi-day memory/CPU stability, clean external PC/.NET-only installation, Windows versions other than current host, actual radio loss/reconnect under controlled lab conditions, router IP changes, absent adapter on separate host, new battery/inverter models, every UI page live at all DPI levels, every malformed response/configuration, all cloud-region entitlements, real load switching/color control, firmware settings (never modified), successful device-history import (not implemented).
Build/preview/self-tests do not replace live visual checks. Hidden native TextBox/NumericUpDown previews use text fallback; they establish layout only.

## Acceptance plan before a hardware release
Use a second Windows user/VM and writable folder, bootstrap/build/verify/smoke from source. Enable integrations one at a time with owner-authorized read-only endpoints. Exercise radio removal, stale samples, adapter return and router DHCP changes without switching loads. Observe CPU/private bytes over hours and stop if reconnection loops accelerate. Confirm formulas against battery specs and independent measured readings. Test actual control only after explicit owner consent with a safe noncritical load. Record model/firmware and sanitized fixtures, not credentials.

Final source archive extraction: bootstrap, all nine checks and15s smoke passed; working set51,916,800bytes; exit0. See PUBLICATION_REPORT.md.

Повторная сверка инструкций: [отчёт](INSTRUCTION_AUDIT.ru.md). Offline RWB1 extractor проверяется командой `node scripts/test-rwb1-extractor.mjs` из корня репозитория; секреты нужны только для реальной настройки владельцем.
