<#
.SYNOPSIS
    One-stop installer for the HydrViewerUWP test-signed package.

.DESCRIPTION
    Installs, in order:
      1. the test ROOT certificate (a CA certificate) into the *Trusted Root
         Certification Authorities* store (CurrentUser, plus LocalMachine when
         elevated) and verifies it actually landed;
      2. the x64 framework dependencies (Microsoft.NET.CoreRuntime.1.1 and
         Microsoft.VCLibs.140.00) that are NOT bundled inside the .msix;
      3. the app package itself.

    Why this script instead of Add-AppDevPackage.ps1:
      Visual Studio's Add-AppDevPackage.ps1 trusts the signing certificate in
      *TrustedPeople* only. Appx deployment validates package signatures
      against the *Trusted Root* store, so a package installed that way fails
      with 0x800B0109 ("the root certificate is not trusted / the CA root
      certificate is not in the Trusted Root Certification Authorities store").
      This script imports into Root and verifies the import.

.USAGE
    powershell -ExecutionPolicy Bypass -File .\install.ps1
    (Run from the dist\ folder, or from anywhere -- paths resolve to the
    script's own directory. No administrator required.)
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

$distRoot = $PSScriptRoot
$cerPath  = Join-Path $distRoot 'HydrViewerUWP-test-cert.cer'
$msixPath = Join-Path $distRoot 'HydrViewerUWP_1.0.0.0_x64.msix'
$depDir   = Join-Path $distRoot 'Dependencies\x64'

function Write-Step([string]$m) { Write-Host "" ; Write-Host "=== $m ===" -ForegroundColor Cyan }
function Write-Ok([string]$m)   { Write-Host "  OK  : $m" -ForegroundColor Green }
function Write-Wrn([string]$m)  { Write-Host "  WARN: $m" -ForegroundColor Yellow }

# --- sanity checks ----------------------------------------------------------
foreach ($f in @($cerPath, $msixPath)) {
    if (-not (Test-Path $f)) {
        throw "Missing required file: $f -- run this script from the dist\ folder of the repository (or keep install.ps1 next to the .msix and .cer)."
    }
}

$os = Get-CimInstance -ClassName Win32_OperatingSystem -ErrorAction SilentlyContinue
if ($os) {
    if ($os.OSArchitecture -notmatch '64-bit') {
        throw "This package is x64-only but your OS reports '$($os.OSArchitecture)'. The package will not apply."
    }
    # BuildNumber is a plain numeric string like '17763' or '22631' -- compare
    # as an integer, NOT as a [version] (whose major would be 17763, not 10).
    if ($os.BuildNumber -and [int]$os.BuildNumber -lt 17763) {
        Write-Wrn "Windows build $($os.BuildNumber) is older than 17763 (1809); the manifest may not apply."
    }
}

# --- 1. certificate ---------------------------------------------------------
Write-Step "Step 1 of 3: trust the test ROOT certificate (Trusted Root store)"

$cert = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($cerPath)
Write-Host ("  Subject   : " + $cert.Subject)
Write-Host ("  Issuer    : " + $cert.Issuer)
Write-Host ("  Thumbprint: " + $cert.Thumbprint)
Write-Host ("  Valid from: " + $cert.NotBefore.ToString('u') + "  until " + $cert.NotAfter.ToString('u'))

function Add-CertToStore {
    param(
        [string]$StoreName,
        [System.Security.Cryptography.X509Certificates.StoreLocation]$Location
    )
    $store = New-Object System.Security.Cryptography.X509Certificates.X509Store($StoreName, $Location)
    try {
        $store.Open([System.Security.Cryptography.X509Certificates.OpenFlags]::ReadWrite)
        $existing = @($store.Certificates | Where-Object { $_.Thumbprint -eq $cert.Thumbprint })
        if ($existing.Count -gt 0) {
            Write-Ok ("already present in " + $Location + "\" + $StoreName)
        } else {
            $store.Add($cert)
            Write-Ok ("added to " + $Location + "\" + $StoreName)
        }
    } finally {
        $store.Close()
    }
}

try {
    Add-CertToStore -StoreName 'Root' -Location ([System.Security.Cryptography.X509Certificates.StoreLocation]::CurrentUser)
} catch {
    throw ("Could not import the certificate into CurrentUser\Root: " + $_.Exception.Message +
           "`nIf this machine is managed by an organization, group policy may block root-store writes -- ask the administrator, or install on an unmanaged machine.")
}

$identity  = [System.Security.Principal.WindowsIdentity]::GetCurrent()
$principal = New-Object System.Security.Principal.WindowsPrincipal($identity)
if ($principal.IsInRole([System.Security.Principal.WindowsBuiltInRole]::Administrator)) {
    try {
        Add-CertToStore -StoreName 'Root' -Location ([System.Security.Cryptography.X509Certificates.StoreLocation]::LocalMachine)
    } catch {
        Write-Wrn ("LocalMachine\Root import failed (continuing with CurrentUser only): " + $_.Exception.Message)
    }
} else {
    Write-Wrn "Not elevated -- importing into CurrentUser\Root only (sufficient for Add-AppxPackage as this user)."
}

# Verify the certificate really landed in the store the deployer checks.
$verifyStore = New-Object System.Security.Cryptography.X509Certificates.X509Store('Root', ([System.Security.Cryptography.X509Certificates.StoreLocation]::CurrentUser))
$verifyStore.Open([System.Security.Cryptography.X509Certificates.OpenFlags]::ReadOnly)
$found = @($verifyStore.Certificates | Where-Object { $_.Thumbprint -eq $cert.Thumbprint })
$verifyStore.Close()
if ($found.Count -lt 1) {
    throw "The certificate did NOT land in CurrentUser\Root -- Windows policy may be blocking it. See INSTALL.md, section '0x800B0109'."
}
Write-Ok "certificate verified present in CurrentUser\Root"

# --- 2. framework dependencies ----------------------------------------------
Write-Step "Step 2 of 3: install x64 framework dependencies"

if (-not (Test-Path $depDir)) {
    throw "Missing dependency folder: $depDir -- the app will crash on launch without these."
}

foreach ($dep in (Get-ChildItem $depDir -Filter *.appx)) {
    Write-Host ("  Installing " + $dep.Name + " ...")
    try {
        Add-AppxPackage -Path $dep.FullName -ErrorAction Stop
        Write-Ok "installed"
    } catch {
        # Re-adding an already-registered framework package can report an error;
        # if it is registered anyway, treat that as success.
        $first = ($_.Exception.Message -split "`n")[0]
        Write-Wrn ("Add-AppxPackage reported: " + $first)
    }
}

foreach ($pkgName in @('Microsoft.NET.CoreRuntime.1.1', 'Microsoft.VCLibs.140.00')) {
    $reg = Get-AppxPackage -Name $pkgName -ErrorAction SilentlyContinue
    if ($reg) {
        Write-Ok ("framework package registered: " + $reg.PackageFullName)
    } else {
        Write-Wrn ("framework package NOT registered: " + $pkgName + " -- the app may fail to launch (crash on open).")
    }
}

# --- 3. the app -------------------------------------------------------------
Write-Step "Step 3 of 3: install HydrViewerUWP"

# Remove any previous registration FIRST. A stale install (an older build, or one
# from a registration-manifest attempt) can make Add-AppxPackage fail -- or worse,
# leave the Start menu launching the OLD app, which crashes with no crash.log
# because the old build has no logging.
$existing = Get-AppxPackage -Name 'RJMultiDev.HydrViewerUWP' -ErrorAction SilentlyContinue
if ($existing) {
    Write-Host ("  removing previous registration: " + $existing.PackageFullName)
    try {
        Remove-AppxPackage -Package $existing.PackageFullName -ErrorAction Stop
        Write-Ok "previous registration removed"
    } catch {
        Write-Wrn ("Remove-AppxPackage failed (continuing): " + ($_.Exception.Message -split "`n")[0])
    }
}

try {
    Add-AppxPackage -Path $msixPath -ErrorAction Stop
    Write-Ok "package installed"
} catch {
    $msg = $_.Exception.Message
    Write-Host ("  Add-AppxPackage FAILED:`n" + $msg) -ForegroundColor Red
    if ($msg -match '0x800B0109|0x800B0100|untrusted|not trusted') {
        Write-Host "  -> The signing certificate is not trusted in the ROOT store." -ForegroundColor Yellow
        Write-Host "     Re-run this script; or check manually:" -ForegroundColor Yellow
        Write-Host "       Get-ChildItem Cert:\CurrentUser\Root | Where-Object { `$_.Subject -eq 'CN=RJMultiDev Test Root' }" -ForegroundColor Yellow
        Write-Host "     (TrustedPeople is NOT enough -- that is what Add-AppDevPackage.ps1 does.)" -ForegroundColor Yellow
    }
    if ($msg -match '0x80073CF4|dependency|framework|0x80073CF') {
        Write-Host "  -> A framework dependency is missing or the OS architecture does not match (this build is x64 only)." -ForegroundColor Yellow
    }
    throw
}

$pkg = Get-AppxPackage -Name 'RJMultiDev.HydrViewerUWP' -ErrorAction SilentlyContinue
if ($pkg) {
    Write-Ok ("registered: " + $pkg.PackageFullName)
    Write-Host ("  Architecture: " + $pkg.Architecture + "   SignatureKind: " + $pkg.SignatureKind)
} else {
    throw "Add-AppxPackage reported success but the package is not registered -- check Event Viewer (Windows Logs -> Application) for AppXDeployment errors."
}

# --- done -------------------------------------------------------------------
Write-Step "Done"
Write-Host "  Launch 'Hydr Viewer' from the Start menu."
Write-Host "  If it still crashes on open, the diagnostic log is at:"
Write-Host "    %LOCALAPPDATA%\Packages\RJMultiDev.HydrViewerUWP_*\LocalState\HydrViewerUWP\crash.log"
Write-Host "  To remove: Settings -> Apps -> Hydr Viewer -> Uninstall, or"
Write-Host "    Remove-AppxPackage RJMultiDev.HydrViewerUWP"