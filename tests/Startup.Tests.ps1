# Exercise the actual preference helpers and VBS launcher in isolation.
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot
$id = [Guid]::NewGuid().ToString('N')
$temp = Join-Path ([IO.Path]::GetTempPath()) ('hdr-startup-test-' + $id)
$key = 'HKCU:\Software\HdrContextMenu-Test-' + $id
New-Item -ItemType Directory -Path $temp | Out-Null
try {
    $source = [IO.File]::ReadAllText((Join-Path $repo 'HdrTray.ps1'))
    $ast = [Management.Automation.Language.Parser]::ParseInput($source,[ref]$null,[ref]$null)
    foreach ($name in @('Set-HdrAutomationPreference')) {
        $definition = $ast.Find({param($node) $node -is [Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq $name},$true)
        . ([scriptblock]::Create($definition.Extent.Text.Replace('HKCU:\Software\HdrContextMenu',$key)))
    }
    . (Join-Path $repo 'HdrStartup.ps1')
    $hdrProtocolPath = Join-Path $key 'Protocol'
    New-Item -Path $key | Out-Null
    Register-HdrNotificationProtocol
    $openPath = Join-Path $hdrProtocolPath 'shell\open\command'
    $command = (Get-Item -LiteralPath $openPath).GetValue('')
    if ($command -notlike '*Toggle-HdrSdr.vbs" Notification "%1"') { throw 'Notification handler is missing' }
    Set-Item -LiteralPath $openPath -Value 'stale command'
    Remove-ItemProperty -LiteralPath $hdrProtocolPath -Name 'URL Protocol'
    Register-HdrNotificationProtocol
    if ((Get-Item -LiteralPath $openPath).GetValue('') -ne $command -or $null -eq (Get-Item -LiteralPath $hdrProtocolPath).GetValue('URL Protocol')) { throw 'Notification protocol repair failed' }
    Set-ItemProperty -LiteralPath $hdrProtocolPath -Name Owner -Value 'Other'
    $rejected=$false
    try { Register-HdrNotificationProtocol } catch { $rejected=$true }
    if (-not $rejected) { throw 'Unrelated protocol registration was accepted' }
    Remove-Item -LiteralPath $hdrProtocolPath -Recurse
    $hdrStartupLink=Join-Path $temp 'HDR Control.lnk'
    $hdrStartupApproval=$key
    if (Get-HdrStartupEnabled) { throw 'A missing startup shortcut must be off' }
    Set-HdrStartupEnabled $true
    if (-not (Get-HdrStartupEnabled)) { throw 'Startup registration failed' }
    New-ItemProperty -LiteralPath $key -Name 'HDR Control.lnk' -PropertyType Binary -Value ([byte[]](3,0,0,0)) | Out-Null
    if (Get-HdrStartupEnabled) { throw 'Windows startup disable must be respected' }
    $shortcutShell = New-Object -ComObject WScript.Shell
    $link = $shortcutShell.CreateShortcut($hdrStartupLink)
    $link.IconLocation = (Join-Path $hdrProgramDirectory 'HdrEnabled.ico')+',0'
    $link.Save()
    Set-HdrStartupEnabled $true -Refresh
    $link = $shortcutShell.CreateShortcut($hdrStartupLink)
    if ($link.IconLocation -ne ',0' -or (Get-HdrStartupEnabled)) { throw 'Startup shortcut refresh must use the executable icon and preserve the Windows startup disable' }
    Remove-ItemProperty -LiteralPath $key -Name 'HDR Control.lnk'
    Set-HdrAutomationPreference 'UseCommunityApps' $false
    if (-not (Get-HdrStartupEnabled)) { throw 'Community-list toggle must not break the default startup preference' }
    Set-HdrStartupEnabled $false
    Set-HdrAutomationPreference 'UseCommunityApps' $true
    if (Get-HdrStartupEnabled) { throw 'Disabled preference was not persisted' }
    New-ItemProperty -LiteralPath $key -Name StartWithWindows -PropertyType DWord -Value 0 | Out-Null
    $vbs = [IO.File]::ReadAllText((Join-Path $repo 'Toggle-HdrSdr.vbs')).Replace('HKCU\Software\HdrContextMenu\',($key.Replace('HKCU:','HKCU')+'\'))
    $launcher = Join-Path $temp 'Toggle-HdrSdr.vbs'
    [IO.File]::WriteAllText($launcher,$vbs)
    [IO.File]::WriteAllText((Join-Path $temp 'HdrSdrMenu.ps1'), 'param($Action,[switch]$UpdateComplete,$SetupReady) [IO.File]::WriteAllText((Join-Path $PSScriptRoot "result.txt"),"$Action/$($UpdateComplete.IsPresent)/$SetupReady")')
    $sentinel = Join-Path $temp 'result.txt'
    function Run-Launcher([string]$Arguments, [bool]$ShouldLaunch, [string]$Expected='Watch/False/') {
        if (Test-Path -LiteralPath $sentinel) { Remove-Item -LiteralPath $sentinel }
        $process = Start-Process -FilePath "$env:SystemRoot\System32\cscript.exe" -ArgumentList ('//B //NoLogo "'+$launcher+'" '+$Arguments) -WindowStyle Hidden -Wait -PassThru
        if ($process.ExitCode -ne 0) { throw ('Launcher failed: '+$Arguments) }
        if ((Test-Path -LiteralPath $sentinel) -ne $ShouldLaunch) { throw ('Wrong startup behavior: '+$Arguments) }
        if ($ShouldLaunch -and [IO.File]::ReadAllText($sentinel) -ne $Expected) { throw 'Launcher chose wrong action' }
    }
    Run-Launcher 'Startup' $false
    Run-Launcher 'Startup ""' $false
    Run-Launcher 'Startup "LaunchNow"' $true
    Run-Launcher 'Startup "UpdateComplete"' $true 'Watch/True/'
    $nonce = '7b98f38e824e4287885b0e365787d43c'
    Run-Launcher ('Startup "LaunchNow:' + $nonce + '"') $true ('Watch/False/' + $nonce)
    Run-Launcher ('Startup "UpdateComplete:' + $nonce + '"') $true ('Watch/True/' + $nonce)
    Run-Launcher 'Startup "LaunchNow:stale"' $false
    Run-Launcher 'Watch' $true
    # Exercise the legacy launchers against the isolated installation registered here.
    $registration = $key.Replace('HKCU:','HKCU') + '\InstallLocation'
    $installedValue = 'HKLM\Software\Microsoft\Windows\CurrentVersion\Uninstall\HdrContextMenu.Bootstrap\InstallLocation'
    New-ItemProperty -LiteralPath $key -Name InstallLocation -Value $temp | Out-Null
    $legacy = Join-Path $temp 'Legacy'
    [void][IO.Directory]::CreateDirectory($legacy)
    try {
        $oldLauncher = Join-Path $legacy 'Toggle-HdrSdr.vbs'
        $tray = Join-Path $legacy 'Start-Tray.vbs'
        [IO.File]::WriteAllText($oldLauncher,$vbs.Replace('%ProgramData%\HdrSdrMenu',$legacy).Replace($installedValue,$registration))
        $launcher = $oldLauncher
        Run-Launcher 'Watch' $true
        $start = [IO.File]::ReadAllText((Join-Path $repo 'Start-Tray.vbs')).Replace($installedValue,$registration)
        [IO.File]::WriteAllText($tray,$start.Replace(', 0, False',', 0, True'))
        $launcher = $tray
        Run-Launcher '' $true
    } finally {
        [IO.File]::Delete($oldLauncher)
        [IO.File]::Delete($tray)
        [IO.Directory]::Delete($legacy)
        $launcher = Join-Path $temp 'Toggle-HdrSdr.vbs'
    }
    Set-HdrStartupEnabled $true
    Set-ItemProperty -LiteralPath $key -Name StartWithWindows -Value 1
    Set-HdrAutomationPreference 'UseCommunityApps' $false
    Set-HdrStartupEnabled $true
    if ((Get-ItemPropertyValue -LiteralPath $key -Name UseCommunityApps) -ne 0) { throw 'Startup toggle erased the community-list preference' }
    Run-Launcher 'Startup' $true
    'PASS: startup defaults with missing and partial settings, community-list toggles, persistence, disabled logon, explicit installer launch, and manual launch.'
} finally {
    if (Test-Path -LiteralPath $key) { Remove-Item -LiteralPath $key }
    # Delete only the known test files, then its empty temporary directory.
    foreach ($name in @('Toggle-HdrSdr.vbs','HdrSdrMenu.ps1','result.txt','HDR Control.lnk')) {
        $path = Join-Path $temp $name
        if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path }
    }
    Remove-Item -LiteralPath $temp
}
