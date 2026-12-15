#Requires -Version 5.1
# Build a per-user MSI and optionally a portable ZIP from the same reviewed Windows payload.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $OutputDirectory,
    [string] $Executable = (Join-Path $PSScriptRoot '..\release\NurFurDich.exe'),
    [ValidatePattern('^[0-9a-fA-F]{64}$')][string] $ExpectedSha256,
    [switch] $IncludeZip,
    [switch] $RequireSignedExecutable
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = Split-Path -Parent $PSScriptRoot
$exe = (Get-Item -LiteralPath $Executable).FullName
$info = [Diagnostics.FileVersionInfo]::GetVersionInfo($exe)
$name = "Nur F$([char]252)r Dich"
if ($info.ProductName -ne $name -or [IO.Path]::GetFileName($exe) -ne 'NurFurDich.exe') {
    throw 'Choose the published NurFurDich.exe.'
}
$hash = (Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash
if ($ExpectedSha256 -and $hash -ne $ExpectedSha256) { throw 'The expected executable hash did not match.' }
if ($RequireSignedExecutable -and (Get-AuthenticodeSignature -LiteralPath $exe).Status -ne 'Valid') {
    throw 'A valid executable signature was requested.'
}
$binary = [IO.BinaryReader]::new([IO.File]::OpenRead($exe))
try {
    $binary.BaseStream.Position = 0x3c
    $binary.BaseStream.Position = $binary.ReadUInt32()
    if ($binary.ReadUInt32() -ne 0x4550 -or $binary.ReadUInt16() -ne 0x8664) {
        throw 'The Windows package requires a win-x64 executable.'
    }
}
finally { $binary.Dispose() }
$version = '{0}.{1}.{2}' -f $info.FileMajorPart, $info.FileMinorPart, $info.FileBuildPart
if ($info.FileMajorPart -gt 255 -or $info.FileMinorPart -gt 255) { throw 'Unsupported MSI version.' }
$destination = [IO.Directory]::CreateDirectory($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)).FullName
$target = Join-Path $destination "NurFurDich-$version-win-x64.msi"
$zipTarget = Join-Path $destination "NurFurDich-v$version-win-x64.zip"
if (Test-Path -LiteralPath $target) { throw 'Choose an output folder without an existing MSI for this version.' }
if ($IncludeZip -and (Test-Path -LiteralPath $zipTarget)) { throw 'Choose an output folder without an existing ZIP for this version.' }
$work = [IO.Path]::Combine($destination, 'NfdPackage-' + [guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($work)
$encoding = [Text.Encoding]::GetEncoding(1252)
$product = [guid]::NewGuid().ToString('B').ToUpperInvariant()
$package = [guid]::NewGuid().ToString('B').ToUpperInvariant()
# Keep these identifiers stable for later versions of the same per-user product.
$upgrade = '{1101ACC3-7D7F-4191-B8C8-650E0A791F6C}'
$program = '{DE6CB594-CD17-4284-8842-C34F5A23663B}'
$notices = '{2687C05D-DAE4-4AE8-80BB-23441F481E2F}'

function Invoke-InstallerMethod {
    param($Object, [string] $Name, [object[]] $Parameters = @())
    $result = $Object.GetType().InvokeMember($Name, [Reflection.BindingFlags]::InvokeMethod, $null, $Object, $Parameters)
    if ($null -ne $result) { $result }
}
function Get-InstallerProperty {
    param($Object, [string] $Name, [object[]] $Parameters = @())
    $Object.GetType().InvokeMember($Name, [Reflection.BindingFlags]::GetProperty, $null, $Object, $Parameters)
}
function Set-InstallerProperty {
    param($Object, [string] $Name, [object[]] $Parameters)
    [void]$Object.GetType().InvokeMember($Name, [Reflection.BindingFlags]::SetProperty, $null, $Object, $Parameters)
}
function Close-InstallerObject($Object) {
    if ($null -ne $Object) { [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($Object) }
}

function Add-InstallerTable {
    param([string] $Name, [string] $Columns, [string] $Types, [string] $Keys, [string[]] $Rows)
    # The Windows Installer import format uses tab-separated text with a three-line header.
    $lines = @($Columns, $Types, "$Name|$Keys") + $Rows
    $count = $Columns.Split('|').Count
    foreach ($row in @($Types) + $Rows) {
        if ($row.Split('|').Count -ne $count) { throw "Wrong column count for $Name." }
    }
    $data = ($lines -join "`r`n").Replace('|', "`t").Replace('~', '|') + "`r`n"
    [IO.File]::WriteAllText((Join-Path $work "$Name.idt"), $data, $encoding)
    try { Invoke-InstallerMethod $db 'Import' @($work, "$Name.idt") }
    catch { throw "Could not create the $Name table. $($_.Exception.Message)" }
}

function Add-InstallerSequence([string] $Table, [string[]] $Actions) {
    Add-InstallerTable $Table 'Action|Condition|Sequence' 's72|S255|I2' 'Action' $Actions
}

# Deliberately use a file allowlist. No recursive copies from the checkout or a user's profile.
$payload = @(
    @('Application', 'Program', 'NFD.EXE~NurFurDich.exe', $exe),
    @('License', 'Program', 'LICENSE', (Join-Path $root 'LICENSE')),
    @('Privacy', 'Program', 'PRIVACY.MD~PRIVACY.md', (Join-Path $root 'PRIVACY.md')),
    @('Cantarell', 'Notices', 'FONT.TXT~Cantarell.txt', (Join-Path $root 'release\licenses\Cantarell.txt')),
    @('PdfPig', 'Notices', 'PDFPIG.TXT~PdfPig.txt', (Join-Path $root 'release\licenses\PdfPig.txt')),
    @('Dotnet', 'Notices', 'DOTNET.TXT~dotnet.txt', (Join-Path $root 'release\licenses\dotnet.txt')),
    @('DotnetNotices', 'Notices', 'OTHER.TXT~dotnet-third-party.txt', (Join-Path $root 'release\licenses\dotnet-third-party.txt')),
    @('Desktop', 'Notices', 'DESKTOP.TXT~windows-desktop.txt', (Join-Path $root 'release\licenses\windows-desktop.txt')),
    @('WindowsComponents', 'Notices', 'WINCOMP.TXT~windows-components.txt', (Join-Path $root 'release\licenses\windows-components.txt'))
)
$installer = $db = $summary = $view = $record = $null
try {
    $cabinet = @(
        '.OPTION EXPLICIT', '.Set CabinetNameTemplate=Payload.cab', '.Set DiskDirectoryTemplate=.',
        '.Set CompressionType=MSZIP', '.Set Cabinet=ON', '.Set Compress=ON',
        '.Set MaxDiskSize=0', '.Set MaxCabinetSize=0', '.Set MaxDiskFileCount=0'
    )
    $files = @()
    foreach ($part in $payload) {
        $id, $component, $filename, $path = $part
        $file = Join-Path $work $id
        [IO.File]::Copy($path, $file)
        $expected = if ($id -eq 'Application') { $hash } else { (Get-FileHash -LiteralPath $path).Hash }
        if ((Get-FileHash -LiteralPath $file).Hash -ne $expected) { throw "File changed while packaging $id." }
        $number = $files.Count + 1
        $length = (Get-Item -LiteralPath $file).Length
        $binaryVersion = if ($id -eq 'Application') { "$version.$($info.FilePrivatePart)" } else { '' }
        $files += "$id|$component|$filename|$length|$binaryVersion||512|$number"
        $cabinet += "$id $id"
    }
    [IO.File]::WriteAllLines((Join-Path $work 'Payload.ddf'), [string[]] $cabinet, [Text.Encoding]::ASCII)
    $cab = Start-Process -FilePath (Join-Path $env:SystemRoot 'System32\makecab.exe') -WindowStyle Hidden -Wait -PassThru -WorkingDirectory $work -ArgumentList '/F', 'Payload.ddf'
    if ($cab.ExitCode -ne 0) { throw 'Windows could not create the installer cabinet.' }

    $installer = New-Object -ComObject WindowsInstaller.Installer
    $db = Invoke-InstallerMethod $installer 'OpenDatabase' @("$work\Package.msi", 3)
    $summary = Get-InstallerProperty $db 'SummaryInformation' @(20)
    $properties = @{
        1 = 1252; 2 = 'Installation Database'; 3 = $name; 4 = 'NurFurDich'
        5 = 'Installer'; 6 = 'Study application for the current Windows user'
        7 = 'x64;1033'; 9 = $package; 14 = 500; 15 = 10; 18 = 'NurFurDich'; 19 = 2
    }
    foreach ($id in $properties.Keys) { Set-InstallerProperty $summary 'Property' @($id, $properties[$id]) }
    Invoke-InstallerMethod $summary 'Persist'
    Add-InstallerTable 'Property' 'Property|Value' 's72|l0' 'Property' @(
        "ProductName|$name", "ProductVersion|$version", 'ProductLanguage|1033', 'Manufacturer|NurFurDich',
        "ProductCode|$product", "UpgradeCode|$upgrade", 'ARPNOMODIFY|1', 'INSTALLLEVEL|1',
        'SecureCustomProperties|NFD_OLDER;NFD_CURRENT;NFD_OS_BUILD', 'DefaultUIFont|Normal'
    )
    Add-InstallerTable 'Directory' 'Directory|Directory_Parent|DefaultDir' 's72|S72|l255' 'Directory' @(
        'TARGETDIR||SourceDir', 'LocalAppDataFolder|TARGETDIR|.', 'ProgramMenuFolder|TARGETDIR|.',
        'UserPrograms|LocalAppDataFolder|Programs', 'AppDir|UserPrograms|NFD~NurFurDich', 'LicenseDir|AppDir|licenses'
    )
    Add-InstallerTable 'Component' 'Component|ComponentId|Directory_|Attributes|Condition|KeyPath' 's72|S38|s72|i2|S255|S72' 'Component' @(
        "Program|$program|AppDir|260||UserInstall", "Notices|$notices|LicenseDir|260||UserNotices"
    )
    Add-InstallerTable 'Registry' 'Registry|Root|Key|Name|Value|Component_' 's72|i2|l255|L255|L0|s72' 'Registry' @(
        'UserInstall|1|Software\NurFurDich\Installer|Version|[ProductVersion]|Program',
        'UserNotices|1|Software\NurFurDich\Installer|Licenses|[ProductVersion]|Notices'
    )
    Add-InstallerTable 'Feature' 'Feature|Feature_Parent|Title|Description|Display|Level|Directory_|Attributes' 's38|S38|L64|L255|I2|i2|S72|i2' 'Feature' @(
        "StudyApp||$name|Desktop application and notices|1|1|AppDir|0"
    )
    Add-InstallerTable 'FeatureComponents' 'Feature_|Component_' 's38|s72' 'Feature_|Component_' @('StudyApp|Program', 'StudyApp|Notices')
    Add-InstallerTable 'File' 'File|Component_|FileName|FileSize|Version|Language|Attributes|Sequence' 's72|s72|l255|i4|S72|S20|I2|i2' 'File' $files
    Add-InstallerTable 'Media' 'DiskId|LastSequence|DiskPrompt|Cabinet|VolumeLabel|Source' 'i2|i2|L64|S255|S32|S72' 'DiskId' @(
        "1|$($files.Count)||#Payload.cab||"
    )
    Add-InstallerTable 'Shortcut' 'Shortcut|Directory_|Name|Component_|Target|Arguments|Description|Hotkey|Icon_|IconIndex|ShowCmd|WkDir' 's72|s72|l128|s72|s72|S255|L255|I2|S72|I2|I2|S72' 'Shortcut' @(
        "StudyLink|ProgramMenuFolder|NFD~$name|Program|[#Application]||$name||||1|AppDir"
    )
    # Read the actual OS build as a decimal string. The empty Signature table keeps this a raw value search.
    Add-InstallerTable 'Signature' 'Signature|FileName|MinVersion|MaxVersion|MinSize|MaxSize|MinDate|MaxDate|Languages' 's72|s255|S20|S20|I4|I4|I4|I4|S255' 'Signature' @()
    Add-InstallerTable 'RegLocator' 'Signature_|Root|Key|Name|Type' 's72|i2|s255|S255|I2' 'Signature_' @(
        'OsBuild|2|SOFTWARE\Microsoft\Windows NT\CurrentVersion|CurrentBuildNumber|18'
    )
    Add-InstallerTable 'AppSearch' 'Property|Signature_' 's72|s72' 'Property|Signature_' @('NFD_OS_BUILD|OsBuild')
    # Replace only strictly older products. Detect equal or later versions without removing them.
    Add-InstallerTable 'Upgrade' 'UpgradeCode|VersionMin|VersionMax|Language|Attributes|Remove|ActionProperty' 's38|S20|S20|S255|i4|S255|s72' 'UpgradeCode|VersionMin|VersionMax|Language|Attributes' @(
        "$upgrade|0.0.0|$version||256||NFD_OLDER", "$upgrade|$version|||258||NFD_CURRENT"
    )
    Add-InstallerTable 'LaunchCondition' 'Condition|Description' 's255|l255' 'Condition' @(
        "Installed OR NOT NFD_CURRENT|This or a newer version of $name is already installed.",
        'Installed OR (VersionNT64 AND NFD_OS_BUILD >= 19041)|This application requires 64-bit Windows 10 version 2004 or later.',
        'Installed OR NOT ALLUSERS|Install this package for your own Windows account.'
    )

    # Show what will change before executing the standard Windows Installer actions.
    Add-InstallerTable 'TextStyle' 'TextStyle|FaceName|Size|Color|StyleBits' 's72|s32|i2|I4|I2' 'TextStyle' @(
        'Normal|Segoe UI|9||0', 'Heading|Segoe UI|15||1'
    )
    Add-InstallerTable 'Dialog' 'Dialog|HCentering|VCentering|Width|Height|Attributes|Title|Control_First|Control_Default|Control_Cancel' 's72|i2|i2|i2|i2|i4|L128|s50|S50|S50' 'Dialog' @(
        'Welcome|50|50|350|178|7|[ProductName] Setup|Install|Install|Cancel',
        'Finished|50|50|350|146|7|[ProductName] Setup|Done|Done|Done'
    )
    Add-InstallerTable 'Control' 'Dialog_|Control|Type|X|Y|Width|Height|Attributes|Property|Text|Control_Next|Help' 's72|s50|s20|i2|i2|i2|i2|I4|S72|L0|S50|L50' 'Dialog_|Control' @(
        'Welcome|Title|Text|18|16|315|26|3||{\Heading}[ProductName]||',
        'Welcome|Prompt|Text|18|53|315|62|3||Install version [ProductVersion] for this Windows account and add a Start menu shortcut. Close the app before updating. Back up your study data before switching versions.||',
        'Welcome|Line|Line|0|128|350|1|3||||',
        'Welcome|Install|PushButton|182|142|72|22|3||Install|Cancel|',
        'Welcome|Cancel|PushButton|261|142|72|22|3||Cancel|Install|',
        'Finished|Title|Text|18|16|315|26|3||{\Heading}Setup complete||',
        'Finished|Prompt|Text|18|53|315|40|3||You can open [ProductName] from the Windows Start menu.||',
        'Finished|Done|PushButton|261|106|72|22|3||Done|Done|'
    )
    Add-InstallerTable 'ControlEvent' 'Dialog_|Control_|Event|Argument|Condition|Ordering' 's72|s50|s50|l255|S255|I2' 'Dialog_|Control_|Event|Argument|Condition' @(
        'Welcome|Install|EndDialog|Return|1|1', 'Welcome|Cancel|EndDialog|Exit|1|1', 'Finished|Done|EndDialog|Return|1|1'
    )
    $cost = @('CostInitialize||800', 'FileCost||900', 'CostFinalize||1000')
    $start = @('FindRelatedProducts||25', 'AppSearch||50', 'LaunchConditions||100', 'ValidateProductID||700') + $cost
    Add-InstallerSequence 'InstallUISequence' ($start + @(
        'Welcome|NOT Installed|1200', 'ExecuteAction||1300', 'Finished|NOT Installed AND NOT REMOVE|1400'
    ))
    Add-InstallerSequence 'InstallExecuteSequence' ($start + @(
        'InstallValidate||1400', 'InstallInitialize||1500', 'RemoveExistingProducts|NFD_OLDER|1510',
        'ProcessComponents||1600', 'UnpublishFeatures||1800', 'RemoveRegistryValues||2600', 'RemoveShortcuts||3200',
        'RemoveFiles||3500', 'InstallFiles||4000', 'CreateShortcuts||4500', 'WriteRegistryValues||5000',
        'RegisterUser||6000', 'RegisterProduct||6100', 'PublishFeatures||6300', 'PublishProduct||6400', 'InstallFinalize||6600'
    ))
    Add-InstallerSequence 'AdminExecuteSequence' ($cost + @(
        'InstallValidate||1400', 'InstallInitialize||1500', 'InstallAdminPackage||3900', 'InstallFiles||4000', 'InstallFinalize||6600'
    ))

    $view = Invoke-InstallerMethod $db 'OpenView' @('INSERT INTO `_Streams` (`Name`, `Data`) VALUES (?, ?)')
    $record = Invoke-InstallerMethod $installer 'CreateRecord' @(2)
    Set-InstallerProperty $record 'StringData' @(1, 'Payload.cab')
    Invoke-InstallerMethod $record 'SetStream' @(2, "$work\Payload.cab")
    Invoke-InstallerMethod $view 'Execute' @($record)
    Invoke-InstallerMethod $view 'Close'
    Invoke-InstallerMethod $db 'Commit'
}
finally {
    foreach ($object in @($record, $view, $summary, $db, $installer)) { Close-InstallerObject $object }
}
$built = Join-Path $work 'Package.msi'
if ($IncludeZip) {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zipFile = Join-Path $work 'Portable.zip'
    $archive = [IO.Compression.ZipFile]::Open($zipFile, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($part in $payload) {
            $id, $component, $filename, $path = $part
            $entry = $filename.Split('~')[-1]
            if ($component -eq 'Notices') { $entry = "licenses/$entry" }
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, (Join-Path $work $id), $entry)
        }
    }
    finally { $archive.Dispose() }
    [IO.File]::Move($zipFile, $zipTarget)
}
[IO.File]::Copy($built, $target)
if ((Get-FileHash -LiteralPath $built).Hash -ne (Get-FileHash -LiteralPath $target).Hash) {
    throw 'The MSI changed while copying to the output directory.'
}
# This unique build directory contains only temporary copies and the generated table text.
$resolved = (Resolve-Path -LiteralPath $work).ProviderPath
if ($resolved -ne $work -or (Split-Path -Parent $resolved) -ne $destination.TrimEnd('\') -or
    (Split-Path -Leaf $resolved) -notmatch '^NfdPackage-[a-f0-9]{32}$' -or
    ((Get-Item -LiteralPath $resolved -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) -or
    (Get-ChildItem -LiteralPath $resolved -Force | Where-Object { $_.PSIsContainer -or ($_.Attributes -band [IO.FileAttributes]::ReparsePoint) })) {
    Write-Warning 'The build directory layout changed. It has been left in place.'
} else {
    Remove-Item -LiteralPath $resolved -Recurse -Force
}
$result = Get-FileHash -LiteralPath $target
if ($IncludeZip) {
    $result | Add-Member -NotePropertyName ZipPath -NotePropertyValue $zipTarget
    $result | Add-Member -NotePropertyName ZipHash -NotePropertyValue (Get-FileHash -LiteralPath $zipTarget).Hash
}
$result
