# Install for the signed-in user. Nilesoft Shell integration is optional.
[CmdletBinding()]
param(
    [ValidateSet('Install','Uninstall')][string]$Action = 'Install',
    [string]$NilesoftPath = "$env:SystemRoot\nilesoft",
    [string]$InstallDir,
    [switch]$NoRestart,
    [ValidatePattern('^[0-9]+\.[0-9]+\.[0-9]+$')][string]$UpdateVersion,
    [switch]$RequireUpgrade,
    [switch]$FunctionsOnly
)
$ErrorActionPreference = 'Stop'
# An installer launched from PowerShell 7 can inherit modules incompatible with Windows PowerShell.
if (-not $FunctionsOnly) { $env:PSModulePath = "$PSHOME\Modules" }
. (Join-Path $PSScriptRoot 'HdrStartup.ps1')
$currentDir = $hdrProgramDirectory
$dataDir = $hdrSharedDirectory
$legacyStateDir = Join-Path $dataDir 'state'
$stateDir = $hdrStateDirectory
$localAppData = Split-Path $stateDir
$backupRoot = Join-Path $env:ProgramData 'HDR Control'
$backupDir = Join-Path $backupRoot 'backups'
$installLocations = @($currentDir,$dataDir)
$shortcutPath = Join-Path ([Environment]::GetFolderPath('Programs')) 'HDR Control.lnk'
$legacyShortcutPath = Join-Path ([Environment]::GetFolderPath('Programs')) 'HDR Context Menu.lnk'
$scriptHost = Join-Path $env:SystemRoot 'System32\wscript.exe'
$menuKey = 'HKCU:\Software\Classes\DesktopBackground\Shell\HdrToggle.LocalScript'
$oldKey = 'HKCU:\Software\Classes\DesktopBackground\Shell\HdrSdrToggle.LocalScript'
$owner = 'HdrSdrMenu.LocalScript.v1'
$aboutProtocol = 'HKCU:\Software\Classes\notuxius-hdr-control'
$uninstallKey = $hdrUninstallKey
$preferencesKey = 'HKCU:\Software\HdrContextMenu'
$importLine = "import 'imports/hdr-context-menu.nss'"
$utf8 = New-Object Text.UTF8Encoding($true)
$powershell = Join-Path $PSHOME 'powershell.exe'
function Test-HdrStartMenuShortcut([string]$Path) {
    if (-not [IO.File]::Exists($Path)) { return $false }
    $link = (New-Object -ComObject WScript.Shell).CreateShortcut($Path)
    if ($link.TargetPath -eq $hdrRegisteredTarget) { return $link.Arguments -eq $hdrLaunchArguments }
    $oldArguments = $installLocations | ForEach-Object { '//NoLogo "{0}"' -f (Join-Path $_ 'Start-Tray.vbs') }
    return $link.TargetPath -eq $scriptHost -and $link.Arguments -in $oldArguments
}

function Set-HdrShortcutNotificationIdentity([string]$Path) {
    if (-not ('LocalHdrMenu.ShortcutIdentity' -as [type])) {
        Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace LocalHdrMenu {
    public static class ShortcutIdentity {
        [StructLayout(LayoutKind.Sequential)]
        private struct PropertyKey {
            public Guid Format;
            public uint Id;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Vector {
            public uint Count;
            public IntPtr Data;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct PropertyValue {
            [FieldOffset(0)] public ushort Type;
            [FieldOffset(8)] public IntPtr Text;
            [FieldOffset(8)] private Vector storage;
        }

        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPropertyStore {
            void GetCount(out uint count);
            void GetAt(uint index, out PropertyKey key);
            void GetValue(ref PropertyKey key, out PropertyValue value);
            void SetValue(ref PropertyKey key, ref PropertyValue value);
            void Commit();
        }

        public static void Set(string path, string appId) {
            var shellLink = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("00021401-0000-0000-C000-000000000046")));
            var value = new PropertyValue { Type = (ushort)VarEnum.VT_LPWSTR, Text = Marshal.StringToCoTaskMemUni(appId) };
            try {
                var file = (IPersistFile)shellLink;
                file.Load(path, 2);
                var key = new PropertyKey { Format = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), Id = 5 };
                ((IPropertyStore)shellLink).SetValue(ref key, ref value);
                file.Save(path, true);
            } finally {
                Marshal.FreeCoTaskMem(value.Text);
                Marshal.FinalReleaseComObject(shellLink);
            }
        }
    }
}
'@
    }
    [LocalHdrMenu.ShortcutIdentity]::Set($Path,'Notuxius.HdrControl')
}
function Get-HdrPath([string]$Path) {
    $item = Get-Item -LiteralPath $Path -Force -ErrorAction SilentlyContinue
    if ($item -and ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw "Setup cannot use a link at $Path." }
    return $item
}

function New-HdrProtectedDirectory([string]$Path, [string]$WriterSid) {
    $acl = [Security.AccessControl.DirectorySecurity]::new()
    # Only the state directory grants the signed-in account Modify access.
    $writer = if ($WriterSid) { "(A;OICI;0x1301bf;;;$WriterSid)" } else { '' }
    $acl.SetSecurityDescriptorSddlForm('O:BAG:BAD:P(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;OICI;0x1200a9;;;BU)' + $writer)
    if (Get-HdrPath $Path) { throw "Setup staging directory already exists at $Path." }
    [void][IO.Directory]::CreateDirectory($Path,$acl)
}

function Get-HdrShellProcessId {
    if (-not ('LocalHdrMenu.SetupDesktop' -as [type])) {
        Add-Type -Namespace LocalHdrMenu -Name SetupDesktop -MemberDefinition @'
[DllImport("user32.dll")] public static extern IntPtr GetShellWindow();
[DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
'@
    }
    $window = [LocalHdrMenu.SetupDesktop]::GetShellWindow()
    $shellProcessId = [uint32]0
    [void][LocalHdrMenu.SetupDesktop]::GetWindowThreadProcessId($window,[ref]$shellProcessId)
    return $shellProcessId
}

function Assert-HdrInteractiveUser([Security.Principal.SecurityIdentifier]$Sid, [int]$Session) {
    if ($Session -ne 0) {
        $shellProcessId = Get-HdrShellProcessId
        if ($shellProcessId) {
            $shell = Get-CimInstance Win32_Process -Filter "ProcessId=$shellProcessId AND SessionId=$Session"
            if (-not $shell) { throw 'The Windows shell closed during setup. Open Explorer and retry.' }
            $account = Invoke-CimMethod -InputObject $shell -MethodName GetOwnerSid
            if ($account.ReturnValue -eq 0 -and $account.Sid -eq $Sid.Value) { return }
        }
    }
    throw 'Run HDR Control Setup as the administrator account signed in to Windows. Start Windows Explorer first. Setup cannot use a different account or run as SYSTEM.'
}

function Move-HdrSetupItem([string]$Source, [string]$Destination, $Moves) {
    $item = Get-HdrPath $Source
    if (-not $item) { return }
    if ($item.PSIsContainer) { [IO.Directory]::Move($Source,$Destination) }
    else { [IO.File]::Move($Source,$Destination) }
    if ($null -ne $Moves) { $Moves.Add(@($Source,$Destination)) }
}

function Move-HdrSetupData([string]$Previous, [string]$Destination, $Moves) {
    $source = $Previous
    $oldState = Get-HdrPath (Join-Path $Previous 'state')
    if ($oldState) {
        Assert-HdrProtectedPath $Previous
        $source = $oldState.FullName
    }
    foreach ($name in 'HdrApps.custom.txt','HdrApps.detected.json','HdrApps.community.cache.txt','HdrProfiles.json','HdrDiagnostics.log','HdrDiagnostics.log.previous') {
        $file = Get-HdrPath (Join-Path $source $name)
        $target = Join-Path $Destination $name
        if ($file -and -not $file.PSIsContainer -and -not (Get-HdrPath $target)) {
            Move-HdrSetupItem $file.FullName $target $Moves
        }
    }
}

function Restore-HdrSetupData($Moves) {
    for ($index = $Moves.Count - 1; $index -ge 0; $index--) {
        $source,$destination = $Moves[$index]
        Move-HdrSetupItem $destination $source
    }
}

function Write-HdrSetupFile([string]$Path, [byte[]]$Content) {
    $file = Get-HdrPath $Path
    $pending = Join-Path ([IO.Path]::GetDirectoryName($Path)) ('.hdr-' + [guid]::NewGuid().ToString('N'))
    try {
        $stream = [IO.File]::Open($pending,[IO.FileMode]::CreateNew)
        try { $stream.Write($Content,0,$Content.Length) } finally { $stream.Dispose() }
        if ($file) { [IO.File]::Replace($pending,$Path,[NullString]::Value) }
        else { [IO.File]::Move($pending,$Path) }
    } finally { [IO.File]::Delete($pending) }
}

function Save-HdrSetupRegistry([string]$Path, [string]$Directory) {
    $backup = Join-Path $Directory ([guid]::NewGuid().ToString('N') + '.reg')
    if (Test-Path -LiteralPath $Path) {
        & (Join-Path $env:SystemRoot 'System32\reg.exe') export ($Path.Replace(':\','\')) $backup /y | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "Could not save $Path before setup." }
    }
    return @{ Path=$Path; Backup=$backup }
}

function Restore-HdrSetupRegistry($Snapshot) {
    if (Test-Path -LiteralPath $Snapshot.Path) { Remove-Item -LiteralPath $Snapshot.Path -Recurse -Force }
    if ([IO.File]::Exists($Snapshot.Backup)) {
        & (Join-Path $env:SystemRoot 'System32\reg.exe') import $Snapshot.Backup | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "Could not restore $($Snapshot.Path)." }
    }
}

function Get-HdrRuntimeSnapshotName {
    return 'runtime-' + [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffffffZ',[Globalization.CultureInfo]::InvariantCulture) + '-' + [Guid]::NewGuid().ToString('N')
}

function Save-HdrPreviousRuntime([string]$Previous,[string]$BackupDirectory) {
    if (-not (Get-HdrPath $Previous)) { return }
    $snapshot = Join-Path $BackupDirectory (Get-HdrRuntimeSnapshotName)
    if ([IO.Path]::GetPathRoot($Previous) -eq [IO.Path]::GetPathRoot($snapshot)) {
        Move-HdrSetupItem $Previous $snapshot
    } else {
        if (Get-ChildItem -LiteralPath $Previous -Recurse -Force | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint }) {
            throw "A previous runtime folder contains a link at $Previous."
        }
        Copy-Item -LiteralPath $Previous -Destination $snapshot -Recurse
    }
}

function Remove-HdrSetupStaging([string]$Directory,[string]$Parent) {
    $target = [IO.Path]::GetFullPath($Directory)
    if ([IO.Path]::GetDirectoryName($target).TrimEnd('\') -ne [IO.Path]::GetFullPath($Parent).TrimEnd('\') -or
        [IO.Path]::GetFileName($target) -cnotmatch '^HdrSdrMenu-setup-[a-f0-9]{32}$') {
        throw 'The setup staging path is outside its expected location.'
    }
    [void](Get-HdrPath $target)
    if (Get-ChildItem -LiteralPath $target -Recurse -Force | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint }) {
        throw 'Setup staging contains a link.'
    }
    Remove-Item -LiteralPath $target -Recurse -Force
}

function Remove-HdrOldRuntimeSnapshots([string]$Directory,[string[]]$Files) {
    $path = Join-Path $Directory 'backups'
    if (-not [IO.Directory]::Exists($path) -or ([IO.File]::GetAttributes($path) -band [IO.FileAttributes]::ReparsePoint)) { return }
    $snapshots = Get-ChildItem -LiteralPath $path -Directory | Where-Object {
        $_.Name -cmatch '^runtime-[0-9]{8}T[0-9]{13}Z-[a-f0-9]{32}$' -and -not ($_.Attributes -band [IO.FileAttributes]::ReparsePoint)
    } | Sort-Object Name -Descending
    foreach ($snapshot in @($snapshots | Select-Object -Skip 3)) {
        $entries = @(Get-ChildItem -LiteralPath $snapshot.FullName -Force)
        if ($entries | Where-Object { $_.PSIsContainer -or $_.Name -notin $Files -or ($_.Attributes -band [IO.FileAttributes]::ReparsePoint) }) { continue }
        foreach ($entry in $entries) { [IO.File]::Delete($entry.FullName) }
        [IO.Directory]::Delete($snapshot.FullName)
    }
}
function Get-HdrHelperProcess {
    $locations = ($installLocations | ForEach-Object { [regex]::Escape($_) }) -join '|'
    $runtimePattern = '(?i)-File\s+"(?:' + $locations + ')\\HdrSdrMenu\.ps1"\s+-Action\s+Watch(?:\s|$)'
    $launcherPattern = '(?i)"(?:' + $locations + ')\\Toggle-HdrSdr\.vbs"\s+(?:Watch|Startup)(?:\s|$)'
    $locationReaders = $installLocations | ForEach-Object { Join-Path $_ 'HDR Control.exe' }
    Get-CimInstance Win32_Process -Filter "SessionId=$session" | Where-Object {
        ($_.Name -eq 'powershell.exe' -and $_.CommandLine -match $runtimePattern) -or
        ($_.Name -eq 'wscript.exe' -and $_.CommandLine -match $launcherPattern) -or
        ($_.Name -eq 'HDR Control.exe' -and $_.ExecutablePath -in $locationReaders)
    }
}

function Stop-HdrHelper {
    if (Get-ScheduledTask -TaskName $taskName -TaskPath '\' -ErrorAction SilentlyContinue) {
        Stop-ScheduledTask -TaskName $taskName -TaskPath '\'
    }
    $deadline = [DateTime]::UtcNow.AddSeconds(5)
    do {
        $helpers = @(Get-HdrHelperProcess)
        if (-not $helpers.Count) { return }
        foreach ($helper in $helpers) { Stop-Process -Id $helper.ProcessId -Force -ErrorAction SilentlyContinue }
        Start-Sleep -Milliseconds 100
    } while ([DateTime]::UtcNow -lt $deadline)
    throw 'The previous HDR Control helper did not exit. Close it from the tray and retry.'
}

function Start-HdrSetupTray([string]$Reason) {
    $nonce = [guid]::NewGuid().ToString('N')
    $name = 'Local\HdrSdrMenu.Setup.' + $nonce
    $created = $false
    $ready = [Threading.EventWaitHandle]::new($false,'AutoReset',$name,[ref]$created)
    try {
        if (-not $created) { throw 'Could not create the tray startup signal.' }
        [void]$scheduler.GetFolder('\').GetTask($taskName).Run($Reason + ':' + $nonce)
        if (-not $ready.WaitOne(20000) -or -not (Get-HdrHelperProcess | Where-Object Name -eq 'powershell.exe')) {
            throw 'The tray did not become ready within 20 seconds. Check the HDR Control setup log and state\HdrDiagnostics.log.'
        }
    } finally { $ready.Dispose() }
}

function Assert-HdrProtectedPath([string]$Path, [switch]$DriveRoot) {
    $item = Get-HdrPath $Path
    if (-not $item) { throw "Setup cannot find $Path." }
    $acl = $item.GetAccessControl()
    $trusted = 'S-1-5-18','S-1-5-32-544','S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464'
    $write = [Security.AccessControl.FileSystemRights]'Write,Delete,DeleteSubdirectoriesAndFiles,ChangePermissions,TakeOwnership'
    # Standard volume roots allow creating folders, but must not allow replacing protected children.
    if ($DriveRoot) { $write = [Security.AccessControl.FileSystemRights]'DeleteSubdirectoriesAndFiles,ChangePermissions,TakeOwnership' }
    $writers = $acl.GetAccessRules($true,$true,[Security.Principal.SecurityIdentifier]) | Where-Object {
        $_.AccessControlType -eq 'Allow' -and -not ($_.PropagationFlags -band 'InheritOnly') -and
        ($_.FileSystemRights -band $write) -and $_.IdentityReference.Value -notin $trusted
    }
    if ($acl.GetOwner([Security.Principal.SecurityIdentifier]).Value -notin $trusted -or $writers) {
        throw "Setup requires an administrator-protected path at $Path."
    }
}

function Get-HdrInstallPath([string]$Path) {
    if ($Path -notmatch '^[A-Z]:\\[^\\]' -or $Path.Substring(3) -match '[:*?"<>|%]|[. ](\\|$)') {
        throw 'Choose a dedicated folder on a local drive, such as D:\HDR Control.'
    }
    $full = [IO.Path]::GetFullPath($Path).TrimEnd('\')
    $drive = [IO.DriveInfo]::new([IO.Path]::GetPathRoot($full))
    if ($drive.DriveType -ne 'Fixed' -or $drive.DriveFormat -notin 'NTFS','ReFS') {
        throw 'Choose a folder on a local NTFS or ReFS drive.'
    }
    foreach ($reserved in $stateDir,$dataDir,$backupRoot) {
        if ($full -eq $reserved -or $full.StartsWith($reserved + '\','OrdinalIgnoreCase')) {
            throw "Choose a folder outside the HDR Control data directory at $reserved."
        }
    }
    return $full
}

function Initialize-HdrProgramParent([string]$Path) {
    $parent = [IO.Path]::GetDirectoryName($Path)
    if (-not $parent) {
        Assert-HdrProtectedPath $Path -DriveRoot
        return
    }
    Initialize-HdrProgramParent $parent
    if (-not (Get-HdrPath $Path)) { New-HdrProtectedDirectory $Path }
    Assert-HdrProtectedPath $Path
}

function Assert-HdrDestination([string]$Path, [string]$Previous) {
    if ($Previous -and $Path -eq $Previous) { return }
    if ($Previous -and $Path.StartsWith($Previous + '\','OrdinalIgnoreCase')) {
        throw 'Choose a destination outside the current HDR Control installation.'
    }
    Assert-HdrNoAncestorLinks $Path
    $item = Get-HdrPath $Path
    if ($item -and (-not $item.PSIsContainer -or (Get-ChildItem -LiteralPath $Path -Force | Select-Object -First 1))) {
        throw "The destination already contains files. Choose a new or empty folder instead of $Path."
    }
}

function Assert-HdrNoAncestorLinks([string]$Path) {
    $parent = [IO.Path]::GetDirectoryName($Path)
    while ($parent) {
        [void](Get-HdrPath $parent)
        $parent = [IO.Path]::GetDirectoryName($parent)
    }
}

function Refresh-Shell {
    if (-not $hasShell -or $NoRestart) { return }
    $restart = $null
    try {
        $shellExe = Join-Path $NilesoftPath 'shell.exe'
        Assert-HdrProtectedPath $shellExe
        $previousShell = Get-HdrShellProcessId
        if (-not $previousShell) { throw 'The current Explorer process could not be located.' }
        Write-Output 'Refreshing the Nilesoft desktop menu.'
        $restart = Start-Process -FilePath $shellExe -ArgumentList '-restart','-silent' -WindowStyle Hidden -PassThru
        $deadline = [Diagnostics.Stopwatch]::StartNew()
        do {
            $currentShell = Get-HdrShellProcessId
            if ($currentShell -and $currentShell -ne $previousShell) {
                Write-Output 'Explorer restarted and the desktop menu can reload.'
                return
            }
            Start-Sleep -Milliseconds 200
        } while ($deadline.Elapsed.TotalSeconds -lt 15)
        $detail = if ($restart.HasExited -and $null -ne $restart.ExitCode) { " Nilesoft exit code: $($restart.ExitCode)." } else { '' }
        throw ('A new Explorer process was not detected within 15 seconds.' + $detail)
    } catch {
        Write-Warning ('The Nilesoft desktop menu may need an Explorer restart. ' + $_.Exception.Message)
    } finally {
        if ($null -ne $restart) { $restart.Dispose() }
    }
}

function Save-HdrSetupFile([string]$Path, [string]$Directory) {
    $item = Get-HdrPath $Path
    $backup = Join-Path $Directory ([guid]::NewGuid().ToString('N'))
    if ($item) {
        if ($item.PSIsContainer) { throw "Setup expected a file at $Path." }
        [IO.File]::Copy($Path,$backup)
    }
    return @{ Path=$Path; Backup=$backup }
}

function Restore-HdrSetupFile($Snapshot) {
    if ([IO.File]::Exists($Snapshot.Backup)) {
        Write-HdrSetupFile $Snapshot.Path ([IO.File]::ReadAllBytes($Snapshot.Backup))
    } elseif (Get-HdrPath $Snapshot.Path) {
        [IO.File]::Delete($Snapshot.Path)
    }
}

function Write-HdrShellConfig([string]$Path,[string]$Text) {
    if ([IO.File]::Exists($Path)) {
        Initialize-HdrBackups
        $name = (Get-Date -Format 'yyyyMMdd-HHmmss-fff') + '-' + [IO.Path]::GetFileName($Path)
        [IO.File]::Copy($Path,(Join-Path $backupDir $name))
    }
    Write-HdrSetupFile $Path ($utf8.GetPreamble() + $utf8.GetBytes($Text))
}

function Initialize-HdrBackups {
    if (-not (Get-HdrPath $backupRoot)) { New-HdrProtectedDirectory $backupRoot }
    Assert-HdrProtectedPath $backupRoot
    [void][IO.Directory]::CreateDirectory($backupDir)
    Assert-HdrProtectedPath $backupDir
}

function Set-HdrUninstallEntry {
    $command = '"{0}" -NoProfile -NonInteractive -STA -ExecutionPolicy Bypass -WindowStyle Hidden -File "{1}" -Action Uninstall -NilesoftPath "{2}"' -f $powershell,(Join-Path $installDir 'Setup.ps1'),$NilesoftPath
    $values = @{
        DisplayName='HDR Control'; DisplayVersion=$packageVersion.ToString(); Publisher='notuxius'
        DisplayIcon=(Join-Path $installDir 'HdrEnabled.ico'); InstallLocation=$installDir
        UninstallString=$command; QuietUninstallString=($command + ' -NoRestart')
        URLInfoAbout='https://github.com/notuxius/hdr-control'; Owner=$owner; OwnerSid=$identity.User.Value
        NilesoftPath=$NilesoftPath
    }
    New-Item -Path $uninstallKey -Force | Out-Null
    foreach ($value in $values.GetEnumerator()) {
        New-ItemProperty -LiteralPath $uninstallKey -Name $value.Key -Value $value.Value -PropertyType String -Force | Out-Null
    }
    foreach ($flag in 'NoModify','NoRepair') {
        New-ItemProperty -LiteralPath $uninstallKey -Name $flag -Value 1 -PropertyType DWord -Force | Out-Null
    }
    New-ItemProperty -LiteralPath $uninstallKey -Name LegacyBridge -Value ([int]$legacyBridge) -PropertyType DWord -Force | Out-Null
}

if ($FunctionsOnly) { return }

$NilesoftPath = [IO.Path]::GetFullPath($NilesoftPath)
$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$session = [Diagnostics.Process]::GetCurrentProcess().SessionId
if (-not ([Security.Principal.WindowsPrincipal]::new($identity)).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    $arguments = '-NoProfile -NonInteractive -STA -ExecutionPolicy Bypass -File "{0}" -Action {1} -NilesoftPath "{2}"' -f $PSCommandPath,$Action,$NilesoftPath
    if ($InstallDir) { $arguments += ' -InstallDir "{0}"' -f (Get-HdrInstallPath $InstallDir) }
    if ($UpdateVersion) { $arguments += ' -UpdateVersion ' + $UpdateVersion }
    if ($RequireUpgrade) { $arguments += ' -RequireUpgrade' }
    if ($NoRestart) { $arguments += ' -NoRestart' }
    $elevated = Start-Process $powershell -Verb RunAs -ArgumentList $arguments -WindowStyle Hidden -Wait -PassThru
    exit $elevated.ExitCode
}

$taskName = 'HdrSdrMenu-Label-' + ($identity.Name -split '\\')[-1]
$taskFormat = '//NoLogo "{0}" Startup "$(Arg0)"'
$knownTaskArguments = $installLocations | ForEach-Object { $taskFormat -f (Join-Path $_ 'Toggle-HdrSdr.vbs') }
$startupDirectory = [Environment]::GetFolderPath('Startup')
$startupShortcut = Join-Path $startupDirectory 'HDR Control.lnk'
$transactionName = 'HdrSdrMenu-setup-' + [guid]::NewGuid().ToString('N')
$dataTransaction = Join-Path $env:ProgramData $transactionName
$stateTransaction = Join-Path $localAppData $transactionName
$legacyPrevious = Join-Path $dataTransaction 'Previous'
$bridgeFiles = 'VERSION','Start-Tray.vbs','Toggle-HdrSdr.vbs'
$moves = [Collections.Generic.List[object]]::new()
$lock = [Threading.Mutex]::new($false,'Global\HdrSdrMenu.Setup')
$locked = $false
$hasTransaction = $false
$hasOldTransaction = $false
$hasDataTransaction = $false
$hasStateTransaction = $false
$dataCreated = $false
$stateCreated = $false
$stopped = $false
$activated = $false
$integrationStarted = $false
$taskChanged = $false
$preserveTransaction = $false
try {
    Write-Output 'Checking setup requirements and signed-in account.'
    Assert-HdrInteractiveUser $identity.User $session
    try { $locked = $lock.WaitOne(0) } catch [Threading.AbandonedMutexException] { $locked = $true }
    if (-not $locked) { throw 'Another HDR Control installation is in progress.' }
    [void](Get-HdrPath $env:ProgramData)
    $existingEntry = Get-ItemProperty -LiteralPath $uninstallKey -ErrorAction SilentlyContinue
    if ($existingEntry -and ($existingEntry.Owner -ne $owner -or $existingEntry.OwnerSid -ne $identity.User.Value)) {
        throw 'This HDR Control installation belongs to a different Windows account.'
    }
    if ($existingEntry -and $existingEntry.InstallLocation -ne $currentDir) {
        throw 'The installation folder changed while setup was starting. Run setup again.'
    }
    if (-not $InstallDir) { $InstallDir = $currentDir }
    $installDir = Get-HdrInstallPath $InstallDir
    if (($Action -eq 'Uninstall' -or $UpdateVersion -or $RequireUpgrade) -and $installDir -ne $currentDir) {
        throw 'Uninstall and in-app updates must use the registered installation folder.'
    }
    $programFolder = if ($existingEntry) {
        [void](Get-HdrInstallPath $currentDir)
        Assert-HdrNoAncestorLinks $currentDir
        Get-HdrPath $currentDir
    }
    if ($programFolder) {
        if (-not $programFolder.PSIsContainer) { throw "Expected a program folder at $currentDir." }
        $oldParent = $programFolder.Parent.FullName
        Initialize-HdrProgramParent $oldParent
        Assert-HdrProtectedPath $currentDir
    }
    Assert-HdrDestination $installDir $existingEntry.InstallLocation
    $hdrProgramDirectory = $installDir
    $taskArguments = $taskFormat -f (Join-Path $installDir 'Toggle-HdrSdr.vbs')
    $programParent = [IO.Path]::GetDirectoryName($installDir)
    $transaction = Join-Path $programParent $transactionName
    $next = Join-Path $transaction 'Current'
    $previous = Join-Path $transaction 'Previous'
    $emptyDestination = Join-Path $transaction 'Empty'
    Assert-HdrNoAncestorLinks $stateDir
    $localState = Get-HdrPath $stateDir
    if ($localState -and -not $localState.PSIsContainer) { throw "Setup expected a data directory at $stateDir." }
    $dataFolder = Get-HdrPath $dataDir
    $savedState = Get-HdrPath $legacyStateDir
    $legacyRuntime = Get-HdrPath (Join-Path $dataDir 'HdrSdrMenu.ps1')
    $migrateData = $dataFolder -and ($legacyRuntime -or $savedState -or $existingEntry.LegacyBridge -ne 1 -or (Get-HdrPath (Join-Path $dataDir 'backups')))
    $legacyBridge = [bool]$legacyRuntime -or $existingEntry.LegacyBridge -eq 1
    $createBridge = $Action -eq 'Install' -and $legacyBridge -and ($migrateData -or -not $dataFolder)
    if ($dataFolder -and -not $migrateData) {
        Assert-HdrProtectedPath $dataDir
    }
    if (-not $PSBoundParameters.ContainsKey('NilesoftPath') -and $existingEntry.NilesoftPath) { $NilesoftPath = $existingEntry.NilesoftPath }
    $NilesoftPath = [IO.Path]::GetFullPath($NilesoftPath)
    $config = Join-Path $NilesoftPath 'shell.nss'
    $imports = Join-Path $NilesoftPath 'imports'
    $importFile = Join-Path $imports 'hdr-context-menu.nss'
    $modify = Join-Path $imports 'modify.nss'
    $hasShell = [IO.File]::Exists($config)
    if ($hasShell -and ($installDir.Contains("'") -or $env:SystemRoot.Contains("'"))) { throw 'Nilesoft cannot use program paths containing apostrophes.' }

    if ($UpdateVersion) {
        if ($Action -ne 'Install' -or $PSScriptRoot -ne $installDir -or -not $programFolder) {
            throw 'Use the installed HDR Control to request an in-app update.'
        }
        Assert-HdrProtectedPath $PSCommandPath
        Assert-HdrProtectedPath (Join-Path $installDir 'Update-HdrApp.ps1')
        . (Join-Path $PSScriptRoot 'Update-HdrApp.ps1') -FunctionsOnly
        $currentVersion = ConvertTo-HdrVersion ([IO.File]::ReadAllText((Join-Path $installDir 'VERSION')).Trim())
        if ((ConvertTo-HdrVersion $UpdateVersion) -le $currentVersion) { throw 'This update is not newer than the installed version.' }
        New-HdrProtectedDirectory $transaction
        $hasTransaction = $true
        $installer = Join-Path $transaction ('HDR-Control-' + $UpdateVersion + '-Setup.exe')
        Receive-HdrUpdate $UpdateVersion $installer
        # The installer runs Setup.ps1 in a separate process, where it takes the lock again.
        $lock.ReleaseMutex()
        $locked = $false
        Invoke-HdrUpdateInstaller $installer
        exit 0
    }

    $ownsMenu = (Test-Path -LiteralPath $menuKey) -and (Get-ItemProperty -LiteralPath $menuKey).Owner -eq $owner
    $ownsOldKey = (Test-Path -LiteralPath $oldKey) -and (Get-ItemProperty -LiteralPath $oldKey).Owner -eq $owner
    $ownsProtocol = (Test-Path -LiteralPath $aboutProtocol) -and (Get-ItemProperty -LiteralPath $aboutProtocol).Owner -eq $owner
    if ($Action -eq 'Install' -and ((Test-Path -LiteralPath $aboutProtocol) -and -not $ownsProtocol)) { throw 'The HDR Control notification protocol is already registered by another app.' }
    if ($Action -eq 'Install' -and ((Test-Path -LiteralPath $menuKey) -and -not $ownsMenu)) { throw 'An unrelated menu entry already uses the HDR Control registry key.' }
    if ($hasShell) {
        Assert-HdrNoAncestorLinks $NilesoftPath
        Assert-HdrProtectedPath $NilesoftPath
        Assert-HdrProtectedPath $config
        if (Get-HdrPath $imports) { Assert-HdrProtectedPath $imports }
        if (Get-HdrPath $importFile) { Assert-HdrProtectedPath $importFile }
        if (Get-HdrPath $modify) { Assert-HdrProtectedPath $modify }
    }
    $ownsImport = $hasShell -and [IO.File]::Exists($importFile) -and [IO.File]::ReadAllText($importFile).StartsWith('// HDR Context Menu - managed by Setup.ps1')
    if ($hasShell -and $Action -eq 'Install' -and [IO.File]::Exists($importFile) -and -not $ownsImport) { throw 'An unrelated Nilesoft import already uses hdr-context-menu.nss.' }

    foreach ($path in $shortcutPath,$legacyShortcutPath,$startupShortcut) { [void](Get-HdrPath $path) }
    $ownsShortcut = Test-HdrStartMenuShortcut $shortcutPath
    if ($Action -eq 'Install' -and [IO.File]::Exists($shortcutPath) -and -not $ownsShortcut) { throw 'An unrelated Start menu shortcut already uses HDR Control.lnk.' }
    $ownsLegacyShortcut = Test-HdrStartMenuShortcut $legacyShortcutPath

    $task = Get-ScheduledTask -TaskName $taskName -TaskPath '\' -ErrorAction SilentlyContinue
    if ($task) {
        $principal = $task.Principal.UserId
        if ($principal -and $principal -notmatch '^S-1-') {
            $principal = [Security.Principal.NTAccount]::new($principal).Translate([Security.Principal.SecurityIdentifier]).Value
        }
        if ($principal -ne $identity.User.Value -or $task.Actions.Count -ne 1 -or
            $task.Actions[0].Execute -ne $scriptHost -or $task.Actions[0].Arguments -notin $knownTaskArguments) {
            throw 'An unrelated scheduled task already uses the HDR Control task name.'
        }
        $taskXml = Export-ScheduledTask -TaskName $taskName -TaskPath '\'
    }
    $scheduler = New-Object -ComObject Schedule.Service
    $scheduler.Connect()

    . (Join-Path $PSScriptRoot 'Update-HdrApp.ps1') -FunctionsOnly
    $runtimeFiles = @(Get-HdrPackageFiles) + @('LICENSE','package.commit','HDR Control.exe')
    $installedVersionPath = Join-Path $installDir 'VERSION'
    $previousVersionPath = if ($programFolder) { Join-Path $currentDir 'VERSION' } else { Join-Path $dataDir 'VERSION' }
    $previousVersion = $null
    if (Get-HdrPath $previousVersionPath) {
        [void][version]::TryParse([IO.File]::ReadAllText($previousVersionPath).Trim(),[ref]$previousVersion)
    }

    $packageVersion = if ($Action -eq 'Install') {
        ConvertTo-HdrVersion ([IO.File]::ReadAllText((Join-Path $PSScriptRoot 'VERSION')).Trim())
    }
    if ($RequireUpgrade -and ($Action -ne 'Install' -or -not $existingEntry -or -not $programFolder -or
        -not $previousVersion -or $packageVersion -le $previousVersion)) {
        throw 'The update requires an installed version older than this installer.'
    }

    if ($programParent -ne $oldParent) { Initialize-HdrProgramParent $programParent }
    New-HdrProtectedDirectory $transaction
    $hasTransaction = $true
    # Directory moves must stay on one volume, including during rollback.
    if ($programFolder -and $programFolder.Root.FullName -ne [IO.Path]::GetPathRoot($installDir)) {
        $oldTransaction = Join-Path $oldParent $transactionName
        New-HdrProtectedDirectory $oldTransaction
        $hasOldTransaction = $true
        $previous = Join-Path $oldTransaction 'Previous'
    }
    if ($Action -eq 'Install') {
        New-HdrProtectedDirectory $next
        Write-Output 'Verifying the payload and preparing protected program files.'
        foreach ($name in $runtimeFiles) {
            $file = Get-HdrPath (Join-Path $PSScriptRoot $name)
            if ($file -and -not $file.PSIsContainer) { [IO.File]::Copy($file.FullName,(Join-Path $next $name)); continue }
            if ($name -notin @('LICENSE','package.commit','HDR Control.exe')) { throw "Package file missing: $name" }
        }
        if (-not [IO.File]::Exists((Join-Path $next 'HDR Control.exe'))) { Build-HdrLocationReader $next (Join-Path $next 'HDR Control.exe') }
        $stagedShortcut = Join-Path $transaction 'HDR Control.lnk'
        Write-HdrLaunchShortcut $stagedShortcut
        Set-HdrShortcutNotificationIdentity $stagedShortcut
    }

    Write-Output 'Stopping the previous helper and saving the installed state.'
    $wasRunning = [bool](Get-HdrHelperProcess | Where-Object Name -eq 'powershell.exe')
    $stopped = $true
    Stop-HdrHelper
    $registryPaths = @($preferencesKey,$uninstallKey)
    if ($Action -eq 'Install' -or $ownsMenu) { $registryPaths += $menuKey }
    if ($Action -eq 'Install' -or $ownsProtocol) { $registryPaths += $aboutProtocol }
    if ($ownsOldKey) { $registryPaths += $oldKey }
    $registryPaths += 'HKCU:\Software\Classes\AppUserModelId\Notuxius.HdrControl'
    $registrySnapshots = @(foreach ($path in $registryPaths) { Save-HdrSetupRegistry $path $transaction })
    $filePaths = @()
    if ($Action -eq 'Install' -or $ownsShortcut) { $filePaths += $shortcutPath }
    if ($ownsLegacyShortcut) { $filePaths += $legacyShortcutPath }
    if ($Action -eq 'Install' -or (Test-HdrStartupShortcut) -or (Test-HdrStartupShortcut -Legacy)) { $filePaths += $startupShortcut }
    if ($hasShell -and ($Action -eq 'Install' -or $ownsImport)) { $filePaths += @($config,$importFile) }
    if ($hasShell -and $Action -eq 'Install') { $filePaths += $modify }
    if ($legacyBridge -and -not $migrateData) {
        $filePaths += @($bridgeFiles | ForEach-Object { Join-Path $dataDir $_ })
    }
    $fileSnapshots = @(foreach ($path in $filePaths) { Save-HdrSetupFile $path $transaction })

    Write-Output 'Replacing the program files and preserving user state.'
    if ($programFolder) { Move-HdrSetupItem $currentDir $previous }
    if ($migrateData -or $createBridge) {
        New-HdrProtectedDirectory $dataTransaction
        $hasDataTransaction = $true
    }
    if ($migrateData) { Move-HdrSetupItem $dataDir $legacyPrevious }
    if ($createBridge) {
        New-HdrProtectedDirectory $dataDir
        $dataCreated = $true
    }
    if (($Action -eq 'Install' -or $migrateData) -and -not $localState) {
        New-HdrProtectedDirectory $stateDir $identity.User.Value
        $stateCreated = $true
    }
    if ($migrateData) { Move-HdrSetupData $legacyPrevious $stateDir $moves }
    if ($Action -eq 'Install') {
        if (Get-HdrPath $installDir) {
            Assert-HdrDestination $installDir ''
            [IO.Directory]::Move($installDir,$emptyDestination)
        }
        [IO.Directory]::Move($next,$installDir)
        $activated = $true
        if ($installDir -ne $currentDir) { $installLocations += $installDir }
    }

    Write-Output 'Registering HDR Control with Windows.'
    $integrationStarted = $true
    if ($Action -eq 'Uninstall') {
        if ($ownsProtocol) { Remove-Item -LiteralPath $aboutProtocol -Recurse }
        Set-HdrStartupEnabled $false
        if ($task) {
            $taskChanged = $true
            Unregister-ScheduledTask -TaskName $taskName -TaskPath '\' -Confirm:$false
        }
        foreach ($path in $menuKey,$oldKey,$uninstallKey,'HKCU:\Software\Classes\AppUserModelId\Notuxius.HdrControl') {
            if (Test-Path -LiteralPath $path) {
                if (($path -eq $menuKey -and -not $ownsMenu) -or ($path -eq $oldKey -and -not $ownsOldKey)) { continue }
                Remove-Item -LiteralPath $path -Recurse
            }
        }
        if (Test-Path -LiteralPath $preferencesKey) {
            $names = 'StartWithWindows','StartupMigrated','UpdateOffer','AutomaticHdr','UseCommunityApps','SettingsWindowPlacement','ShowNotifications'
            foreach ($name in $names) {
                if ($name -in (Get-Item -LiteralPath $preferencesKey).GetValueNames()) { Remove-ItemProperty -LiteralPath $preferencesKey -Name $name }
            }
            $brightness = Join-Path $preferencesKey 'SdrBrightness'
            if (Test-Path -LiteralPath $brightness) { Remove-Item -LiteralPath $brightness -Recurse }
        }
        if ($ownsShortcut) { [IO.File]::Delete($shortcutPath) }
        if ($ownsLegacyShortcut) { [IO.File]::Delete($legacyShortcutPath) }
        if ($legacyBridge) {
            foreach ($name in $bridgeFiles) { [IO.File]::Delete((Join-Path $dataDir $name)) }
        }
        if ($ownsImport) {
            $text = [IO.File]::ReadAllText($config)
            $updated = [regex]::Replace($text, '(?m)^\s*import [\x27\x22]imports/hdr-context-menu\.nss[\x27\x22]\s*\r?\n?', '')
            if ($updated -ne $text) { Write-HdrShellConfig $config $updated }
            [IO.File]::Delete($importFile)
        }
    } else {
        New-Item -Path ($menuKey+'\command') -Force | Out-Null
        New-ItemProperty -LiteralPath $menuKey -Name Owner -Value $owner -PropertyType String -Force | Out-Null
        New-ItemProperty -LiteralPath $menuKey -Name Icon -Value (Join-Path $installDir 'HdrSdrMenu.ico') -PropertyType String -Force | Out-Null
        if ($ownsOldKey) { Remove-Item -LiteralPath $oldKey -Recurse }
        if ($hasShell) {
            [void][IO.Directory]::CreateDirectory($imports)
            $escapedStateDir = $stateDir.Replace('\','\\')
            $nss = [IO.File]::ReadAllText((Join-Path $installDir 'hdr-context-menu.nss')).Replace('@@INSTALL@@',$installDir).Replace('@@DATA@@',$escapedStateDir).Replace('@@WINDOWS@@',$env:SystemRoot)
            $importText = "// HDR Context Menu - managed by Setup.ps1" + [Environment]::NewLine + $nss
            if (-not [IO.File]::Exists($importFile) -or [IO.File]::ReadAllText($importFile) -cne $importText) { Write-HdrShellConfig $importFile $importText }
            if ([IO.File]::Exists($modify)) {
                $text = [IO.File]::ReadAllText($modify)
                $pattern = '(?ms)^// HDR: build one live item from the Windows display helper\x27s current state\.\r?\nremove\(type="desktop".*?args=.*?\x27Off\x27 : \x27On\x27\)\)\r?\n?'
                $updated = [regex]::Replace($text,$pattern,'')
                if ($updated -ne $text) { Write-HdrShellConfig $modify $updated }
            }
            $text = [IO.File]::ReadAllText($config)
            if ($text -notmatch '(?m)^\s*import [\x27\x22]imports/hdr-context-menu\.nss[\x27\x22]') {
                Write-HdrShellConfig $config ($text.TrimEnd() + [Environment]::NewLine + $importLine + [Environment]::NewLine)
            }
        }

        $startupPrefs = Get-ItemProperty -LiteralPath $preferencesKey -ErrorAction SilentlyContinue
        if (-not $startupPrefs.StartupMigrated) {
            Set-HdrStartupEnabled ($null -eq $startupPrefs.StartWithWindows -or $startupPrefs.StartWithWindows -ne 0) -Refresh
            if (-not $startupPrefs) { New-Item -Path $preferencesKey -Force | Out-Null }
            New-ItemProperty -LiteralPath $preferencesKey -Name StartupMigrated -Value 1 -PropertyType DWord -Force | Out-Null
        } elseif ((Test-HdrStartupShortcut) -or (Test-HdrStartupShortcut -Legacy)) { Set-HdrStartupEnabled $true -Refresh }

        $taskAction = New-ScheduledTaskAction -Execute $scriptHost -Argument $taskArguments
        $principal = New-ScheduledTaskPrincipal -UserId $identity.User.Value -LogonType Interactive -RunLevel Limited
        $settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit ([TimeSpan]::Zero) -MultipleInstances IgnoreNew
        $taskChanged = $true
        Register-ScheduledTask -TaskName $taskName -TaskPath '\' -Action $taskAction -Principal $principal -Settings $settings -Force | Out-Null
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($shortcutPath))
        # Launchers can retain the old target or icon until they see the shortcut removed.
        if ($ownsShortcut) { [IO.File]::Delete($shortcutPath) }
        Write-HdrSetupFile $shortcutPath ([IO.File]::ReadAllBytes($stagedShortcut))
        if ($ownsLegacyShortcut) { [IO.File]::Delete($legacyShortcutPath) }
        Register-HdrNotificationProtocol -RefreshShell
        Set-HdrUninstallEntry
        $installedVersion = ConvertTo-HdrVersion ([IO.File]::ReadAllText($installedVersionPath).Trim())
        if ($installedVersion -ne $packageVersion) { throw 'Installed version verification failed.' }
        Write-Output 'Waiting for the signed-in tray helper.'
        $launchReason = if ($previousVersion -and $installedVersion -gt $previousVersion) { 'UpdateComplete' } else { 'LaunchNow' }
        Start-HdrSetupTray $launchReason
        if ($legacyBridge) {
            # Existing game shortcuts and older updaters expect these legacy paths.
            foreach ($name in $bridgeFiles) {
                Write-HdrSetupFile (Join-Path $dataDir $name) ([IO.File]::ReadAllBytes((Join-Path $installDir $name)))
            }
        }
    }
    if ([IO.Directory]::Exists($previous) -or [IO.Directory]::Exists($legacyPrevious)) {
        try {
            Initialize-HdrBackups
            Save-HdrPreviousRuntime $previous $backupDir
            Save-HdrPreviousRuntime $legacyPrevious $backupDir
            Remove-HdrOldRuntimeSnapshots $backupRoot $runtimeFiles
        } catch {
            $preserveTransaction = $true
            Write-Warning ('Could not archive or prune HDR Control snapshots: ' + $_.Exception.Message)
        }
    }
    if ($Action -eq 'Uninstall' -and $legacyBridge -and (Get-HdrPath $dataDir)) {
        try {
            if (-not (Get-ChildItem -LiteralPath $dataDir -Force)) { [IO.Directory]::Delete($dataDir) }
        } catch { Write-Warning ('Could not remove the empty legacy directory: ' + $_.Exception.Message) }
    }
    Refresh-Shell
    if ($Action -eq 'Install') { Write-Output 'HDR Control installed. The tray helper is running.' }
    else { Write-Output 'HDR Control removed. User files and configuration backups were retained.' }
} catch {
    $failure = $_
    $rollbackErrors = [Collections.Generic.List[string]]::new()
    if ($stopped) {
        Write-Output 'Restoring the previous HDR Control installation.'
        if ($taskChanged -and (Get-ScheduledTask -TaskName $taskName -TaskPath '\' -ErrorAction SilentlyContinue)) {
            try { Stop-HdrHelper } catch { $rollbackErrors.Add($_.Exception.Message) }
        }
        try {
            if ($activated) { [IO.Directory]::Move($installDir,$next) }
            if ([IO.Directory]::Exists($emptyDestination)) { [IO.Directory]::Move($emptyDestination,$installDir) }
            Restore-HdrSetupData $moves
            if ($stateCreated) {
                Move-HdrSetupItem $stateDir $stateTransaction
                $hasStateTransaction = $true
            }
            if ($dataCreated) { [IO.Directory]::Move($dataDir,(Join-Path $dataTransaction 'FailedData')) }
            if ([IO.Directory]::Exists($legacyPrevious)) { [IO.Directory]::Move($legacyPrevious,$dataDir) }
            if ([IO.Directory]::Exists($previous)) { [IO.Directory]::Move($previous,$currentDir) }
        } catch { $rollbackErrors.Add($_.Exception.Message) }
        if ($integrationStarted) {
            foreach ($snapshot in $fileSnapshots) {
                try { Restore-HdrSetupFile $snapshot } catch { $rollbackErrors.Add($_.Exception.Message) }
            }
            foreach ($snapshot in $registrySnapshots) {
                try { Restore-HdrSetupRegistry $snapshot } catch { $rollbackErrors.Add($_.Exception.Message) }
            }
        }
        if ($taskChanged) {
            try {
                if ($taskXml) { Register-ScheduledTask -TaskName $taskName -TaskPath '\' -Xml $taskXml -Force | Out-Null }
                elseif (Get-ScheduledTask -TaskName $taskName -TaskPath '\' -ErrorAction SilentlyContinue) {
                    Unregister-ScheduledTask -TaskName $taskName -TaskPath '\' -Confirm:$false
                }
            } catch { $rollbackErrors.Add($_.Exception.Message) }
        }
        if ($wasRunning -and $rollbackErrors.Count -eq 0) {
            try {
                if ($task) { [void]$scheduler.GetFolder('\').GetTask($taskName).Run('LaunchNow') }
                else { throw 'The previous tray task is missing. Start HDR Control from the Start menu.' }
            } catch { $rollbackErrors.Add($_.Exception.Message) }
        }
    }
    [Console]::Error.WriteLine('Setup error: ' + $failure.Exception.Message)
    Write-Error $failure -ErrorAction Continue
    if ($rollbackErrors.Count) {
        $preserveTransaction = $true
        $recoveryPaths = @($transaction,$oldTransaction,$dataTransaction,$stateTransaction | Where-Object { [IO.Directory]::Exists($_) })
        Write-Error ("Recovery files remain at $($recoveryPaths -join ', '). " + ($rollbackErrors -join ' | ')) -ErrorAction Continue
    }
    exit 1
} finally {
    if (-not $preserveTransaction) {
        if ($hasTransaction) {
            try {
                if ([IO.Directory]::Exists($emptyDestination)) { [IO.Directory]::Delete($emptyDestination) }
                Remove-HdrSetupStaging $transaction $programParent
            }
            catch { Write-Warning ("Could not remove setup staging at $transaction. " + $_.Exception.Message) }
        }
        if ($hasOldTransaction) {
            try { Remove-HdrSetupStaging $oldTransaction $oldParent }
            catch { Write-Warning ("Could not remove setup staging at $oldTransaction. " + $_.Exception.Message) }
        }
        if ($hasDataTransaction) {
            try { Remove-HdrSetupStaging $dataTransaction $env:ProgramData }
            catch { Write-Warning ("Could not remove setup staging at $dataTransaction. " + $_.Exception.Message) }
        }
        if ($hasStateTransaction) {
            try { Remove-HdrSetupStaging $stateTransaction $localAppData }
            catch { Write-Warning ("Could not remove setup staging at $stateTransaction. " + $_.Exception.Message) }
        }
    }
    if ($locked) { $lock.ReleaseMutex() }
    $lock.Dispose()
}
exit 0
