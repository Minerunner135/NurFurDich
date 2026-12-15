# Run on Windows with the built desktop executable. Each run gets its own temporary profile.
[CmdletBinding()]
param(
    [string] $Executable = (Join-Path $PSScriptRoot '..\release\NurFurDich.exe'),
    [ValidateRange(30,900)] [int] $TimeoutSeconds = 300
)

$ErrorActionPreference = 'Stop'
$application = (Resolve-Path -LiteralPath $Executable).Path
$run = Join-Path ([System.IO.Path]::GetTempPath()) ('NurFurDich-Tests-' + [guid]::NewGuid().ToString('N'))
New-Item -Path $run -ItemType Directory | Out-Null
Write-Output "Test reports and synthetic screenshots in $run"

function New-StudySamplePdf([string] $Path) {
    # ASCII-only streams keep PDF byte offsets identical to the string indices.
    $objects = [System.Collections.Generic.List[string]]::new()
    $pages = (1..14 | ForEach-Object { "$($_ * 2 + 2) 0 R" }) -join ' '
    $objects.Add('<< /Type /Catalog /Pages 2 0 R >>')
    $objects.Add("<< /Type /Pages /Kids [$pages] /Count 14 >>")
    $objects.Add('<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>')
    foreach ($number in 1..14) {
        $contents = $objects.Count + 2
        $objects.Add("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 3 0 R >> >> /Contents $contents 0 R >>")
        $stream = @"
0.09 0.16 0.22 rg 0 630 595 212 re f
0.99 0.79 0.45 rg 45 756 50 4 re f
1 1 1 rg BT /F1 26 Tf 46 696 Td (Computer networks) Tj ET
0.09 0.16 0.22 rg BT /F1 18 Tf 46 565 Td (Chapter $number   /   DNS and IP addresses) Tj ET
BT /F1 13 Tf 46 516 Td (A DNS query can resolve a host name to an IP address.) Tj ET
BT /F1 13 Tf 46 492 Td (A router connects networks. A switch links devices in a LAN.) Tj ET
0.86 0.91 0.95 rg 46 315 503 120 re f
0.16 0.34 0.40 rg 88 367 84 10 re f 239 367 84 10 re f 390 367 84 10 re f
0.14 0.27 0.33 rg BT /F1 12 Tf 46 54 Td (LOCAL STUDY LAB    /    Page $number) Tj ET
"@
        $stream += "`n"
        $objects.Add("<< /Length $($stream.Length) >>`nstream`n${stream}endstream")
    }
    $pdf = [System.Text.StringBuilder]::new("%PDF-1.4`n")
    $offsets = [System.Collections.Generic.List[int]]::new()
    foreach ($entry in $objects) {
        $offsets.Add($pdf.Length)
        [void] $pdf.Append("$($offsets.Count) 0 obj`n$entry`nendobj`n")
    }
    $xref = $pdf.Length
    $size = $objects.Count + 1
    [void] $pdf.Append("xref`n0 $size`n0000000000 65535 f `n")
    foreach ($offset in $offsets) { [void] $pdf.Append($offset.ToString('D10') + " 00000 n `n") }
    [void] $pdf.Append("trailer`n<< /Size $size /Root 1 0 R >>`nstartxref`n$xref`n%%EOF`n")
    [System.IO.File]::WriteAllText($Path, $pdf.ToString(), [System.Text.Encoding]::ASCII)
}

function Invoke-StudyCheck([string] $Name, [string] $Mode) {
    $directory = (New-Item -ItemType Directory -Path (Join-Path $run $Name)).FullName
    $report = Join-Path $directory 'report.txt'
    $arguments = @($Mode)
    if ($Mode -eq '--self-test') {
        $sample = Join-Path $directory 'Network Basics.pdf'
        New-StudySamplePdf $sample
        $arguments += '"' + $sample + '"'
    }
    $arguments += '"' + $report + '"'
    $process = Start-Process -FilePath $application -WorkingDirectory $directory -ArgumentList $arguments -WindowStyle Hidden -PassThru
    try {
        if (!$process.WaitForExit($TimeoutSeconds * 1000)) {
            $process.Kill()
            $latest = Get-ChildItem -LiteralPath $directory -File | Sort-Object LastWriteTime -Descending | Select-Object -First 1
            throw "Timed out during $Name after $TimeoutSeconds seconds. Last output was $($latest.Name)."
        }
        if (!(Test-Path -LiteralPath $report)) { throw "No report from $Name. Exit code $($process.ExitCode)." }
        $result = Get-Content -LiteralPath $report -Raw -Encoding UTF8
        if ($process.ExitCode -ne 0 -or $result -notmatch '^PASS:') { throw "$Name failed. $result" }
        if ($Mode -eq '--self-test' -and !(Test-Path -LiteralPath (Join-Path $directory 'pdf-find.png'))) {
            throw 'The reader did not exercise search and highlight alignment.'
        }
        Write-Output "$Name - $result"
        if ($Mode -ne '--self-test') { Get-Content -LiteralPath (Join-Path $directory 'reading.txt') }
    }
    finally { $process.Dispose() }
}

Invoke-StudyCheck 'review' '--self-test-storage'
Invoke-StudyCheck 'reader' '--self-test'
Invoke-StudyCheck 'reduced' '--self-test-reduced-motion'
