# Dependencies and rights
Microsoft.Web.WebView2 SDK1.0.4314.35 (NuGet pinned): Microsoft license, not relicensed by this project. SDK archive retained locally in ignored packages for terms review. Runtime installed separately. Reference: https://www.nuget.org/packages/Microsoft.Web.WebView2/1.0.4314.35
Windows/.NET4.7.2+, WinRT metadata: platform components, not vendored.
Node>=20 for source development. Windows portable release includes official Node.js24.22.3 x64 node.exe; its complete upstream LICENSE (including bundled third-party notices) is copied to third-party/Node-LICENSE.txt. Package script pins the upstream ZIP SHA256 and verifies it before extraction. Source: https://nodejs.org/dist/v24.22.3/
@apocaliss92/nodetuya0.2.1: MIT per locked npm package. Included fix script changes6699 frame lengths and randomizes IV; run after npm ci, fails on unknown source. Retain upstream MIT notice in binary bundles containing node_modules.
No equipment manuals, original icon, screenshots or binary dependencies copied into public source. Their provenance/rights were not established. Before shipping a binary bundle include actual upstream license texts, copyright notices and inventory of all redistributed dependencies. The app MIT license does not replace third-party license terms.

Actual upstream package notices are included under third-party/. These notices retain original upstream attribution, which is not personal installation data.
