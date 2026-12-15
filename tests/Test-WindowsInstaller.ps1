#Requires -Version 5.1
# Verify local distribution candidates without installing the app on the test machine.
[CmdletBinding()]
param(
    [string] $Executable = (Join-Path $PSScriptRoot '..\release\NurFurDich.exe'),
    [string] $MsiPath,
    [string] $ZipPath,
    [ValidatePattern('^[0-9a-fA-F]{64}$')][string] $ExpectedMsiSha256,
    [ValidatePattern('^[0-9a-fA-F]{64}$')][string] $ExpectedZipSha256,
    [string] $ExpectedVersion,
    [switch] $RequireSigned,
    [switch] $RunAppChecks
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = Split-Path -Parent $PSScriptRoot
$work = Join-Path ([IO.Path]::GetTempPath()) ('NurFurDich-MSI-' + [guid]::NewGuid().ToString('N'))
$exe = (Get-Item -LiteralPath $Executable).FullName
$name = "Nur F$([char]252)r Dich"
$info = [Diagnostics.FileVersionInfo]::GetVersionInfo($exe)
$version = '{0}.{1}.{2}' -f $info.FileMajorPart, $info.FileMinorPart, $info.FileBuildPart
if (!$ExpectedVersion) {
    $project = [xml](Get-Content -LiteralPath (Join-Path $root 'app\NurFurDich.csproj') -Raw)
    $ExpectedVersion = $project.SelectSingleNode('/Project/PropertyGroup/Version').InnerText.Split('-')[0]
}
if ($info.ProductName -cne $name -or $version -ne $ExpectedVersion) {
    throw "Expected $name $ExpectedVersion, found $($info.ProductName) $version."
}
if (($ExpectedMsiSha256 -and !$MsiPath) -or ($ExpectedZipSha256 -and !$ZipPath)) {
    throw 'Provide the final file for each expected distribution hash.'
}

function Assert-DistributionSignature([string] $Path) {
    $signature = Get-AuthenticodeSignature -LiteralPath $Path
    if ($signature.Status -ne 'Valid' -and ($RequireSigned -or $signature.Status -ne 'NotSigned')) {
        throw "Signature verification failed for $Path ($($signature.Status))."
    }
    Write-Output "$(Split-Path $Path -Leaf) signature $($signature.Status)"
}
Assert-DistributionSignature $exe

# Maintain an independent allowlist. A new payload file requires a deliberate change here.
$files = @('NurFurDich.exe', 'LICENSE', 'PRIVACY.md', 'licenses/Cantarell.txt', 'licenses/PdfPig.txt',
    'licenses/dotnet.txt', 'licenses/dotnet-third-party.txt', 'licenses/windows-desktop.txt', 'licenses/windows-components.txt')
$hashes = @{}
$lengths = @{}
foreach ($file in $files) {
    $original = if ($file -eq 'NurFurDich.exe') { $exe }
        elseif ($file -in 'LICENSE', 'PRIVACY.md') { Join-Path $root $file }
        else { Join-Path (Join-Path $root 'release') $file }
    $hashes[$file] = (Get-FileHash -LiteralPath $original).Hash
    $lengths[$file] = (Get-Item -LiteralPath $original).Length
    if (!$lengths[$file]) { throw "Empty file $file." }
}

if (!$MsiPath -and !$ZipPath) {
    $builder = Join-Path $root 'tools\New-WindowsInstaller.ps1'
    $blocked = $false
    try { & $builder -OutputDirectory $work -Executable $exe -ExpectedSha256 ('0' * 64) }
    catch {
        if ($_.Exception.Message -ne 'The expected executable hash did not match.') { throw }
        $blocked = $true
    }
    if (!$blocked -or (Test-Path -LiteralPath $work)) { throw 'The builder did not reject the wrong executable.' }

    $package = & $builder -OutputDirectory $work -Executable $exe -ExpectedSha256 $hashes['NurFurDich.exe'] -IncludeZip
    $MsiPath = $package.Path
    $ExpectedMsiSha256 = $package.Hash
    $ZipPath = $package.ZipPath
    $ExpectedZipSha256 = $package.ZipHash
    if (@(Get-ChildItem -LiteralPath $work -Force).Count -ne 2) { throw 'Unexpected build output.' }
    Write-Output 'PASS: Wrong executable hash rejected. Fresh MSI and ZIP built.'
}

# Verify every entry as a stream. Do not extract user-supplied archive paths.
if ($ZipPath) {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = (Get-Item -LiteralPath $ZipPath).FullName
    $zipHash = (Get-FileHash -LiteralPath $zip).Hash
    if ($ExpectedZipSha256 -and $ExpectedZipSha256 -ne $zipHash) { throw 'The expected ZIP hash did not match.' }
    $archive = [IO.Compression.ZipFile]::OpenRead($zip)
    try {
        $seen = @{}
        foreach ($entry in $archive.Entries) {
            $file = $entry.FullName
            if ($file -cnotin $files -or $seen.ContainsKey($file) -or $entry.Length -ne $lengths[$file]) {
                throw "Unexpected, duplicate or resized ZIP entry $file."
            }
            $seen[$file] = $true
            $stream = $entry.Open()
            try { $actual = (Get-FileHash -InputStream $stream -Algorithm SHA256).Hash }
            finally { $stream.Dispose() }
            if ($actual -ne $hashes[$file]) { throw "ZIP content differs for $file." }
        }
        if ($seen.Count -ne $files.Count) { throw 'Missing ZIP files.' }
    }
    finally { $archive.Dispose() }
    if ((Get-FileHash -LiteralPath $zip).Hash -ne $zipHash) { throw 'ZIP changed during verification.' }
    Write-Output "PASS: All $($files.Count) ZIP payload hashes. SHA-256 $zipHash"
}
if (!$MsiPath) {
    if ($RunAppChecks) { & (Join-Path $PSScriptRoot 'Test-NurFurDich.ps1') -Executable $exe }
    return
}
$msi = (Get-Item -LiteralPath $MsiPath).FullName
$msiHash = (Get-FileHash -LiteralPath $msi).Hash
if ($ExpectedMsiSha256 -and $ExpectedMsiSha256 -ne $msiHash) { throw 'The expected MSI hash did not match.' }
Assert-DistributionSignature $msi
Write-Output "MSI test directory $work"

# Use the Windows Installer engine for the same condition evaluation as interactive and quiet setup.
function Close-MsiObject($Object) {
    if ($null -ne $Object) { [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($Object) }
}
function Get-MsiRows([string] $Table) {
    $view = $null
    try {
        $field = if ($Table -in '_Tables', '_Streams', '_Storages') { '`Name`' } else { '*' }
        $sql = 'SELECT ' + $field + ' FROM `' + $Table + '`'
        $view = $database.GetType().InvokeMember('OpenView', 'InvokeMethod', $null, $database, @($sql))
        [void]$view.GetType().InvokeMember('Execute', 'InvokeMethod', $null, $view, @())
        while ($row = $view.GetType().InvokeMember('Fetch', 'InvokeMethod', $null, $view, @())) {
            try {
                $count = $row.GetType().InvokeMember('FieldCount', 'GetProperty', $null, $row, @())
                $columns = for ($i = 1; $i -le $count; $i++) {
                    [string]$row.GetType().InvokeMember('StringData', 'GetProperty', $null, $row, @($i))
                }
                $columns -join '|'
            }
            finally { Close-MsiObject $row }
        }
        [void]$view.GetType().InvokeMember('Close', 'InvokeMethod', $null, $view, @())
    }
    finally { Close-MsiObject $view }
}
function Assert-MsiRows([string] $Table, [string[]] $Expected) {
    $actual = @(Get-MsiRows $Table)
    if (($actual.Count -ne $Expected.Count) -or (Compare-Object -ReferenceObject $Expected -DifferenceObject $actual -CaseSensitive)) {
        throw "Unexpected $Table rows in the final MSI."
    }
}
function Get-StudyPackageProperty([string] $Key) {
    $session.GetType().InvokeMember('Property', 'GetProperty', $null, $session, @($Key))
}
function Set-StudyPackageProperty([string] $Key, [string] $Value) {
    [void]$session.GetType().InvokeMember('Property', 'SetProperty', $null, $session, @($Key, $Value))
}
function Assert-Launch([bool] $Allowed, [string] $Scenario) {
    $result = $session.GetType().InvokeMember('EvaluateCondition', 'InvokeMethod', $null, $session, @($condition))
    if ($result -ne [int]$Allowed) { throw "Incorrect launch condition for $Scenario (result $result)." }
}

$installer = New-Object -ComObject WindowsInstaller.Installer
$database = $summary = $session = $null
try {
    # Inspect the final database read-only, including when the package was signed after its build.
    $database = $installer.GetType().InvokeMember('OpenDatabase', 'InvokeMethod', $null, $installer, @($msi, 0))
    $summary = $database.GetType().InvokeMember('SummaryInformation', 'GetProperty', $null, $database, @(0))
    if ($summary.GetType().InvokeMember('Property', 'GetProperty', $null, $summary, @(7)) -ne 'x64;1033' -or
        $summary.GetType().InvokeMember('Property', 'GetProperty', $null, $summary, @(15)) -ne 10) {
        throw 'Unexpected platform, privilege or compression flags.'
    }
    # Guard the contents of the package itself as well as the extracted files.
    Assert-MsiRows '_Tables' @(
        'Property', 'Directory', 'Component', 'Registry', 'Feature', 'FeatureComponents', 'File',
        'Media', 'Shortcut', 'Signature', 'RegLocator', 'AppSearch', 'Upgrade', 'LaunchCondition',
        'TextStyle', 'Dialog', 'Control', 'ControlEvent', 'InstallUISequence', 'InstallExecuteSequence', 'AdminExecuteSequence'
    )
    $streams = @('Payload.cab', "$([char]5)SummaryInformation", "$([char]5)DigitalSignature", "$([char]5)MsiDigitalSignatureEx")
    if ((Get-MsiRows '_Storages') -or (Get-MsiRows '_Streams' | Where-Object { $_ -cnotin $streams })) {
        throw 'Unexpected embedded storage or stream in the final MSI.'
    }
    $fileRows = @(Get-MsiRows 'File')
    $application = "Application|Program|NFD.EXE|NurFurDich.exe|$($lengths['NurFurDich.exe'])|$version.$($info.FilePrivatePart)||512|1"
    if ($fileRows.Count -ne $files.Count -or $application -cnotin $fileRows) {
        throw 'Unexpected package file count or application metadata.'
    }
    $upgrade = '{1101ACC3-7D7F-4191-B8C8-650E0A791F6C}'
    Assert-MsiRows 'Upgrade' @(
        "$upgrade|0.0.0|$version||256||NFD_OLDER", "$upgrade|$version|||258||NFD_CURRENT"
    )
    Assert-MsiRows 'RegLocator' @('OsBuild|2|SOFTWARE\Microsoft\Windows NT\CurrentVersion|CurrentBuildNumber|18')
    Assert-MsiRows 'AppSearch' @('NFD_OS_BUILD|OsBuild')
    Assert-MsiRows 'Component' @(
        'Program|{DE6CB594-CD17-4284-8842-C34F5A23663B}|AppDir|260||UserInstall',
        'Notices|{2687C05D-DAE4-4AE8-80BB-23441F481E2F}|LicenseDir|260||UserNotices'
    )
    Assert-MsiRows 'Registry' @(
        'UserInstall|1|Software\NurFurDich\Installer|Version|[ProductVersion]|Program',
        'UserNotices|1|Software\NurFurDich\Installer|Licenses|[ProductVersion]|Notices'
    )
    Assert-MsiRows 'Shortcut' @("StudyLink|ProgramMenuFolder|NFD|$name|Program|[#Application]||$name||||1|AppDir")
    Assert-MsiRows 'Directory' @(
        'TARGETDIR||SourceDir', 'LocalAppDataFolder|TARGETDIR|.', 'ProgramMenuFolder|TARGETDIR|.',
        'UserPrograms|LocalAppDataFolder|Programs', 'AppDir|UserPrograms|NFD|NurFurDich', 'LicenseDir|AppDir|licenses'
    )
    Assert-MsiRows 'Media' @("1|$($files.Count)||#Payload.cab||")
    Assert-MsiRows 'AdminExecuteSequence' @(
        'CostInitialize||800', 'FileCost||900', 'CostFinalize||1000', 'InstallValidate||1400',
        'InstallInitialize||1500', 'InstallAdminPackage||3900', 'InstallFiles||4000', 'InstallFinalize||6600'
    )
    foreach ($table in 'InstallUISequence', 'InstallExecuteSequence') {
        $actions = @(Get-MsiRows $table)
        $required = @('FindRelatedProducts||25', 'AppSearch||50', 'LaunchConditions||100')
        if ($table -eq 'InstallExecuteSequence') {
            $required += 'InstallInitialize||1500', 'RemoveExistingProducts|NFD_OLDER|1510', 'ProcessComponents||1600'
        }
        foreach ($action in $required) {
            if ($action -cnotin $actions) { throw "Missing or misordered $action in $table." }
        }
    }
    $rules = @(Get-MsiRows 'LaunchCondition' | ForEach-Object { '(' + $_.Split('|')[0] + ')' })
    $condition = $rules -join ' AND '
    $session = $installer.GetType().InvokeMember('OpenPackage', 'InvokeMethod', $null, $installer, @($msi, 1))
    foreach ($step in 'AppSearch', 'CostInitialize', 'FileCost', 'CostFinalize') {
        $result = $session.GetType().InvokeMember('DoAction', 'InvokeMethod', $null, $session, @($step))
        if ($result -ne 1) { throw "Installer could not calculate $step." }
    }
    $perUser = Join-Path (Get-StudyPackageProperty 'LocalAppDataFolder') 'Programs\NurFurDich'
    if ((Get-StudyPackageProperty 'ALLUSERS') -or (Get-StudyPackageProperty 'AppDir').TrimEnd('\') -ne $perUser -or
        (Get-StudyPackageProperty 'ProductName') -cne $name -or (Get-StudyPackageProperty 'ProductVersion') -ne $version -or
        (Get-StudyPackageProperty 'UpgradeCode') -ne $upgrade -or
        (Get-StudyPackageProperty 'SecureCustomProperties') -cne 'NFD_OLDER;NFD_CURRENT;NFD_OS_BUILD') {
        throw 'Unexpected product identity, installation context or upgrade properties.'
    }
    $hostBuild = Get-ItemPropertyValue -LiteralPath 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion' -Name CurrentBuildNumber
    if ((Get-StudyPackageProperty 'NFD_OS_BUILD') -ne $hostBuild) { throw 'The installer did not read the Windows build.' }

    # Change only the in-memory session. No products, registry values or files are installed.
    foreach ($build in '', 'unknown', '18363', '19040', '19041', '22000') {
        Set-StudyPackageProperty 'NFD_OS_BUILD' $build
        Assert-Launch ($build -in '19041', '22000') "OS build '$build'"
    }
    $platform = Get-StudyPackageProperty 'VersionNT64'
    Set-StudyPackageProperty 'VersionNT64' ''
    Assert-Launch $false '32-bit platform'
    Set-StudyPackageProperty 'VersionNT64' $platform
    Set-StudyPackageProperty 'ALLUSERS' '1'
    Assert-Launch $false 'machine-wide install'
    Set-StudyPackageProperty 'ALLUSERS' ''
    Set-StudyPackageProperty 'NFD_OLDER' '1'
    Assert-Launch $true 'older installed product'
    Set-StudyPackageProperty 'NFD_CURRENT' '1'
    Assert-Launch $false 'current or newer installed product'
    Set-StudyPackageProperty 'Installed' '1'
    Set-StudyPackageProperty 'NFD_OS_BUILD' ''
    Assert-Launch $true 'maintenance or uninstall'
}
finally {
    foreach ($object in @($session, $summary, $database, $installer)) { Close-MsiObject $object }
}

# /a makes an administrative image. Never install or uninstall on the test host.
$image = Join-Path $work 'Image'
$log = Join-Path $work 'Image.log'
[void][IO.Directory]::CreateDirectory($image)
$arguments = @('/a', ('"' + $msi + '"'), '/qn', '/norestart', '/l*v', ('"' + $log + '"'), ('TARGETDIR="' + $image + '"'))
$process = Start-Process -FilePath (Join-Path $env:SystemRoot 'System32\msiexec.exe') -WindowStyle Hidden -ArgumentList $arguments -Wait -PassThru
if ($process.ExitCode -ne 0) { throw "Image extraction failed with exit code $($process.ExitCode). See $log" }
$folder = Join-Path $image 'Programs\NurFurDich'
if (@(Get-ChildItem -LiteralPath $image -File -Recurse -Force).Count -ne $files.Count + 1) {
    throw 'Unexpected files in the installer image.'
}
foreach ($file in $files) {
    if ((Get-FileHash -LiteralPath (Join-Path $folder $file)).Hash -ne $hashes[$file]) {
        throw "The installed payload differs for $file."
    }
}
if ((Get-FileHash -LiteralPath $msi).Hash -ne $msiHash) { throw 'MSI changed during verification.' }
Write-Output "PASS: Version $version, launch and upgrade rules, per-user path and all $($files.Count) MSI payload hashes. SHA-256 $msiHash"
if ($RunAppChecks) { & (Join-Path $PSScriptRoot 'Test-NurFurDich.ps1') -Executable (Join-Path $folder 'NurFurDich.exe') }
