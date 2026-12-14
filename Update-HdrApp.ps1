[CmdletBinding()]
param([string]$Version, [switch]$FunctionsOnly)

# Stable releases use MAJOR.MINOR.PATCH. Preview releases are never offered.
function ConvertTo-HdrVersion([string]$Value) {
    if ($Value -cnotmatch '^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)$') { throw 'Invalid release version.' }
    return [version]$Value
}

function Get-HdrPackageFiles {
    return @('Setup.ps1','HdrSdrMenu.ps1','HdrTray.ps1','HdrProfiles.ps1','HdrStartup.ps1','ProfilesUi.cs','ProcessGridTheme.cs','TrayTheme.cs','HdrLocation.cs','Start-Tray.vbs','Toggle-HdrSdr.vbs',
        'Update-HdrApp.ps1','HdrApps.community.txt','VERSION','HdrSdrMenu.ico','HdrEnabled.ico','HdrAutoEnabled.ico','HdrAutoExit.ico','HdrEnabledPaused.ico','HdrAutoIdle.ico','HdrDisabled.ico','HdrUnavailable.ico',
        'HdrEnableAction.ico','HdrDisableAction.ico','HdrUnavailableAction.ico','hdr-context-menu.nss')
}

function Build-HdrLocationReader([string]$Source, [string]$Output) {
    $compiler = Join-Path $env:SystemRoot 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
    if (-not [IO.File]::Exists($compiler)) { throw 'The .NET Framework C# compiler is required to build the HDR Control location reader.' }
    & $compiler /nologo /target:winexe /optimize+ /reference:System.Device.dll "/out:$Output" ("/win32icon:" + (Join-Path $Source 'HdrSdrMenu.ico')) (Join-Path $Source 'HdrLocation.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Could not build the HDR Control location reader.' }
}

function Receive-HdrUpdate([string]$ReleaseVersion, [string]$Installer) {
    [void](ConvertTo-HdrVersion $ReleaseVersion)
    [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
    $tag = 'v' + $ReleaseVersion
    $release = Invoke-RestMethod -UseBasicParsing -Uri ('https://api.github.com/repos/notuxius/hdr-control/releases/tags/' + $tag) -TimeoutSec 20 -ErrorAction Stop
    if ($release.tag_name -cne $tag -or $release.draft -or $release.prerelease -or
        $release.immutable -isnot [bool] -or -not $release.immutable) {
        throw 'The update must come from an immutable stable GitHub release.'
    }
    $name = 'HDR-Control-' + $ReleaseVersion + '-Setup.exe'
    $assets = @($release.assets | Where-Object { $_.name -ceq $name -and $_.state -ceq 'uploaded' })
    if ($assets.Count -ne 1 -or $assets[0].size -le 0 -or $assets[0].size -gt 100MB -or
        $assets[0].digest -cnotmatch '^sha256:[0-9a-f]{64}$') {
        throw 'The release is missing a verified Windows installer.'
    }
    $url = 'https://github.com/notuxius/hdr-control/releases/download/' + $tag + '/' + $name
    Invoke-WebRequest -UseBasicParsing -Uri $url -OutFile $Installer -TimeoutSec 120 -ErrorAction Stop
    if ((Get-Item -LiteralPath $Installer).Length -ne $assets[0].size -or
        (Get-FileHash -LiteralPath $Installer -Algorithm SHA256).Hash -ine $assets[0].digest.Substring(7)) {
        throw 'The downloaded installer failed SHA-256 verification.'
    }
}

function Invoke-HdrUpdateInstaller([string]$Installer) {
    $arguments = '/SP- /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /NoRestartShell=1 /InAppUpdate=1'
    $process = Start-Process -FilePath $Installer -ArgumentList $arguments -WindowStyle Hidden -PassThru -ErrorAction Stop
    try {
        $process.WaitForExit()
        if ($process.ExitCode -ne 0) { throw ('Setup failed with exit code ' + $process.ExitCode + '.') }
    } finally { $process.Dispose() }
}

function Install-HdrUpdate([string]$ExpectedVersion,[string]$Installed = $PSScriptRoot) {
    [void](ConvertTo-HdrVersion $ExpectedVersion)
    $installer = $null
    try {
        $installer = Start-Process -FilePath (Join-Path $PSHOME 'powershell.exe') -ArgumentList (
            '-NoProfile -NonInteractive -STA -ExecutionPolicy Bypass -WindowStyle Hidden -File "{0}" -UpdateVersion {1} -NoRestart' -f (Join-Path $installed 'Setup.ps1'),$ExpectedVersion
        ) -Verb RunAs -WindowStyle Hidden -PassThru -ErrorAction Stop
        $installer.WaitForExit()
        if ($installer.ExitCode -ne 0) { throw 'The installer did not complete.' }
        if ([IO.File]::ReadAllText((Join-Path $Installed 'VERSION')).Trim() -cne $ExpectedVersion) { throw 'Installed version verification failed.' }
    } finally { if ($null -ne $installer) { $installer.Dispose() } }
}

if ($FunctionsOnly) { return }
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms
$result = 0
try {
    [void](ConvertTo-HdrVersion $Version)
    $installed = $PSScriptRoot
    $current = ConvertTo-HdrVersion ([IO.File]::ReadAllText((Join-Path $installed 'VERSION')).Trim())
    if ((ConvertTo-HdrVersion $Version) -le $current) { throw 'This version is already installed or is older than your current version.' }
    Install-HdrUpdate $Version
} catch {
    $result = 1
    [void][Windows.Forms.MessageBox]::Show(('Could not finish the update.' + "`n`n" + $_.Exception.Message),'HDR Control','OK','Warning')
}
exit $result
