<#
.SYNOPSIS
    Builds the release zip for a GitHub release of OpenTransmitter.

.DESCRIPTION
    Run it in a checkout of the public repository where HEAD is the release tag. It builds Release x64 and packs
    _Releases\OpenTransmitter-<Tag>-win-x64.zip from a fixed list of files (program, DLLs, defaults, documents), so
    that no settings, profiles or logs of this PC can get into the zip.

    The version shown in the window title comes from the tag (sources\GenerateBuildInfo.ps1).

.PARAMETER Tag
    The release tag: R<main>.<number> (official) or D<main>.<number> (development), two digits each, e.g. R01.00.

.PARAMETER Upload
    Upload the zip and ReleaseNotes.md to the GitHub release <Tag> (gh release upload --clobber). The release itself
    is not created by this script.

.PARAMETER AllowUnclean
    Skip the release guards (tag, clean checkout, public repository, version, release notes, issue templates).
    For test packaging only.

.EXAMPLE
    .\scripts\Build-ReleaseZip.ps1 -Tag R01.00
#>
param(
    [Parameter(Mandatory = $true)][string]$Tag,
    [switch]$Upload,
    [string]$Repo = "DH1RK/OpenTransmitter",
    [switch]$AllowUnclean
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$bin = Join-Path $root "sources\bin\x64\Release"
$staging = Join-Path $root "sources\bin\release-package-$Tag"
$zip = Join-Path $root "_Releases\OpenTransmitter-$Tag-win-x64.zip"
$documents = @("README.md", "LICENSE", "THIRD-PARTY.md", "ReleaseNotes.md")

if ($Upload -and $AllowUnclean) { throw "-Upload is not allowed with -AllowUnclean: a test package must not be published." }

foreach ($file in $documents) {
    if (-not (Test-Path (Join-Path $root $file))) { throw "$file is missing - it belongs into the zip." }
}

if (-not $AllowUnclean) {
    if ($Tag -cnotmatch '^[DR]\d{2}\.\d{2}$') { throw "Tag '$Tag' does not match R<main>.<number> or D<main>.<number> (two digits each)." }
    $tagCommit = git -C $root rev-parse -q --verify "refs/tags/$Tag^{commit}"
    if (-not $tagCommit) { throw "Tag '$Tag' does not exist. Create it first (git tag $Tag)." }
    $head = git -C $root rev-parse HEAD
    if ($tagCommit -ne $head) { throw "HEAD is not tag '$Tag'. Check out the tagged commit." }
    $dirty = git -C $root status --porcelain
    if ($dirty) { throw "The checkout is not clean:`n$($dirty -join "`n")" }
    # the zip must match the published source (GPL), so it is built from the public repository
    if (git -C $root ls-files Status.md Konzept.md) { throw "This is the private repository. Build the release in the public one." }
    if (-not (Select-String -Path (Join-Path $root "ReleaseNotes.md") -SimpleMatch "## $Tag" -Quiet)) { throw "ReleaseNotes.md has no section '## $Tag'." }
    if (-not (Select-String -Path (Join-Path $root "README.md") -SimpleMatch "Release $Tag" -Quiet)) { throw "README.md does not name 'Release $Tag'." }
    foreach ($template in @("bug_report.yml", "feature_request.yml")) {
        $path = Join-Path $root ".github\ISSUE_TEMPLATE\$template"
        if (-not (Select-String -Path $path -SimpleMatch "- $Tag" -Quiet)) { throw "'$Tag' is not listed in the Release dropdown of .github\ISSUE_TEMPLATE\$template." }
    }
}

$vswhere = Join-Path ${env:ProgramFiles(x86)} "Microsoft Visual Studio\Installer\vswhere.exe"
$msbuild = & $vswhere -latest -requires Microsoft.Component.MSBuild -find "MSBuild\**\Bin\MSBuild.exe" | Select-Object -First 1
if (-not $msbuild) { throw "MSBuild not found (Visual Studio or Build Tools)." }
$solution = Join-Path $root "OpenTransmitter.sln"
& $msbuild $solution -t:Restore -p:RestorePackagesConfig=true -v:quiet -nologo
if ($LASTEXITCODE -ne 0) { throw "NuGet restore failed." }
& $msbuild $solution -t:Rebuild -p:Configuration=Release -p:Platform=x64 -v:minimal -nologo
if ($LASTEXITCODE -ne 0) { throw "Build failed." }

$exe = Join-Path $bin "OpenTransmitter.exe"
$version = (Get-Item $exe).VersionInfo.ProductVersion
Write-Host "Version in the exe (window title): $version"
if (-not $AllowUnclean -and $version -cne $Tag) { throw "The exe says '$version', expected '$Tag'." }

# Fixed list: whatever else lies in the output folder (userdata, settings, logs, old files) stays out
if (Test-Path $staging) { Remove-Item $staging -Recurse -Force }
New-Item -ItemType Directory -Path $staging | Out-Null
foreach ($file in @("OpenTransmitter.exe", "OpenTransmitter.exe.config", "pluto_channels.txt")) {
    Copy-Item (Join-Path $bin $file) $staging
}
Copy-Item (Join-Path $bin "*.dll") $staging
Copy-Item (Join-Path $bin "defaults") (Join-Path $staging "defaults") -Recurse
foreach ($file in $documents) { Copy-Item (Join-Path $root $file) $staging }

foreach ($folder in @("defaults\profiles", "defaults\templates")) {
    if (-not (Test-Path (Join-Path $staging "$folder\*.json"))) { throw "$folder is empty." }
}

# every DLL in the zip needs an entry in THIRD-PARTY.md
$notices = Get-Content (Join-Path $root "THIRD-PARTY.md") -Raw -Encoding UTF8
foreach ($dll in Get-ChildItem $staging -Filter *.dll) {
    $parts = $dll.BaseName.Split('.')
    $listed = $false
    for ($n = $parts.Count; $n -ge 1 -and -not $listed; $n--) {
        $name = $parts[0..($n - 1)] -join '.'
        $listed = $notices -match ('(?m)^\| \[?' + [regex]::Escape($name) + '[\]| ]')
    }
    if (-not $listed -and $dll.BaseName.StartsWith("System.")) { $listed = $notices.Contains(".NET System.* packages") }
    if (-not $listed) { throw "$($dll.Name) is not listed in THIRD-PARTY.md." }
}
Write-Host "Checked: defaults, DLLs listed in THIRD-PARTY.md."

New-Item -ItemType Directory -Path (Split-Path -Parent $zip) -Force | Out-Null
if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path (Join-Path $staging "*") -DestinationPath $zip -CompressionLevel Optimal
Remove-Item $staging -Recurse -Force
Write-Host ("Done: {0} ({1:N1} MB)" -f $zip, ((Get-Item $zip).Length / 1MB))

if ($Upload) {
    gh release upload $Tag $zip (Join-Path $root "ReleaseNotes.md") --repo $Repo --clobber
    if ($LASTEXITCODE -ne 0) { throw "gh release upload failed." }
    Write-Host "Uploaded to $Repo, release $Tag."
}
