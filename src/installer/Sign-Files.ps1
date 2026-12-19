<#
.SYNOPSIS
    Authenticode-signs release files with the PFX in SIGNING_CERT_PFX_BASE64 / SIGNING_CERT_PASSWORD, then verifies them.
.DESCRIPTION
    Used by the release job only. The PFX is on disk just for the signtool call.
    Without the two secrets the files are left unsigned and the run carries a warning.
#>
param(
    [Parameter(Mandatory)][string[]]$Files,
    # Shown in the UAC prompt of a signed installer, which otherwise shows a random file name.
    [string]$Description
)
$ErrorActionPreference = 'Stop'

if (-not $env:SIGNING_CERT_PFX_BASE64 -or -not $env:SIGNING_CERT_PASSWORD) {
    Write-Host "::warning::No signing certificate is set, so these files stay unsigned: $($Files -join ', ')"
    return
}
$signtool = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\signtool.exe" |
    Sort-Object FullName -Descending | Select-Object -First 1 -ExpandProperty FullName
if (-not $signtool) { throw 'signtool.exe not found in the Windows SDK.' }

$describe = if ($Description) { @('/d', $Description) } else { @() }
$pfx = Join-Path $env:RUNNER_TEMP 'packman-signing.pfx'
try {
    [IO.File]::WriteAllBytes($pfx, [Convert]::FromBase64String($env:SIGNING_CERT_PFX_BASE64))
    & $signtool sign /f $pfx /p $env:SIGNING_CERT_PASSWORD /fd SHA256 /tr http://timestamp.digicert.com /td SHA256 @describe $Files
    if ($LASTEXITCODE -ne 0) { throw "signtool sign failed with exit code $LASTEXITCODE" }
    & $signtool verify /pa $Files
    if ($LASTEXITCODE -ne 0) { throw "signtool verify failed with exit code $LASTEXITCODE" }
}
finally {
    Remove-Item -LiteralPath $pfx -Force -ErrorAction SilentlyContinue
}
