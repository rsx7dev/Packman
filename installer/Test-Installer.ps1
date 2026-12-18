<#
.SYNOPSIS
    Installs, upgrades and removes the Packman MSI both ways and checks where everything lands.
.DESCRIPTION
    Run it elevated, on a computer without Packman installed: the all-users half needs administrator rights.
    -UpgradeMsi is the same package built with a higher version.
#>
param(
    [Parameter(Mandatory)][string]$Msi,
    [Parameter(Mandatory)][string]$UpgradeMsi
)
$ErrorActionPreference = 'Stop'
$Msi = (Resolve-Path $Msi).Path
$UpgradeMsi = (Resolve-Path $UpgradeMsi).Path

$userFolder = Join-Path $env:LOCALAPPDATA 'Programs\Packman'
$machineFolder = Join-Path $env:ProgramFiles 'Packman'
$userShortcut = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\Packman.lnk'
$machineShortcut = Join-Path $env:ProgramData 'Microsoft\Windows\Start Menu\Programs\Packman.lnk'
$marker = 'Software\rsx7dev\Packman'

function Invoke-Msi([string[]]$Arguments) {
    $script:log = Join-Path $env:TEMP "packman-msi-$([guid]::NewGuid().ToString('N')).log"
    $all = $Arguments + @('/qn', '/norestart', '/l*v', "`"$script:log`"")
    $process = Start-Process msiexec.exe -ArgumentList $all -Wait -PassThru
    if ($process.ExitCode -ne 0) {
        Get-Content $script:log -Tail 80
        throw "msiexec $($Arguments -join ' ') exited with code $($process.ExitCode)."
    }
}

# The value setup writes so that an upgrade finds an all-users install: HKCU for just-for-me, HKLM for all users.
function Test-Marker([string]$Hive) {
    $null -ne (Get-ItemProperty -Path "$Hive\$marker" -Name Installed -ErrorAction SilentlyContinue)
}

function Assert-Installed([string]$Scope) {
    $user = $Scope -eq 'user'
    $expected = @{
        "$userFolder\Packman.exe"    = $user
        "$machineFolder\Packman.exe" = -not $user
        $userShortcut                = $user
        $machineShortcut             = -not $user
    }
    foreach ($path in $expected.Keys) {
        if ((Test-Path -LiteralPath $path) -ne $expected[$path]) {
            throw "After a '$Scope' install, '$path' should $(if ($expected[$path]) { 'exist' } else { 'not exist' })."
        }
    }
    if ((Test-Marker 'HKCU:') -ne $user -or (Test-Marker 'HKLM:') -eq $user) {
        throw "After a '$Scope' install, the Installed marker is in the wrong registry hive."
    }
    $folder = if ($user) { $userFolder } else { $machineFolder }
    foreach ($needed in 'Packman.dll', 'PSADT', 'MonacoEditor', 'LICENSE') {
        if (-not (Test-Path -LiteralPath (Join-Path $folder $needed))) { throw "'$needed' is missing from $folder." }
    }
}

function Assert-Removed {
    foreach ($path in $userFolder, $machineFolder, $userShortcut, $machineShortcut) {
        if (Test-Path -LiteralPath $path) { throw "'$path' is still there after the uninstall." }
    }
    if ((Test-Marker 'HKCU:') -or (Test-Marker 'HKLM:')) { throw 'The Installed marker is still in the registry after the uninstall.' }
}

function Get-InstalledCount {
    $roots = 'HKLM:\Software\Microsoft\Windows\CurrentVersion\Uninstall', 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall'
    @(Get-ItemProperty ($roots | ForEach-Object { "$_\*" }) -ErrorAction SilentlyContinue |
        Where-Object { $_.DisplayName -eq 'Packman' -and $_.Publisher -eq 'rsx7dev' }).Count
}

function Test-Scope([string]$Scope, [string[]]$InstallProperties) {
    Write-Host "== ${Scope}: install"
    Invoke-Msi (@('/i', "`"$Msi`"") + $InstallProperties)
    Assert-Installed $Scope

    # No properties on purpose: the upgrade has to find the earlier install and stay where it is.
    Write-Host "== ${Scope}: upgrade"
    Invoke-Msi @('/i', "`"$UpgradeMsi`"")
    Assert-Installed $Scope
    if ((Get-InstalledCount) -ne 1) { throw "Expected one Packman in Installed apps after the upgrade, found $(Get-InstalledCount)." }

    Write-Host "== ${Scope}: uninstall"
    Invoke-Msi @('/x', "`"$UpgradeMsi`"")
    Assert-Removed
}

if ((Get-InstalledCount) -ne 0) { throw 'Packman is already installed on this computer; remove it before running this test.' }

try {
    Test-Scope 'user' @()
    Test-Scope 'machine' @('ALLUSERS=1')
}
catch {
    # What the last msiexec run decided, for a failure that is not an msiexec error.
    Select-String -LiteralPath $script:log -Pattern 'Doing action: (Set|Clear|AppSearch|FindRelated)', 'PROPERTY CHANGE', 'Property\(.\): (ALLUSERS|MSIINSTALLPERUSER|MACHINEINSTALL|InstallFolder|WIX_UPGRADE_DETECTED)' |
        Where-Object { $_.Line -match 'ALLUSERS|MSIINSTALLPERUSER|MACHINEINSTALL|InstallFolder|WIX_UPGRADE|Doing action' } |
        ForEach-Object { Write-Host $_.Line }
    throw
}
Write-Host 'The installer passed both ways.'
