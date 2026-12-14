$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot
. (Join-Path $repo 'Update-HdrApp.ps1') -FunctionsOnly
function Assert($Condition,[string]$Message) { if (-not $Condition) { throw $Message } }
function Reject([scriptblock]$Action,[string]$Message) {
    $rejected = $false
    try { & $Action } catch { $rejected = $true }
    Assert $rejected $Message
}
$root = Join-Path ([IO.Path]::GetTempPath()) ('hdr-update-tests-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $root | Out-Null
try {
    Assert ((ConvertTo-HdrVersion '1.10.0') -gt (ConvertTo-HdrVersion '1.9.9')) 'Versions must compare numerically'
    Assert ((ConvertTo-HdrVersion '2.0.0') -gt (ConvertTo-HdrVersion '1.99.99')) 'Major version ordering is wrong'
    foreach ($invalid in @('01.0.0','1.0','1.0.0.0','v1.0.0','1.0.0-beta','1.0.0;exit')) {
        Reject { ConvertTo-HdrVersion $invalid } ('Accepted invalid stable version: ' + $invalid)
    }
    $good = Join-Path $root 'HDR-Control-1.1.0-Setup.exe'
    [IO.File]::WriteAllText($good, 'Mock installer contents')
    $digest = 'sha256:' + (Get-FileHash -LiteralPath $good).Hash.ToLowerInvariant()
    $asset = [pscustomobject]@{
        name = 'HDR-Control-1.1.0-Setup.exe'; state = 'uploaded'
        size = (Get-Item -LiteralPath $good).Length; digest = $digest
    }
    $metadata = [pscustomobject]@{ tag_name = 'v1.1.0'; immutable = $true; draft = $false; prerelease = $false; assets = @($asset) }
    function Invoke-RestMethod {
        param($Uri, $TimeoutSec, [switch]$UseBasicParsing)
        Assert ($Uri -ceq 'https://api.github.com/repos/notuxius/hdr-control/releases/tags/v1.1.0') 'Update looked up an unexpected release'
        $metadata
    }
    function Invoke-WebRequest {
        param($Uri, $OutFile, $TimeoutSec, [switch]$UseBasicParsing)
        Assert ($Uri -ceq 'https://github.com/notuxius/hdr-control/releases/download/v1.1.0/HDR-Control-1.1.0-Setup.exe') 'Update used an unexpected download URL'
        Copy-Item -LiteralPath $good -Destination $OutFile
    }
    $download = Join-Path $root 'download.exe'
    Receive-HdrUpdate '1.1.0' $download
    Assert ((Get-FileHash -LiteralPath $download).Hash -eq (Get-FileHash -LiteralPath $good).Hash) 'Installer bytes differ'
    Remove-Item -LiteralPath $download
    $metadata.immutable = $false
    Reject { Receive-HdrUpdate '1.1.0' $download } 'Accepted a mutable release'
    $metadata.immutable = $true
    $asset.name = 'other.exe'
    Reject { Receive-HdrUpdate '1.1.0' $download } 'Accepted a release without the requested installer'
    $asset.name = 'HDR-Control-1.1.0-Setup.exe'
    Assert (-not (Test-Path -LiteralPath $download)) 'Downloaded from an unaccepted release'
    $asset.digest = 'sha256:' + ('a' * 64)
    Reject { Receive-HdrUpdate '1.1.0' $download } 'Accepted an installer with the wrong digest'
    $asset.digest = $digest
    $asset.size++
    Reject { Receive-HdrUpdate '1.1.0' $download } 'Accepted an installer with the wrong size'

    $installed = Join-Path $root 'HDR Control'
    New-Item -ItemType Directory -Path $installed | Out-Null
    [IO.File]::WriteAllText((Join-Path $installed 'VERSION'),'1.0.0')
    $script:fakeExit = 0
    $script:fakeCancel = $false
    $script:fakeCalls = 0
    $script:installerCalls = 0
    function Start-Process($FilePath, $ArgumentList, $Verb, $WindowStyle, [switch]$PassThru, $ErrorAction) {
        Assert ($WindowStyle -eq 'Hidden' -and $PassThru) 'Update did not request hidden execution and a process handle'
        if ($FilePath -eq $download) {
            $script:installerCalls++
            Assert (-not $Verb) 'The installer should inherit elevation from Setup.ps1'
            Assert ($ArgumentList -ceq '/SP- /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /NoRestartShell=1 /InAppUpdate=1') 'Installer flags are incorrect'
        } else {
            $script:fakeCalls++
            Assert ($FilePath -eq (Join-Path $PSHOME 'powershell.exe') -and $Verb -eq 'RunAs') 'Unexpected elevation command'
            $expected = '-File "' + (Join-Path $installed 'Setup.ps1') + '" -UpdateVersion 1.1.0 -NoRestart'
            Assert ($ArgumentList.EndsWith($expected)) 'Update must enter through installed Setup.ps1'
            if ($script:fakeCancel) { throw 'Approval cancelled' }
            if ($script:fakeExit -eq 0) { [IO.File]::WriteAllText((Join-Path $installed 'VERSION'),'1.1.0') }
        }
        $process = [pscustomobject]@{ExitCode=$script:fakeExit}
        $process | Add-Member ScriptMethod WaitForExit {}
        $process | Add-Member ScriptMethod Dispose {}
        return $process
    }
    Invoke-HdrUpdateInstaller $download
    Install-HdrUpdate '1.1.0' $installed
    Assert ([IO.File]::ReadAllText((Join-Path $installed 'VERSION')) -eq '1.1.0') 'Installer did not apply the new version'
    [IO.File]::WriteAllText((Join-Path $installed 'VERSION'),'1.0.0')
    $script:fakeExit = 1
    Reject { Invoke-HdrUpdateInstaller $download } 'Failed Windows installer must report failure'
    Reject { Install-HdrUpdate '1.1.0' $installed } 'Failed installer must report failure'
    $script:fakeCancel = $true
    Reject { Install-HdrUpdate '1.1.0' $installed } 'Cancelled approval must stop the update'
    Assert ($script:fakeCalls -eq 3) 'Update must elevate once per attempt'
    Assert ($script:installerCalls -eq 2) 'Update must run the verified installer once per attempt'
    'PASS: version ordering, installer integrity, protected update entry point, silent installation, failure, and cancelled approval.'
} finally {
    $full = [IO.Path]::GetFullPath($root)
    $expectedParent = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')
    if ([IO.Path]::GetDirectoryName($full) -ne $expectedParent -or [IO.Path]::GetFileName($full) -notmatch '^hdr-update-tests-[a-f0-9]{32}$') { throw 'Invalid test cleanup path' }
    Remove-Item -LiteralPath $full -Recurse -Force
}
