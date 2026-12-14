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

function Expand-HdrUpdate([string]$Archive, [string]$Destination, [string]$ExpectedVersion) {
    [void](ConvertTo-HdrVersion $ExpectedVersion)
    Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
    $zip = [IO.Compression.ZipFile]::OpenRead($Archive)
    try {
        $roots = @($zip.Entries | ForEach-Object { $_.FullName.Split('/')[0] } | Select-Object -Unique)
        if ($roots.Count -ne 1 -or $roots[0] -cnotmatch ('^hdr-(?:control|context-menu)-v?' + [regex]::Escape($ExpectedVersion) + '$')) { throw 'The update archive has an unexpected root folder.' }
        $root = $roots[0] + '/'
        $required = @(Get-HdrPackageFiles)
        $found = @{}
        $total = 0L
        foreach ($entry in $zip.Entries) {
            $name = $entry.FullName
            if (-not $name.StartsWith($root,[StringComparison]::Ordinal) -or $name.Contains('\') -or $name.Contains(':') -or $name -match '(^|/)\.\.?(/|$)') {
                throw 'The update archive contains an unsafe path.'
            }
            if ((($entry.ExternalAttributes -shr 16) -band 0xF000) -eq 0xA000) { throw 'The update archive contains a symbolic link.' }
            $total += $entry.Length
            if ($total -gt 100MB) { throw 'The update archive is too large.' }
            $relative = $name.Substring($root.Length)
            if ($relative -in $required -or $relative -ceq 'LICENSE') {
                if ($found.ContainsKey($relative)) { throw 'The update archive contains a duplicate file.' }
                $found[$relative] = $entry
            }
        }
        foreach ($name in $required) { if (-not $found.ContainsKey($name)) { throw ('The update is missing ' + $name) } }
        $reader = [IO.StreamReader]::new($found['VERSION'].Open())
        try { $packageVersion = $reader.ReadToEnd().Trim() } finally { $reader.Dispose() }
        if ($packageVersion -cne $ExpectedVersion) { throw 'The downloaded version does not match the offered update.' }
        if (Test-Path -LiteralPath $Destination) { throw 'Update staging directory already exists.' }
        New-Item -ItemType Directory -Path $Destination -ErrorAction Stop | Out-Null
        $packageFiles = $required + @('LICENSE' | Where-Object { $found.ContainsKey($_) })
        foreach ($name in $packageFiles) {
            [IO.Compression.ZipFileExtensions]::ExtractToFile($found[$name],(Join-Path $Destination $name))
        }
        foreach ($name in @('Setup.ps1','HdrSdrMenu.ps1','HdrTray.ps1','HdrProfiles.ps1','HdrStartup.ps1','Update-HdrApp.ps1')) {
            $parseErrors = $null
            [void][Management.Automation.Language.Parser]::ParseFile((Join-Path $Destination $name),[ref]$null,[ref]$parseErrors)
            if ($parseErrors) { throw ('The update contains an invalid script: ' + $name) }
        }
    } finally { $zip.Dispose() }
}

function Receive-HdrUpdate([string]$ReleaseVersion, [string]$Archive) {
    [void](ConvertTo-HdrVersion $ReleaseVersion)
    [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
    $tag = 'v' + $ReleaseVersion
    $release = Invoke-RestMethod -UseBasicParsing -Uri ('https://api.github.com/repos/notuxius/hdr-control/releases/tags/' + $tag) -TimeoutSec 20 -ErrorAction Stop
    if ($release.tag_name -cne $tag -or $release.draft -or $release.prerelease -or
        $release.immutable -isnot [bool] -or -not $release.immutable) {
        throw 'The update must come from an immutable stable GitHub release.'
    }
    $name = 'HDR-Control-' + $tag + '-update.zip'
    $assets = @($release.assets | Where-Object { $_.name -ceq $name -and $_.state -ceq 'uploaded' })
    if ($assets.Count -ne 1 -or $assets[0].size -le 0 -or $assets[0].size -gt 100MB -or
        $assets[0].digest -cnotmatch '^sha256:[0-9a-f]{64}$') {
        throw 'The release is missing a verified update archive.'
    }
    $url = 'https://github.com/notuxius/hdr-control/releases/download/' + $tag + '/' + $name
    Invoke-WebRequest -UseBasicParsing -Uri $url -OutFile $Archive -TimeoutSec 120 -ErrorAction Stop
    if ((Get-Item -LiteralPath $Archive).Length -ne $assets[0].size -or
        (Get-FileHash -LiteralPath $Archive -Algorithm SHA256).Hash -ine $assets[0].digest.Substring(7)) {
        throw 'The downloaded update failed SHA-256 verification.'
    }
}

function Restore-HdrCommunityBundle([string]$Source) {
    $newFiles=@('HdrAutoEnabled.ico','HdrAutoExit.ico','HdrEnabledPaused.ico','HdrAutoIdle.ico','HdrApps.community.txt','HdrProfiles.ps1','HdrStartup.ps1','ProfilesUi.cs','ProcessGridTheme.cs','HdrLocation.cs')
    $missing=@($newFiles | Where-Object { -not (Test-Path -LiteralPath (Join-Path $Source $_) -PathType Leaf) })
    if (-not $missing.Count) { return }
    # Older updaters stage only their known runtime files. Recover new modules
    # from their already-downloaded release archive, without a network call.
    $parent = Split-Path $Source
    if ((Split-Path $Source -Leaf) -ne 'Package' -or (Split-Path $parent -Leaf) -notmatch '^hdr-update-[a-f0-9]{32}$') {
        throw ('Package file missing: '+($missing -join ', '))
    }
    $stage = Join-Path $parent ('CommunityBundle-' + [Guid]::NewGuid().ToString('N'))
    try {
        $version = [IO.File]::ReadAllText((Join-Path $Source 'VERSION')).Trim()
        Expand-HdrUpdate (Join-Path $parent 'update.zip') $stage $version
        # Only recover data belonging to the exact staged installer/runtime.
        foreach ($name in @('Setup.ps1','HdrTray.ps1','Update-HdrApp.ps1')) {
            if ((Get-FileHash -LiteralPath (Join-Path $Source $name)).Hash -ne (Get-FileHash -LiteralPath (Join-Path $stage $name)).Hash) {
                throw 'The release archive does not match the staged update.'
            }
        }
        foreach ($name in $missing) { Copy-Item -LiteralPath (Join-Path $stage $name) -Destination $Source -ErrorAction Stop }
    } finally {
        $full = [IO.Path]::GetFullPath($stage)
        if ([IO.Path]::GetDirectoryName($full) -eq [IO.Path]::GetFullPath($parent) -and
            [IO.Path]::GetFileName($full) -match '^CommunityBundle-[a-f0-9]{32}$' -and (Test-Path -LiteralPath $full)) {
            Remove-Item -LiteralPath $full -Recurse -Force
        }
    }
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
