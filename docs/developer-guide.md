# Developer Guide

This document covers local development, packaging, and release-related references for WindowThumbWall.

## Contribution and Integration

External contributors may submit unsigned commits. Maintainers preserve the
author and commit history in the original pull request. Any maintainer
correction goes onto that pull request as a signed commit. The maintainer
completes the required testing, waits for the automated review of the final
head, and resolves actionable feedback before merging.

Use a normal merge commit and verify that GitHub reports its signature as
valid. Read back both parents and confirm the original contributor commits
are ancestors of the resulting `main`. The maintainer exception applies to
the signature rule on pull requests. The other branch protections still
apply. See GitHub's [ruleset bypass documentation](https://docs.github.com/en/repositories/configuring-branches-and-merges-in-your-repository/managing-rulesets/creating-rulesets-for-a-repository#granting-bypass-permissions-for-your-branch-or-tag-ruleset).

## Environment Requirements
- Windows 10 or 11
- .NET 10 SDK as pinned in [global.json](../global.json)
- Visual Studio 2022 or later for the easiest local debugging experience
- WiX Toolset v7 for MSI packaging, installed with `winget install --id WiXToolset.WiXCLI --exact --accept-source-agreements --accept-package-agreements`

## Project Layout
- [WindowThumbWall.csproj](../WindowThumbWall.csproj): main WPF desktop application
- [MainWindow.xaml.cs](../MainWindow.xaml.cs): main UI behavior and interaction flow
- [ThumbnailSlot.cs](../ThumbnailSlot.cs): thumbnail slot lifecycle and rendering behavior
- [ThumbHost.cs](../ThumbHost.cs): host for DWM thumbnail content
- [NativeMethods.cs](../NativeMethods.cs): Win32 and DWM interop declarations
- [AppState.cs](../AppState.cs): local state persistence
- [packaging/](../packaging): packaging scripts, manifests, release metadata generator, and installer assets
- [docs/](.): policy and process documentation

## Run Locally

### Deliberate Interactive Use
When you intentionally want to interact with or debug the desktop app, use Visual Studio:

1. Open [WindowThumbWall.sln](../WindowThumbWall.sln).
2. Set WindowThumbWall as the startup project.
3. Press F5 to debug or Ctrl+F5 to run.

You can also deliberately launch the unpackaged app from a terminal:

```powershell
dotnet run --project WindowThumbWall.csproj
```

### Agent Verification And Debugging
Use [Build And Test Split](#build-and-test-split) for checks that can run without a window. Use the development launcher for checks that need the unpackaged application window:

```powershell
dotnet build .\WindowThumbWall.csproj -c Release
.\packaging\start-development.ps1 -Preflight
$launch = .\packaging\start-development.ps1
$launch | Select-Object ProcessId, DisplayDevice, StatePath
```

Use PowerShell 7. The launcher resolves the Windows display device for Display 3, seeds the initial position before the first window is shown, suppresses activation for that first show, and writes each launch to a separate state directory. Pass `-StateSeedPath` to start with a copy of a test fixture or `-ExecutablePath` for a different build. When debugging a running development build, attach to the returned `ProcessId` from an existing debugger session. Use the returned path and process to inspect and clean up your own test instance.

If Display 3 is unavailable or the current foreground window occupies it, the launcher refuses to start. Continue the checks that can run without a window. Do not force focus or synthesize user input. When a check requires source-window activation, use a deliberate, valid action through the running app and record the result. For installed-package verification, use an isolated Windows user or guest and the package checklist below.

For an explicitly authorized on-screen check on a machine with exactly one active display, the launcher also has an opt-in single-monitor mode:

```powershell
.\packaging\start-development.ps1 -SingleMonitor -Preflight
$launch = .\packaging\start-development.ps1 -SingleMonitor
```

This mode can show and activate the test window on the current foreground display, and still uses a new isolated settings directory. Obtain the user's permission before using it. It refuses to run with zero or multiple displays, and cannot be combined with `-DisplayDevice`. The default Display 3 mode and its foreground protection are unchanged. For unattended checks that need focus, use an isolated Windows guest with its own interactive session. Never use this switch as a fallback on the host desktop. The launcher rechecks display identity, geometry, DPI and foreground placement just before creating the process. If the configuration changes, repeat preflight. After the test process exits, remove only the returned profile directory for that run.

In an unpackaged run, the saved notification preference remains configurable, but notification attention is unavailable. Settings shows that packaged app identity is required.
A healthy installed MSIX session uses notification-change events and a 5-second follow-up reconciliation window for near-term toast updates; a 30-second monitor checks permission only. If event subscription fails with RPC HRESULT `0x800706BE` after the initial baseline, the listener enters process-latched snapshot-only recovery. It reads immediately, then every 4 seconds after successful reads; consecutive read failures back off through 4, 8, 16, and 30 seconds. At most one read runs at a time. Recovery does not automatically resubscribe to events, and its snapshots can miss short-lived notifications. Turning the preference off and on starts a fresh baseline but remains snapshot-only until the process exits.

### Shared crop checks

Test both removal orders and restart with a new source process. Remove the registered tile first and verify that the surviving crop reconnects once without a duplicate placeholder. Repeat after reordering and registering the source again.

Restore a version 2 tile without an identity via its application rule, add a second tile, save, then restart the source and wall. Both tiles should reconnect to the same unambiguous source. With two indistinguishable candidates, verify that the wall waits for a choice.

## Build And Test Split
Use the supported command split below when working locally.

### App Build
```powershell
dotnet build .\WindowThumbWall.csproj -c Release
```

### Tests
`--no-build` assumes the test project binaries already exist. From a clean CLI state, build the test project once before using the command below.

```powershell
dotnet build .\WindowThumbWall.Tests\WindowThumbWall.Tests.csproj -c Release
```

```powershell
dotnet test .\WindowThumbWall.Tests\WindowThumbWall.Tests.csproj -c Release --no-build
```

## Taskbar-Like Automatic Addition Order

Automatic windows fill their planned position in the wall while preserving the relative order of existing slots. A saved manual slot remains available for correction while its source is missing. An app-wide rule can fill a uniquely matching legacy placeholder when the saved and eligible live titles agree. Competing claims remain unresolved.

Use **Choose window** on a live or unresolved slot to replace its target. A new DWM registration must succeed before the app replaces the existing display. **Remove wall slot** removes the layout entry. Its specific auto-add rule stays available in the sidebar and can show its slot again. **Remove rule** removes the registration and keeps the slot.

The current settings schema is version 4. On the first save after loading older settings, the app preserves the original bytes before writing the new format: unversioned settings use `state.json.pre-v2.bak`, version 2 uses `state.json.pre-v3.bak`, and version 3 uses `state.json.pre-v4.bak`. Version 2 and 3 backups are named for the next schema after the source version, even when upgrading directly to version 4. For version 2 or 3 settings, a SHA-256-suffixed backup preserves a different original if the usual backup name is already in use. For unversioned settings, a conflicting `pre-v2` backup causes the save to fail without overwriting either file. Older app versions cannot read version 4 settings. If version 3 tiles in a shared crop group have differing source anchors or binding evidence, both remain in the layout and require an explicit shared-source choice rather than an automatic match.

A failed save appears below the thumbnail wall, including when the sidebar is collapsed. Retry a transient failure there. If another instance saved a newer revision, save a recovery copy before restarting. A temporary file-sharing lock serializes writes to the same settings path across Windows sessions.

Automatic addition has one persistent in-memory ordering tracker for the lifetime of the running application. At startup, the application seeds already-open eligible windows from the available Z-order state as a deterministic best-effort approximation. Windows observed through later Shell Hook create notifications are appended in observed creation order; destroy notifications remove them, so a reused numeric HWND receives a new position.

The tracker is not rebuilt from the changing Z order on refresh. Candidate selection is separate: already monitored HWNDs are excluded before automatic insertion, so automatic maintenance never moves existing slots. Registered applications remain the outer ordering group in their configured registration order, while windows within each group use the tracker order. A window observed while hidden has its position retained until it later becomes eligible for the window list.

Windows does not provide a supported API for enumerating the exact taskbar-item order. Manual taskbar rearrangement after WindowThumbWall starts is therefore not tracked. Do not add Explorer-private COM usage, taskbar scraping, undocumented Explorer internals, or UI Automation to simulate that capability. Each observed HWND lifetime gets its own in-memory order entry. When Windows destroys a source, a manual saved slot remains at its wall position as an unresolved cell; an automatically added cell is removed. A reused numeric HWND receives a new observed lifetime and is not treated as the previous source. The tracker itself does not survive restart; saved manual slots do, and are restored without automatic rearrangement. Use **Choose window** to bind a deliberate live replacement to an unresolved slot. The current handle, process, class, and observed lifetime are checked before the replacement is accepted, and the existing DWM registration is replaced only after the new registration succeeds.

The existing WPF-window Shell Hook is the event source. It is registered once after the main HWND exists and deregistered from `Closed`. `HSHELL_WINDOWCREATED` and `HSHELL_WINDOWDESTROYED` only update the tracker; the existing activation, redraw, and flash handling remains on the WPF thread.

### Runtime Acceptance Checklist

Use an isolated state file so normal user configuration is untouched:

```powershell
$acceptanceRoot = Join-Path $PWD "artifacts\taskbar-auto-add-order-acceptance"
New-Item -ItemType Directory -Force $acceptanceRoot | Out-Null
$env:WINDOWTHUMBWALL_STATE_PATH = Join-Path $acceptanceRoot "state.json"
```

Verify post-start `A, B, C` ordering; closing B then creating D (`A, C, D`); preservation of a manual monitored-slot order; two registered applications created in interleaved order; restart with saved slots; deterministic best-effort ordering for windows that predate startup; and regressions for manual add/removal, application/slot dragging, attention behavior, and clean hook shutdown/reopen. Read the isolated `state.json` as objective slot-order evidence.

### Packaging Build
```powershell
.\packaging\build-msix.ps1 -Configuration Release
```

`packaging/WindowThumbWall.Package.wapproj` is built with Visual Studio MSBuild/Desktop Bridge tooling. Plain `dotnet build` is not the supported packaging path in this repo/environment.

### Install The Local Test MSIX
After building the MSIX locally, install the newest signed test package with:

```powershell
.\packaging\install-msix.ps1
```

### Isolated Package Build, Install, And Launch
Use this script only for isolated local MSIX package verification. It builds the package, installs or replaces the local package, and launches WindowThumbWall; it is not a normal or unattended app-launch command.

```powershell
.\packaging\build-and-run-msix.ps1 -Configuration Release
```

Notes:
- `build-msix.ps1` now creates or reuses a local self-signed test certificate under `%LOCALAPPDATA%\WindowThumbWall\devcert`.
- If the same package version is already installed locally, `build-msix.ps1` bumps only the fourth version segment for the local MSIX build, so a repeated local install becomes `0.6.5.1`, `0.6.5.2`, and so on without changing the source-controlled release version.
- `install-msix.ps1` runs in the current terminal, imports the local test certificate into the current user's trust stores, installs the newest bundle, and launches WindowThumbWall.
- If the local machine does not trust the test signing certificate, `install-msix.ps1` falls back to unpackaged registration only when Windows Developer Mode or sideloading policy is enabled.
- `build-and-run-msix.ps1` runs `build-msix.ps1` first and only continues to `install-msix.ps1` when the build succeeds.
- A pure current-user install is not always enough for signed `.msixbundle` sideloading. When Windows still rejects the bundle with `0x800B0109`, trust the certificate in the local machine store once or enable Developer Mode so the fallback register path can be used.
- Notification listener features are expected to be tested from the installed MSIX, not from an unpackaged `dotnet run`.

## Local Generated Directories
Keep `.codex/` if you use Codex workspace-local settings for this repo. It is local tooling state, not an app build artifact.

The directories below are disposable local outputs and are safe to delete when you no longer need the generated contents:
- `artifacts/`: investigation logs, temporary archives, and ad-hoc local test outputs
- `dist/` and `dist-release-*/`: locally generated release metadata output directories
- `packaging/AppPackages/`: local MSIX build output consumed by `build-msix.ps1` and `install-msix.ps1`
- `packaging/BundleArtifacts/`: local packaging helper outputs
- `packaging/local-register/`: fallback registration staging created by `install-msix.ps1`

Recommended cleanup points:
- before branch cleanup
- before release prep if you want a fresh local packaging state
- after packaging investigations that produced large local artifacts

Example PowerShell cleanup:

```powershell
Remove-Item -Recurse -Force artifacts, dist, dist-release-*, packaging\AppPackages, packaging\BundleArtifacts, packaging\local-register
```

## Isolated Local MSIX Verification Checklist
Use the checklist below when changing local packaging, install scripts, app identity, attention notifications, or taskbar integration.

### Packaging And Versioning
1. Run `.\packaging\build-msix.ps1 -Configuration Release`.
2. Confirm the newest directory under `packaging\AppPackages` matches the expected version.
3. If the same `X.Y.Z.0` package is already installed locally, confirm the new local test output increments only the fourth segment, for example `0.6.5.1`.
4. Confirm the source manifests still remain on the checked-in release version after the build completes.

### Install And Launch
1. Run `.\packaging\build-and-run-msix.ps1 -Configuration Release`.
2. Confirm the script stays in the current terminal and does not open a separate helper shell.
3. Confirm the newest package installs or, if blocked, the script prints the correct next action for certificate trust or Developer Mode.
4. Confirm WindowThumbWall launches after installation and resolves the installed package identity correctly.

### Attention And Notification Behavior
0. Open the Settings window from the `Settings` button under `Fullscreen`, then confirm `Reflect OS notifications` is off by default on a fresh state file.
1. Trigger an `HSHELL_FLASH` path and confirm the matching monitored slot flashes red.
2. Trigger a Windows notification that resolves to one monitored window and confirm only that slot flashes red.
3. Trigger a Windows notification that leaves multiple monitored candidates and confirm those slots flash orange.
4. Confirm only monitored slots participate in notification matching.
5. Confirm a notification without usable source-app metadata does not render red or orange attention.
6. Confirm notifications that were already present before the listener was enabled do not get replayed into the wall until they change.
7. Confirm activating one of the candidate windows clears the related attention state.
8. Confirm an unchanged notification that was cleared by activating its candidate window does not light up again by itself.
9. Confirm an ambiguous notification does not render orange when the same source app already has any monitored window flashing red from the taskbar.
10. Confirm notification text is matched against title tokens by exact token equality, not substring matching.
11. Confirm `AppUserModelId` matching uses exact equality only.
12. Confirm app-display or identity hints reduce candidates only through process name or executable base name, not full path fragments.
13. Confirm the resolver picks the narrowest non-empty candidate set instead of the first token that matches anything.
14. Confirm a notification with source-app metadata does not jump to a different app's window only because a generic title token happened to match.
15. Turn `Reflect OS notifications` off in the Settings window during runtime and confirm notification-derived red/orange borders clear immediately.
16. Confirm an in-place update to the same toast shortly after the notification event is still reflected during the 5-second follow-up reconciliation window.

### Window Chrome And Shell Integration
1. Open the shortcut guide and confirm the version label is shown at the lower left.
2. Confirm the shortcut guide no longer shows the `Available controls in the app:` / `アプリで利用できる操作:` helper line.
3. Toggle fullscreen on and off and confirm the taskbar icon stays on the intended app icon instead of falling back to the generic document icon.

### Regression Gate
1. Run `dotnet build .\WindowThumbWall.csproj -c Release`.
2. Run `dotnet build .\WindowThumbWall.Tests\WindowThumbWall.Tests.csproj -c Release`.
3. Run `dotnet test .\WindowThumbWall.Tests\WindowThumbWall.Tests.csproj -c Release --no-build`.

## Build Packages

MSI packaging uses WiX 7 and accepts its OSMF EULA noninteractively with `-acceptEula wix7`. `WixToolset.WiXAdditionalTools` is not required. MSIX uses its separate packaging path.
Official distributions must continue to support ZIP, MSI, and MSIX.

### Build Everything
```powershell
.\packaging\build-all.ps1
```

### Build Individually
```powershell
.\packaging\build-zip.ps1
.\packaging\build-msi.ps1
.\packaging\build-msix.ps1
```

`build-msix.ps1` locates Visual Studio via `vswhere.exe`, verifies Desktop Bridge imports are available, and fails with an actionable error instead of falling back to `dotnet build`.

For signing expectations, see [code-signing-policy.md](code-signing-policy.md).

## Release Metadata
Release metadata is generated by [packaging/generate-release-metadata.ps1](../packaging/generate-release-metadata.ps1).

Generated outputs include:
- `release-notes.md` for the GitHub Release body
- `store-listing-ja.md` and `store-listing-en.md` for Microsoft Store listing text
- `store-whats-new-ja.md` and `store-whats-new-en.md` for the Store "What's new" field

The script accepts a version and optional output directory.

```powershell
.\packaging\generate-release-metadata.ps1 -Version v0.2.0 -OutputDir dist
```

If you want release-specific highlights, create `packaging/release-notes-<version>.md` before running a tagged release.

If you want different Japanese and English release text, you can instead create:
- `packaging/release-notes-ja-<version>.md`
- `packaging/release-notes-en-<version>.md`

## Related Documents
- [releasing.md](releasing.md)
- [invariants.md](invariants.md)
- [capture-architecture-clarification.md](capture-architecture-clarification.md)
- [notification-attention-design.md](notification-attention-design.md)
- [code-signing-policy.md](code-signing-policy.md)
- [Public Privacy Policy (EN)](https://tsuchim.github.io/WindowThumbWall/PRIVACY.html)
- [Public Privacy Policy (JA)](https://tsuchim.github.io/WindowThumbWall/PRIVACY.ja.html)
- [PRIVACY.md](../PRIVACY.md)
- [PRIVACY.ja.md](../PRIVACY.ja.md)
