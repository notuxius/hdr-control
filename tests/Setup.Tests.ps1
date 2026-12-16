# Exercise the actual setup staging and rollback without changing the installed app.
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot
. (Join-Path $repo 'Setup.ps1') -FunctionsOnly
function Assert($Condition,[string]$Message) { if (-not $Condition) { throw $Message } }
function Reject([scriptblock]$Action,[string]$Message) {
    try { & $Action } catch { return }
    throw $Message
}

$temp = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')
$root = Join-Path $temp ('hdr-setup-tests-' + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $root
try {
    $previous = Join-Path $root 'Previous'
    $next = Join-Path $root 'Current'
    $userState = Join-Path $root 'LocalState'
    $sid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    $null = New-Item -ItemType Directory -Path $previous
    New-HdrProtectedDirectory $next
    New-HdrProtectedDirectory $userState $sid
    & {
        function Get-Acl { throw 'The PowerShell security module could not be loaded.' }
        Assert-HdrProtectedPath $next
        Reject { Assert-HdrProtectedPath $userState } 'User-writable app code must remain forbidden'
        $custom = Join-Path $root 'Custom Folder\HDR Control'
        Assert ((Get-HdrInstallPath ($custom + '\')) -eq $custom) 'A custom install path with spaces was not normalized'
        Assert-HdrDestination $custom $next
        Assert-HdrDestination $previous $next
        Reject { Assert-HdrDestination (Join-Path $next 'Nested') $next } 'Setup allowed installing inside the previous app'
        Reject { Get-HdrInstallPath $stateDir } 'Setup allowed overwriting user data'
        Reject { Get-HdrInstallPath (Join-Path $backupRoot 'new') } 'Setup allowed installing inside backups'
        Reject { Get-HdrInstallPath ([IO.Path]::GetPathRoot($root)) } 'Setup allowed installing into a drive root'
        Reject { Get-HdrInstallPath '..\app' } 'Setup allowed a relative installation path'
    }
    [IO.File]::WriteAllText((Join-Path $previous 'HdrApps.custom.txt'),'custom apps')
    [IO.File]::WriteAllText((Join-Path $previous 'HdrProfiles.json'),'saved profiles')
    [IO.File]::WriteAllText((Join-Path $previous 'Setup.ps1'),'previous setup')
    Reject { Assert-HdrDestination $previous $next } 'Setup accepted an unrelated nonempty folder'
    Assert-HdrDestination $previous $previous
    $null = New-Item -ItemType Directory -Path (Join-Path $previous 'backups')
    [IO.File]::WriteAllText((Join-Path $previous 'backups\shell.nss'),'old config')
    $moves = [Collections.Generic.List[object]]::new()
    Move-HdrSetupData $previous $userState $moves
    Assert ([IO.File]::ReadAllText((Join-Path $userState 'HdrApps.custom.txt')) -eq 'custom apps') 'Legacy custom apps were not migrated to the user directory'
    Assert ([IO.File]::ReadAllText((Join-Path $previous 'backups\shell.nss')) -eq 'old config') 'Legacy backups must remain available for archival'
    Assert ([IO.File]::Exists((Join-Path $previous 'Setup.ps1'))) 'The prior runtime must remain available for rollback'
    $stateAcl = [IO.Directory]::GetAccessControl($userState)
    Assert ($stateAcl.GetAccessRules($true,$true,[Security.Principal.SecurityIdentifier]).IdentityReference.Value -contains $sid) 'The signed-in user must be able to write state'
    Restore-HdrSetupData $moves
    Assert ([IO.File]::ReadAllText((Join-Path $previous 'HdrProfiles.json')) -eq 'saved profiles') 'Rollback did not return profiles to the legacy install'
    Assert ([IO.File]::ReadAllText((Join-Path $previous 'backups\shell.nss')) -eq 'old config') 'Rollback did not return legacy backups'

    $priorLayout = Join-Path $root 'PriorSharedLayout'
    New-HdrProtectedDirectory $priorLayout
    $priorState = Join-Path $priorLayout 'state'
    New-HdrProtectedDirectory $priorState $sid
    [IO.File]::WriteAllText((Join-Path $priorState 'HdrProfiles.json'),'older profiles')
    [IO.File]::WriteAllText((Join-Path $priorState 'HdrDiagnostics.log'),'diagnostics')
    [IO.File]::WriteAllText((Join-Path $userState 'HdrProfiles.json'),'current profiles')
    $moves.Clear()
    Move-HdrSetupData $priorLayout $userState $moves
    Assert ([IO.File]::ReadAllText((Join-Path $userState 'HdrProfiles.json')) -eq 'current profiles') 'Migration overwrote local profiles'
    Assert ([IO.File]::ReadAllText((Join-Path $priorState 'HdrProfiles.json')) -eq 'older profiles') 'Conflicting legacy profiles must remain available for archival'
    Assert ([IO.File]::ReadAllText((Join-Path $userState 'HdrDiagnostics.log')) -eq 'diagnostics') 'Diagnostics were not migrated from shared state'

    $config = Join-Path $root 'shell.nss'
    $original = [Text.Encoding]::UTF8.GetBytes('original config')
    $changed = [Text.Encoding]::UTF8.GetBytes('changed config')
    Write-HdrSetupFile $config $original
    $file = Save-HdrSetupFile $config $root
    Write-HdrSetupFile $config $changed
    Assert ([IO.File]::ReadAllText($config) -eq 'changed config') 'Atomic file replacement did not apply new content'
    Restore-HdrSetupFile $file
    Assert ([IO.File]::ReadAllText($config) -eq 'original config') 'Rollback did not restore integration bytes'

    $startMenuLink = Join-Path $root 'HDR Control.lnk'
    $shortcutShell = New-Object -ComObject WScript.Shell
    $link = $shortcutShell.CreateShortcut($startMenuLink)
    $link.TargetPath = $scriptHost
    foreach ($location in $installLocations) {
        $link.Arguments = '//NoLogo "{0}"' -f (Join-Path $location 'Start-Tray.vbs')
        $link.Save()
        Assert (Test-HdrStartMenuShortcut $startMenuLink) 'Setup must migrate both previous Start menu targets'
    }
    $link.Arguments = '//NoLogo unrelated.vbs'
    $link.Save()
    Assert (-not (Test-HdrStartMenuShortcut $startMenuLink)) 'Setup must protect unrelated shortcuts'
    Write-HdrLaunchShortcut $startMenuLink
    Set-HdrShortcutNotificationIdentity $startMenuLink
    $link = $shortcutShell.CreateShortcut($startMenuLink)
    Assert (Test-HdrStartMenuShortcut $startMenuLink) 'Setup must recognize the replacement Start menu shortcut'
    Assert ($link.IconLocation -eq ',0') 'The Start menu shortcut must use the executable icon'
    $folder = (New-Object -ComObject Shell.Application).NameSpace($root)
    Assert ($folder.ParseName('HDR Control.lnk').ExtendedProperty('System.AppUserModel.ID') -eq 'Notuxius.HdrControl') 'The Start menu shortcut must retain its notification identity'
    & {
        $hdrStartupLink = $startMenuLink
        $hdrProgramDirectory = $next
        Assert (Test-HdrStartupShortcut) 'Setup must recognize the old logon shortcut during relocation'
        Set-HdrStartupEnabled $true -Refresh
        $moved = $shortcutShell.CreateShortcut($startMenuLink)
        Assert ($moved.TargetPath -eq (Join-Path $next 'HDR Control.exe') -and $moved.WorkingDirectory -eq $next) 'The new shortcut must use the chosen folder'
    }

    $registry = 'HKCU:\Software\HdrSetup.Tests-' + [guid]::NewGuid().ToString('N')
    try {
        $null = New-Item -Path ($registry + '\command') -Force
        & {
            $hdrUninstallKey = $registry
            Set-ItemProperty -LiteralPath $registry -Name Owner -Value $owner
            Set-ItemProperty -LiteralPath $registry -Name InstallLocation -Value $next
            Assert ((Get-HdrProgramDirectory) -eq $next) 'Updates must reuse the registered install folder'
        }
        Set-Item -LiteralPath ($registry + '\command') -Value 'original command'
        $key = Save-HdrSetupRegistry $registry $root
        Set-Item -LiteralPath ($registry + '\command') -Value 'modified command'
        Restore-HdrSetupRegistry $key
        Assert ((Get-Item -LiteralPath ($registry + '\command')).GetValue('') -eq 'original command') 'Rollback did not restore the registry tree'
    } finally {
        if (Test-Path -LiteralPath $registry) { Remove-Item -LiteralPath $registry -Recurse }
    }

    foreach ($number in 1..4) {
        $snapshot = Join-Path (Join-Path $next 'backups') (Get-HdrRuntimeSnapshotName)
        [void][IO.Directory]::CreateDirectory($snapshot)
        [IO.File]::WriteAllText((Join-Path $snapshot 'VERSION'),[string]$number)
    }
    Remove-HdrOldRuntimeSnapshots $next @('VERSION')
    Assert (@(Get-ChildItem -LiteralPath (Join-Path $next 'backups') -Directory).Count -eq 3) 'Snapshot retention did not keep the latest three backups'

    & {
        $hasShell = $true
        $rejectShell = $false
        $shellIds = [Collections.Generic.Queue[int]]::new()
        $shellIds.Enqueue(10)
        $shellIds.Enqueue(20)
        function Get-HdrShellProcessId { $shellIds.Dequeue() }
        function Assert-HdrProtectedPath {
            if ($rejectShell) { throw 'The Nilesoft executable is unavailable.' }
        }
        function Start-Process {
            $process = [pscustomobject]@{HasExited=$true; ExitCode=1}
            $process | Add-Member ScriptMethod Dispose {}
            $process
        }
        $messages = @(Refresh-Shell 3>&1)
        Assert ($messages -contains 'Explorer restarted and the desktop menu can reload.') 'A new Explorer process must count as a successful refresh'

        $rejectShell = $true
        $messages = @(Refresh-Shell 3>&1)
        Assert ($messages[0] -is [Management.Automation.WarningRecord]) 'An unavailable optional refresh must only warn'

        $NoRestart = $true
        Assert (-not @(Refresh-Shell 3>&1).Count) 'NoRestart must skip the Nilesoft refresh'
    }
    'PASS: protected code and writable state, legacy migration, Start menu shortcut, file and registry rollback, snapshot retention, and optional Explorer refresh.'
} finally {
    $full = [IO.Path]::GetFullPath($root)
    if ([IO.Path]::GetDirectoryName($full) -ne $temp -or [IO.Path]::GetFileName($full) -cnotmatch '^hdr-setup-tests-[a-f0-9]{32}$') {
        throw 'Invalid test cleanup path.'
    }
    Remove-Item -LiteralPath $full -Recurse -Force
}
