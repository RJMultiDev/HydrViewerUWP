# Installing Hydr Viewer (test-signed build)

The package in this folder is signed with a **throwaway self-signed test
certificate** (the CI runner has no real publisher identity), and the app needs
two x64 framework packages that are not bundled inside the `.msix`. Follow the
steps below and the install errors (`0x800B0100`, `0x800B0109`) and the
crash-on-launch are all resolved.

> **TEST identity only.** Windows will warn that the publisher is unknown --
> that is expected. Do not use this signature for any real distribution.
> The `.cer` is a test **root CA** (`CN=RJMultiDev Test Root`, Basic
> Constraints `CA=TRUE`, valid until **Dec 23 2036**). The package itself is
> signed by a leaf code-signing certificate (`CN=RJMultiDev`) issued by that
> root; the leaf's Subject matches the package's `Identity Publisher` (which
> signtool requires for Appx signing), so after trusting the root Windows
> shows the publisher as "RJMultiDev".

## Contents

| File | Purpose |
| --- | --- |
| `install.ps1` | **Recommended**: one-command installer (cert -> deps -> app, with verification) |
| `HydrViewerUWP_1.0.0.0_x64.msix` | The signed app package (x64, contains `AppxSignature.p7x`) |
| `HydrViewerUWP-test-cert.cer` | Test **root CA** certificate (public part) -- trust THIS one |
| `Dependencies\x64\Microsoft.NET.CoreRuntime.1.1.appx` | .NET runtime framework package for UWP apps |
| `Dependencies\x64\Microsoft.VCLibs.x64.14.00.appx` | VC++ runtime framework package (x64) |
| `Add-AppDevPackage.ps1` (+ `Add-AppDevPackage.resources\`) | Visual Studio's installer -- **see the warning below** |

## Install (recommended: one command)

From this folder, in Windows PowerShell (no admin required):

```powershell
powershell -ExecutionPolicy Bypass -File .\install.ps1
```

It imports the certificate into the **Trusted Root Certification
Authorities** store, *verifies the import actually landed*, installs the x64
framework dependencies, then installs the app -- and maps any failure to the
fix.

## Install (manual, three commands)

Run these from this folder, **in the same PowerShell window, as the user who
will run the app**.

1. **Trust the test certificate** -- it must go into the *Trusted Root
   Certification Authorities* (**Root**) store:

   ```powershell
   certutil -user -addstore Root HydrViewerUWP-test-cert.cer
   ```

   Verify it landed (must print a certificate, not nothing):

   ```powershell
   Get-ChildItem Cert:\CurrentUser\Root | Where-Object { $_.Subject -eq 'CN=RJMultiDev Test Root' }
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

## Why you may see `0x800B0109` ("root certificate is not trusted")

Appx deployment validates the package signature against the **Trusted Root
Certification Authorities** store. Two common mistakes make Windows report
`0x800B0109` even though "the certificate was installed":

- **Using `Add-AppDevPackage.ps1`.** Visual Studio's script trusts the
  certificate in **TrustedPeople** only (`certutil -addstore TrustedPeople`).
  That is *not* sufficient for Appx signature validation -- use `install.ps1`
  or step 1 above (Root store) instead.
- **Double-clicking the `.cer`.** The import wizard defaults to the *Personal*
  store. The certificate must be in **Root** (use the `certutil` command or
  `install.ps1`).

Also make sure:

- Step 1 and step 3 run **as the same user** (an elevated window under a
  different admin account imports into *that* account's store).
- The machine is not blocking root-store writes via group policy (managed /
  domain-joined machines sometimes do; `install.ps1` reports this explicitly).

## Requirements

- Windows 10 version 1809 (build 17763) or later, **x64**
  (the manifest declares `Windows.Universal` min `10.0.17763.0`).

## If the install fails

| Error | Fix |
| --- | --- |
| `0x800B0100` / `0x800B0109` (not signed with a trusted certificate / root not trusted) | The test **root** is not in the **Root** store for your user. Run `install.ps1`, or redo step 1 and the verification command above. TrustedPeople does not count. |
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

Optionally remove the trusted test certificate afterwards:

```powershell
Get-ChildItem Cert:\CurrentUser\Root |
  Where-Object { $_.Subject -eq 'CN=RJMultiDev Test Root' } |
  ForEach-Object { Remove-Item $_.PSPath }
```