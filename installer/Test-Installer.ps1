param([Parameter(Mandatory)][string]$Installer,[Parameter(Mandatory)][string]$Version)

$ErrorActionPreference = 'Stop'
$exe = Get-Item -LiteralPath $Installer
if ($exe.Name -cne "HDR-Control-$Version-Setup.exe" -or $exe.VersionInfo.ProductVersion.Trim() -cne $Version) {
    throw 'The installer filename and embedded version must match the release.'
}
$expectedHash = (Get-FileHash -LiteralPath $exe.FullName).Hash.ToLowerInvariant() + '  ' + $exe.Name
if ([IO.File]::ReadAllText($exe.FullName + '.sha256').Trim() -cne $expectedHash) {
    throw 'The installer checksum does not match.'
}

$source = Split-Path $PSScriptRoot
. (Join-Path $source 'Update-HdrApp.ps1') -FunctionsOnly
$parent = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')
$root = Join-Path $parent ('hdr-installer-test-' + [guid]::NewGuid().ToString('N'))
$fixture = Join-Path $root 'fixture'
$output = Join-Path $root 'dist'
$null = New-Item -ItemType Directory -Path $fixture
try {
    foreach ($name in (@(Get-HdrPackageFiles) + 'LICENSE')) {
        Copy-Item -LiteralPath (Join-Path $source $name) -Destination (Join-Path $fixture $name)
    }
    @'
param([string]$InstallDir, [switch]$NoRestart, [switch]$RequireUpgrade)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Update-HdrApp.ps1') -FunctionsOnly
foreach ($name in (@(Get-HdrPackageFiles) + 'HDR Control.exe' + 'LICENSE')) {
    if (-not [IO.File]::Exists((Join-Path $PSScriptRoot $name))) { throw "Missing embedded payload file $name." }
}
if (-not $NoRestart -or -not [Environment]::Is64BitProcess) { throw 'Setup did not use native PowerShell or pass NoRestart.' }
if ($env:HDR_INSTALLER_TEST_FAIL -eq '1') {
    . (Join-Path $PSScriptRoot 'HdrStartup.ps1')
    if (-not $RequireUpgrade -or $InstallDir -ne $hdrProgramDirectory) { throw "Wrong update folder or flags: $InstallDir" }
    [Console]::Error.WriteLine('Setup error: Fixture injected a setup worker failure.')
    exit 37
}
if ($RequireUpgrade -or $InstallDir -ne $env:HDR_INSTALLER_TEST_DIR) { throw "Wrong custom folder or flags: $InstallDir" }
Write-Output 'Verified native PowerShell, embedded files, and custom destination.'
'@ | Set-Content -LiteralPath (Join-Path $fixture 'Setup.ps1') -Encoding UTF8
    & (Join-Path $PSScriptRoot 'Build-Installer.ps1') -SourceRoot $fixture -OutputDirectory $output
    $smoke = Join-Path $output $exe.Name
    $env:HDR_INSTALLER_TEST_DIR = Join-Path $root 'Custom Apps\HDR Control'
    foreach ($exitCode in 0,7) {
        $log = Join-Path $root ("setup-$exitCode.log")
        $env:HDR_INSTALLER_TEST_FAIL = [string][int]($exitCode -eq 7)
        $arguments = '/SP- /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /NoRestartShell=1 /LOG="{0}"' -f $log
        if ($exitCode -eq 7) { $arguments += ' /InAppUpdate=1' }
        else { $arguments += ' /DIR="{0}"' -f $env:HDR_INSTALLER_TEST_DIR }
        $process = Start-Process -FilePath $smoke -ArgumentList $arguments -WindowStyle Hidden -PassThru
        try {
            if (-not $process.WaitForExit(30000)) { throw "Silent installer did not exit. Log: $log." }
            $diagnostics = Get-Content -LiteralPath $log -Raw
            if ($process.ExitCode -ne $exitCode -or ($exitCode -eq 0 -and $diagnostics -notmatch 'Verified native PowerShell, embedded files, and custom destination')) {
                throw "Unexpected silent installer result. Log: $log."
            }
            if ($exitCode -eq 7 -and $diagnostics -notmatch 'PrepareToInstall failed: Fixture injected a setup worker failure') {
                throw "The wizard did not surface the setup error. Log: $log."
            }
        } finally { $process.Dispose() }
    }
    'PASS: release version and checksum, silent extraction, native PowerShell, custom and update folders, and setup errors.'
} catch {
    if ($log -and [IO.File]::Exists($log)) { Get-Content -LiteralPath $log -Tail 40 }
    throw
} finally {
    Remove-Item Env:HDR_INSTALLER_TEST_FAIL -ErrorAction SilentlyContinue
    Remove-Item Env:HDR_INSTALLER_TEST_DIR -ErrorAction SilentlyContinue
    $full = [IO.Path]::GetFullPath($root)
    if ([IO.Path]::GetDirectoryName($full) -ne $parent -or [IO.Path]::GetFileName($full) -cnotmatch '^hdr-installer-test-[a-f0-9]{32}$') {
        throw 'Invalid installer test cleanup path.'
    }
    Remove-Item -LiteralPath $full -Recurse -Force
}
