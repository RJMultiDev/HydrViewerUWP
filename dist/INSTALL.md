# Installing Hydr Viewer (test-signed build)

The package in this folder is signed with a **throwaway self-signed test
certificate** (the CI runner has no real publisher identity), and the app needs
two x64 framework packages that are not bundled inside the `.msix`. Follow the
steps below and both the `0x800B0100` install error and the crash-on-launch are
resolved.

> **TEST identity only.** Windows will warn that the publisher is unknown --
> that is expected. Do not use this signature for any real distribution.
> The test certificate's Subject is `CN=RJMultiDev`, matching the package's
> `Identity Publisher` (signtool requires the two to match for Appx signing),
> so after trusting the `.cer` Windows will show the publisher as "RJMultiDev".

## Contents

| File | Purpose |
| --- | --- |
| `HydrViewerUWP_1.0.0.0_x64.msix` | The signed app package (x64, contains `AppxSignature.p7x`) |
| `HydrViewerUWP-test-cert.cer` | Public certificate used to sign the package |
| `Dependencies\x64\Microsoft.NET.CoreRuntime.1.1.appx` | .NET runtime framework package for UWP apps |
| `Dependencies\x64\Microsoft.VCLibs.x64.14.00.appx` | VC++ runtime framework package (x64) |
| `Add-AppDevPackage.ps1` (+ `Add-AppDevPackage.resources\`) | Optional one-stop installer script |

## Install (PowerShell, no admin required)

Run these from this folder.

1. **Trust the test certificate** (imports it into your *Trusted Root
   Certification Authorities* store for the current user):

   ```powershell
   certutil -user -addstore Root HydrViewerUWP-test-cert.cer
   ```

2. **Install the x64 framework dependencies:**

   ```powershell
   Get-ChildItem .\Dependencies\x64\*.appx | ForEach-Object { Add-AppxPackage $_.FullName }
   ```

3. **Install the app:**

   ```powershell
   Add-AppxPackage .\HydrViewerUWP_1.0.0.0_x64.msix
   ```

4. Launch **Hydr Viewer** from the Start menu.

### Alternative: the one-stop script

`Add-AppDevPackage.ps1` (right-click -> *Run with PowerShell*, or
`powershell -ExecutionPolicy Bypass -File .\Add-AppDevPackage.ps1`) installs
the certificate, the dependencies, and the app in one go. It may prompt to
acquire a developer license; step 1 above is the deterministic alternative.

## Requirements

- Windows 10 version 1809 (build 17763) or later, **x64**
  (the manifest declares `Windows.Universal` min `10.0.17763.0`).

## If the install fails

| Error | Fix |
| --- | --- |
| `0x800B0100` (not signed with a trusted certificate) | Redo step 1 with the exact `HydrViewerUWP-test-cert.cer` shipped here. |
| Dependency / `0x80073CF4`-style errors | Step 2 was skipped, or your OS architecture does not match (this build is x64). |
| Package does not apply | Your Windows build is older than 17763, or you are on ARM/x86. |

## If the app still crashes on open

The app writes a diagnostic log of startup milestones and any unhandled
exception to:

```
%LOCALAPPDATA%\Packages\RJMultiDev.HydrViewerUWP_*\LocalState\HydrViewerUWP\crash.log
```

Attach that file (plus any entry from Event Viewer -> Windows Logs ->
Application) when reporting the problem -- it pinpoints the failing component.
Note: if the app never launches at all (no window, nothing in the log), the
cause is almost always the missing framework packages from step 2.

## Removing

Settings -> Apps -> Hydr Viewer -> Uninstall, or:

```powershell
Remove-AppxPackage RJMultiDev.HydrViewerUWP
```