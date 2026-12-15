param(
    [string]$SumsFile = (Join-Path $PSScriptRoot 'SHA256SUMS.txt'),
    [string]$TargetDir = ''
)

$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($TargetDir)) {
    $TargetDir = Split-Path -Parent $SumsFile
}
if (-not (Test-Path -LiteralPath $SumsFile)) {
    Write-Error "SHA256SUMS.txt not found: $SumsFile"
    exit 2
}

$checked = 0
$failed = 0
$missing = 0

foreach ($rawLine in Get-Content -LiteralPath $SumsFile) {
    $line = $rawLine.Trim()
    if ([string]::IsNullOrWhiteSpace($line)) { continue }
    if ($line -notmatch '^([0-9a-fA-F]{64})\s+\*?(.+)$') {
        Write-Warning "Skipping unrecognized line: $line"
        continue
    }
    $expected = $Matches[1].ToUpperInvariant()
    $name = $Matches[2].Trim()
    $filePath = Join-Path $TargetDir $name
    if (-not (Test-Path -LiteralPath $filePath)) {
        Write-Host "MISSING  $name" -ForegroundColor Yellow
        $missing++
        continue
    }
    $actual = (Get-FileHash -LiteralPath $filePath -Algorithm SHA256).Hash.ToUpperInvariant()
    $checked++
    if ($actual -eq $expected) {
        Write-Host "OK       $name" -ForegroundColor Green
    } else {
        Write-Host "MISMATCH $name (expected $expected, got $actual)" -ForegroundColor Red
        $failed++
    }
}

if ($checked -eq 0) {
    Write-Error "No matching release files found in $TargetDir"
    exit 1
}
if ($failed -gt 0) {
    Write-Error "$failed file(s) failed SHA-256 verification."
    exit 1
}
Write-Host "Verified $checked file(s) successfully (missing: $missing)."
exit 0
