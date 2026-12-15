# Windows packaging

Build the self-contained win-x64 app with the [project guide](../README.md#build-and-check-the-source). Run these commands from the repository root in PowerShell 7 on x64 Windows. Use a machine where MakeCab and the Windows Installer service are available. These scripts stage local files. They do not install the app or publish a release.

## Test a fresh build

```powershell
$app = '.\.build\publish\NurFurDich.exe'
.\tests\Test-WindowsInstaller.ps1 -Executable $app -RunAppChecks
```

With no package paths, the test rejects an incorrect executable hash, builds a temporary MSI and portable ZIP, then checks both. It verifies the executable version against the project. The test prints the paths to its temporary [administrative image](https://learn.microsoft.com/en-us/windows/win32/msi/administrative-installation) and any app test reports. An inaccessible Windows Installer service can cause error 1601. Run the test on a Windows host that has the service available.

## Prepare the download files

1. Review the source changes and choose a new numeric product version before publishing. Keep the component and upgrade identifiers stable. Windows Installer uses the first three numeric version fields. An [upgrade](https://learn.microsoft.com/en-us/windows/win32/msi/upgrade-table) removes strictly older products. Setup blocks installation if the same version or a newer version is already installed under a different product code. An old portable copy has no MSI registration.
2. Review the executable, licence, privacy guide and the six dependency notices. Both formats take the same nine files from an explicit list. Keep reports, private material, editor data and credentials out of the package. Before distribution, check the [Windows component index](../release/licenses/windows-components.txt) and the [Windows SDK distribution requirements](https://learn.microsoft.com/en-us/legal/windows-sdk/license) for the exact binaries and intended audience. The package test checks file contents only.
3. For signed distribution, sign and timestamp the executable before computing its hash. Use the publisher's signing workflow or [Microsoft SignTool](https://learn.microsoft.com/en-us/windows/win32/seccrypto/signtool). Keep private keys outside scripts and source control.
4. Build into a fresh local folder. Use `-RequireSignedExecutable` to require a valid signature at build time. Omit `-IncludeZip` when only the installer is needed.

```powershell
$app = '.\.build\publish\NurFurDich.exe'
$hash = (Get-FileHash -LiteralPath $app -Algorithm SHA256).Hash
$package = .\tools\New-WindowsInstaller.ps1 -Executable $app -OutputDirectory .\.build\package -ExpectedSha256 $hash -IncludeZip
$package | Format-List Path, Hash, ZipPath, ZipHash
```

5. For a signed release, sign and timestamp the MSI separately. Verify the intended publisher of both the executable and MSI. Record the **final** distribution hashes after signing. A change to the executable requires rebuilding both packages.

## Verify the exact candidates

Use only packages you built and reviewed locally. Passing `-MsiPath`, `-ZipPath` or both checks the specified files without rebuilding them. The following commands use the paths from the previous step. When testing an existing candidate, use the recorded hashes from its build or signing step.

```powershell
$check = @{
    Executable = $app
    MsiPath = $package.Path
    ZipPath = $package.ZipPath
    ExpectedMsiSha256 = (Get-FileHash -LiteralPath $package.Path -Algorithm SHA256).Hash
    ExpectedZipSha256 = $package.ZipHash
    RunAppChecks = $true
}
.\tests\Test-WindowsInstaller.ps1 @check
```

- For signed candidates, add `-RequireSigned` to the verification command. The local unsigned workflow reports signature status. For a deliberate older-version comparison, `-ExpectedVersion` selects a specific numeric version instead of the checkout's version.
- The ZIP test reads each entry as a stream, checks the exact path, size and SHA-256, and rejects missing, duplicate or additional entries.
- The MSI test checks the database, embedded streams, [per-user installation context](https://learn.microsoft.com/en-us/windows/win32/msi/installation-context), shortcut, upgrade rules and actual installed payload hashes via administrative extraction. The [registry search](https://learn.microsoft.com/en-us/windows/win32/msi/reglocator-table) reads the Windows build. An in-memory [Installer session](https://learn.microsoft.com/en-us/windows/win32/msi/session-evaluatecondition) exercises the [Windows 10 version 2004 threshold](https://learn.microsoft.com/en-us/windows/release-health/release-information) at builds 19040 and 19041, as well as incomplete OS information, platform, per-user, upgrade and maintenance scenarios.
- `-RunAppChecks` runs the standard, PDF and reduced-motion suites on synthetic data with the extracted executable. For ZIP-only verification, it runs the reviewed executable after verifying the ZIP contains identical bytes.

## Check before distribution

- Use a clean Windows standard user profile for an interactive test. Check cancellation, setup, startup via the Start menu and the installation under `%LOCALAPPDATA%\Programs\NurFurDich`. Create a course and restore a synthetic workspace ZIP. Verify a separately extracted portable copy.
- Close the app before updating. Test a higher-version MSI with existing chats, notes, memory and a running mock exam. Try a downgrade and verify it is blocked. Uninstall the app and confirm that the library remains. Check the [data guide](../PRIVACY.md) for copies users manage separately.
- Test keyboard navigation, screen-reader announcements, high contrast, reduced motion, display scaling and a change of monitor. Check both languages with long course names and a small window.
- Exercise both supported tutor connections with authorised test accounts, a defined usage budget and disposable course content. Check that disabled sharing excludes course text and evidence stays within the intended workspace. Offline model doubles do not verify service availability or account limits.
- Review the staged changes, package contents and published checksums before any distribution.
