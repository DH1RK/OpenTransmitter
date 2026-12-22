<#
.SYNOPSIS
    Reports newer versions of the NuGet packages. Run it before a release; it changes nothing.

.DESCRIPTION
    Compares sources\packages.config with the newest stable version on nuget.org. ffmpeg and TSDuck are not shipped
    with OpenTransmitter and are not checked. The exit code is 0 when the script ran; it is advice, not a gate.
#>
$ErrorActionPreference = "Stop"
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
$root = Split-Path -Parent $PSScriptRoot
[xml]$config = Get-Content (Join-Path $root "sources\packages.config") -Raw -Encoding UTF8

$rows = foreach ($package in $config.packages.package) {
    $latest = "?"; $state = "UNKNOWN"
    try {
        $index = Invoke-RestMethod "https://api.nuget.org/v3-flatcontainer/$($package.id.ToLower())/index.json" -TimeoutSec 30
        $latest = @($index.versions | Where-Object { $_ -notmatch '-' })[-1]
        $state = if ([version]$latest -gt [version]$package.version) { "NEWER" } else { "OK" }
    }
    catch { Write-Warning "$($package.id): $($_.Exception.Message)" }
    [pscustomobject]@{ Package = $package.id; Used = $package.version; Latest = $latest; State = $state }
}
$rows | Format-Table -AutoSize
$newer = @($rows | Where-Object { $_.State -eq "NEWER" }).Count
if ($newer -gt 0) { Write-Host "$newer package(s) with a newer version: read the release notes and test before taking them over." -ForegroundColor Yellow }
