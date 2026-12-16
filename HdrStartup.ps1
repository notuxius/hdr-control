# Shared by setup and the tray. Windows manages sign-in through this user's Startup folder.
$hdrUninstallKey = 'HKLM:\Software\Microsoft\Windows\CurrentVersion\Uninstall\HdrContextMenu.Bootstrap'
function Get-HdrProgramDirectory {
    $entry = Get-ItemProperty -LiteralPath $hdrUninstallKey -ErrorAction SilentlyContinue
    if ($entry.Owner -eq 'HdrSdrMenu.LocalScript.v1' -and $entry.InstallLocation) { return $entry.InstallLocation }
    $programFiles = if ($env:ProgramW6432) { $env:ProgramW6432 } else { [Environment]::GetFolderPath('ProgramFiles') }
    return Join-Path $programFiles 'HDR Control'
}

$hdrProgramDirectory = Get-HdrProgramDirectory
$hdrSharedDirectory = Join-Path $env:ProgramData 'HdrSdrMenu'
$hdrStateDirectory = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'HDR Control'
$hdrStartupLink = Join-Path ([Environment]::GetFolderPath('Startup')) 'HDR Control.lnk'
# Setup may write shortcuts for a new location while checking ownership at the old one.
$hdrRegisteredTarget = Join-Path $hdrProgramDirectory 'HDR Control.exe'
$hdrLaunchArguments = '--startup'
$hdrStartupApproval = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\StartupFolder'
$hdrProtocolPath = 'HKCU:\Software\Classes\notuxius-hdr-control'

function Get-HdrDataDirectory {
    if ($PSScriptRoot -eq $hdrProgramDirectory) { return $hdrStateDirectory }
    return $PSScriptRoot
}

function Register-HdrNotificationProtocol([switch]$RefreshShell) {
    $owner = 'HdrSdrMenu.LocalScript.v1'
    $command = '"{0}" //NoLogo "{1}" Notification "%1"' -f (Join-Path $env:SystemRoot 'System32\wscript.exe'),(Join-Path $hdrProgramDirectory 'Toggle-HdrSdr.vbs')
    $key = Get-Item -LiteralPath $hdrProtocolPath -ErrorAction SilentlyContinue
    if ($key -and $key.GetValue('Owner') -ne $owner) { throw 'The notification protocol is registered by another app.' }
    $commandPath = Join-Path $hdrProtocolPath 'shell\open\command'
    $open = Get-Item -LiteralPath $commandPath -ErrorAction SilentlyContinue
    if (-not $key -or $null -eq $key.GetValue('URL Protocol') -or -not $open -or $open.GetValue('') -ne $command) {
        New-Item -Path $commandPath -Force | Out-Null
        Set-Item -LiteralPath $hdrProtocolPath -Value 'URL:HDR Control'
        New-ItemProperty -LiteralPath $hdrProtocolPath -Name Owner -Value $owner -Force | Out-Null
        Set-Item -LiteralPath $commandPath -Value $command
        New-ItemProperty -LiteralPath $hdrProtocolPath -Name 'URL Protocol' -Value '' -PropertyType String -Force | Out-Null
        $RefreshShell = $true
    }
    if ($RefreshShell) {
        if (-not ('LocalHdrMenu.ShellAssociations' -as [type])) {
            Add-Type -Namespace LocalHdrMenu -Name ShellAssociations -MemberDefinition '[System.Runtime.InteropServices.DllImport("shell32.dll")] public static extern void SHChangeNotify(int change, uint flags, System.IntPtr item1, System.IntPtr item2);'
        }
        [LocalHdrMenu.ShellAssociations]::SHChangeNotify(0x08000000,0,[IntPtr]::Zero,[IntPtr]::Zero)
    }
}

function Test-HdrStartupShortcut([switch]$Legacy) {
    if (-not (Test-Path -LiteralPath $hdrStartupLink -PathType Leaf)) { return $false }
    $link=(New-Object -ComObject WScript.Shell).CreateShortcut($hdrStartupLink)
    if ($Legacy) {
        if ($link.TargetPath -eq (Join-Path $hdrSharedDirectory 'HDR Control.exe')) { return $link.Arguments -eq $hdrLaunchArguments }
        $arguments='//NoLogo "{0}"' -f (Join-Path $hdrSharedDirectory 'Start-Tray.vbs')
        return $link.TargetPath -eq (Join-Path $env:SystemRoot 'System32\wscript.exe') -and $link.Arguments -eq $arguments
    }
    return $link.TargetPath -eq $hdrRegisteredTarget -and $link.Arguments -eq $hdrLaunchArguments
}

function Write-HdrLaunchShortcut([string]$Path) {
    $link=(New-Object -ComObject WScript.Shell).CreateShortcut($Path)
    $link.TargetPath=Join-Path $hdrProgramDirectory 'HDR Control.exe'
    $link.Arguments=$hdrLaunchArguments
    $link.WorkingDirectory=$hdrProgramDirectory
    $link.Description='HDR Control - HDR controls, automatic switching, and SDR brightness'
    $link.IconLocation=',0' # Use the executable's embedded sparkle icon.
    $link.Save()
}

function Get-HdrStartupEnabled {
    if (-not (Test-HdrStartupShortcut)) { return $false }
    # Respect a separate disable in Windows Startup Apps. Never write its approval data.
    $approval=Get-ItemProperty -LiteralPath $hdrStartupApproval -Name 'HDR Control.lnk' -ErrorAction SilentlyContinue
    $bytes=$approval.'HDR Control.lnk'
    return -not $bytes -or ($bytes[0] -band 1) -eq 0
}

function Set-HdrStartupEnabled([bool]$Enabled, [switch]$Refresh) {
    $owned=Test-HdrStartupShortcut
    if ($Enabled -and (-not $owned -or $Refresh)) {
        if (-not $owned -and (Test-Path -LiteralPath $hdrStartupLink) -and -not (Test-HdrStartupShortcut -Legacy)) {
            throw 'An unrelated shortcut already uses HDR Control.lnk in Startup.'
        }
        if ($Refresh) { [IO.File]::Delete($hdrStartupLink) }
        Write-HdrLaunchShortcut $hdrStartupLink
    } elseif (-not $Enabled -and ($owned -or (Test-HdrStartupShortcut -Legacy))) {
        Remove-Item -LiteralPath $hdrStartupLink -ErrorAction Stop
    }
}
