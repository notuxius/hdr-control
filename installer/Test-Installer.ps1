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
param([switch]$NoRestart, [switch]$RequireUpgrade)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Update-HdrApp.ps1') -FunctionsOnly
foreach ($name in (@(Get-HdrPackageFiles) + 'HDR Control.exe' + 'LICENSE')) {
    if (-not [IO.File]::Exists((Join-Path $PSScriptRoot $name))) { throw "Missing embedded payload file $name." }
}
if (-not $NoRestart -or -not $RequireUpgrade -or -not [Environment]::Is64BitProcess) { throw 'Setup did not use native PowerShell or pass the update switches.' }
Write-Output 'Verified native PowerShell, embedded files, and update switches.'
if ($env:HDR_INSTALLER_TEST_FAIL -eq '1') {
    [Console]::Error.WriteLine('Fixture injected a setup worker failure.')
    exit 37
}
'@ | Set-Content -LiteralPath (Join-Path $fixture 'Setup.ps1') -Encoding UTF8
    & (Join-Path $PSScriptRoot 'Build-Installer.ps1') -SourceRoot $fixture -OutputDirectory $output
    $smoke = Join-Path $output $exe.Name
    foreach ($exitCode in 0,7) {
        $log = Join-Path $root ("setup-$exitCode.log")
        $env:HDR_INSTALLER_TEST_FAIL = [string][int]($exitCode -eq 7)
        $arguments = '/SP- /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /NoRestartShell=1 /InAppUpdate=1 /LOG="{0}"' -f $log
        $process = Start-Process -FilePath $smoke -ArgumentList $arguments -WindowStyle Hidden -PassThru
        try {
            if (-not $process.WaitForExit(30000)) { throw "Silent installer did not exit. Log: $log." }
            $diagnostics = Get-Content -LiteralPath $log -Raw
            if ($process.ExitCode -ne $exitCode -or $diagnostics -notmatch 'Verified native PowerShell, embedded files, and update switches') {
                throw "Unexpected silent installer result. Log: $log."
            }
            if ($exitCode -eq 7 -and $diagnostics -notmatch 'Fixture injected a setup worker failure') {
                throw "PowerShell error output was missing. Log: $log."
            }
        } finally { $process.Dispose() }
    }
    'PASS: release version and checksum, silent extraction, native PowerShell, and logged success and failure.'
} catch {
    if ($log -and [IO.File]::Exists($log)) { Get-Content -LiteralPath $log -Tail 40 }
    throw
} finally {
    Remove-Item Env:HDR_INSTALLER_TEST_FAIL -ErrorAction SilentlyContinue
    $full = [IO.Path]::GetFullPath($root)
    if ([IO.Path]::GetDirectoryName($full) -ne $parent -or [IO.Path]::GetFileName($full) -cnotmatch '^hdr-installer-test-[a-f0-9]{32}$') {
        throw 'Invalid installer test cleanup path.'
    }
    Remove-Item -LiteralPath $full -Recurse -Force
}
