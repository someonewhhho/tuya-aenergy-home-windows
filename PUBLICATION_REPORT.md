# Publication preparation report — 2026-11-28

## Delivered

A separate source-only candidate; no files/settings from the working installation were edited. Source manifest, AI instructions, architecture/install/config/adaptation/discovery/security/validation docs, templates, dependency bootstrap, verifier and privacy scanner. At initial preparation no remote or publication existed. The owner subsequently authorized publication; see the status below.



## Changes vs private implementation

Removed fixed battery address, household bridge default and station URL. Added optional validated hardware.json and reference socket name selector. Disabled equipment integrations/widget/browser by default. Disabled legacy AppData migration/deletion. Removed active widget screenshot diagnostic capture from public source. Defaults are unconfirmed, not claimed as user's specs. Preserved read-only inverter/BMS routes and independent optional integrations. No history recorder or unsupported native taskbar menu shipped. MIT license permits commercial use and sale, with required app and upstream notices retained. Separate public instance namespace allows isolated testing beside an existing private app.



## Evidence

- Upstream pinned SDK restore + npm ci + compatibility patch succeeded in public working folder AND fresh archive extraction.

- Nine CLI checks passed in BOTH locations: hardware config (including invalid/null), demo/signature, settings layout, refresh state machine, JBD frame parser, autonomy, notification policy, balance, diagnostics.

- Fresh-extraction startup used no local settings and exited0 after15-second UI smoke test. End working set51,916,800bytes (~49.5MiB). This measures one short run only.

- Private app still running/responding afterward; no real load, inverter or battery setting writes were performed during preparation.

- Manifest scanner0 findings; known original username/path/device identifiers absent from source manifest. Original Git had no commits/tracked files; clean public Git has no commits/remotes.

- Generated DLLs/exe/dependencies/test data excluded from source archive and Git status by allowlist+ignore. Archive contains only manifest files.



## Remaining release gates

This is NOT a complete equipment/security/soak certification. Full real-hardware retest, long-run resource behavior, radio disconnect/IP-change scenarios, fresh second machine, all UI DPI states, and negative response/config fuzzing remain unverified. Exact support depends on protocol; unsupported equipment requires implementation, not automatic AI guarantees. Review contributor attribution and dependency redistribution terms before distribution. The app uses the standard MIT license.

Owner selected MIT; confirm attribution, repository destination and publication separately. No secrets need to be supplied for source publication. Never publish the private project tree or generated data directories.


Free Windows key onboarding added: WSL + upstream QR-login tool, without a paid developer subscription. Documentation/source reviewed; a new account login/key retrieval was not performed. Owner phone authorization remains required.

Publication destination authorized by owner: someonewhhho/tuya-aenergy-home. Display title: Tuya + AEnergy: home. Published publicly on GitHub on 2026-11-28. A fresh anonymous Git clone was compared against all57 original source-manifest files: no missing or extra files, no content differences after newline normalization. Publication used the signed-in GitHub web uploader; no private runtime data was uploaded.

## Windows portable release 0.1.0

Prepared on 2026-11-28 at the owner's request. Packaging uses a clean allowlist, not the working installation. Includes Windows x64 EXE, WebView2 SDK DLLs, patched locked nodetuya0.2.1, official Node.js24.22.3 x64 and upstream notices. System .NET Framework4.7.2+ remains required; the optional Solar page uses separately installed Evergreen WebView2 Runtime. No installer or automatic dependency installation is run by the application.

Evidence: nine CLI checks passed in source and clean ZIP extraction; offline extractor synthetic tests passed; 15-second clean UI smoke test exited0 (~50.4MiB end working set, not a long-term benchmark). Actual extracted EXE window inspected through Windows capture after activation, demonstration label visible, no error dialog. Launched with an unrelated working directory. Bundled Node launched the LAN bridge with PATH containing only Windows directories; harmless unknown-action request returned the expected error without scanning or controlling equipment. Extracted file inventory SHA256s matched. ZIP contains no data/, portable.key or test-results. Source manifest privacy scanner:59 files,0 findings.

This release was tested on the development Windows PC, not a fresh second computer. No renewed physical switching, BLE commissioning, fresh account login or long-duration radio/resource test is claimed. The community EXE is unsigned. See docs/PORTABLE.md for end-user setup and limitations.
