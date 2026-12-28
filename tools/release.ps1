<#
.SYNOPSIS
  Makes a Cuetra release: sets the version, builds and tests, packs Cuetra-Windows-x64.zip,
  commits "Version X.Y.Z" (or X.Y.Z-alpha.N / X.Y.Z-beta.N) and tags v that version. With -Publish
  it also pushes and creates the GitHub release with the zip attached, which is what in-app
  updates download. Alpha and beta releases are marked as GitHub prereleases. See docs/updates.md.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File tools\release.ps1 -Version 1.2.0-alpha.1 -Notes notes.md
  Builds everything and stops before anything leaves your PC. It prints the commands to publish.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File tools\release.ps1 -Version 1.2.0 -Notes notes.md -Publish
  Same, then pushes the branch and the tag and creates the GitHub release (needs the gh command, signed in).

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File tools\release.ps1 -Version 1.2.0 -DryRun
  Only builds the zip, stamped 1.2.0. Changes no file in the repo and makes no commit or tag.
#>
param(
    [Parameter(Mandatory = $true)][string]$Version,
    # A text or Markdown file with what changed. GitHub shows it on the release and Cuetra shows it in Update Cuetra.
    [string]$Notes,
    [switch]$Publish,
    [switch]$DryRun,
    # Skip build.ps1 (the build and every test). Only for a dry run you are repeating.
    [switch]$SkipTests
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$props = [IO.Path]::Combine($root, 'Directory.Build.props')
$asset = 'Cuetra-Windows-x64.zip'
$helperRelative = 'update\ApplyUpdate.ps1'
$helperOnDisk = @('update', 'ApplyUpdate.ps1')

# Windows PowerShell treats [ and ] as a wildcard when it passes an argument to a program
# such as git, dotnet or gh. The owner's checkout is under a folder named [1] Applications,
# and the first GitHub upload failed because of that. PowerShell 7 does not glob native args.
function ConvertTo-NativePath([string]$path) {
    if ([string]::IsNullOrEmpty($path)) { return $path }
    if ($PSVersionTable.PSVersion.Major -ge 6) { return $path }
    return [Management.Automation.WildcardPattern]::Escape($path)
}

# Printed upload commands may be pasted into Windows PowerShell, even when this
# script ran on PowerShell 7. Always escape [ and ] in those printed paths.
function ConvertTo-PrintedNativePath([string]$path) {
    if ([string]::IsNullOrEmpty($path)) { return $path }
    return [Management.Automation.WildcardPattern]::Escape($path)
}

if ($Version -notmatch '^\d+\.\d+\.\d+(-(alpha|beta)\.[1-9]\d*)?$') { throw "Version must look like 1.2.0, 1.2.0-alpha.1 or 1.2.0-beta.1. Got: $Version" }
$channel = if ($Version -match '-alpha\.') { 'alpha' } elseif ($Version -match '-beta\.') { 'beta' } else { 'release' }
$prerelease = $channel -ne 'release'

function Get-VersionKey([string]$text) {
    if ($text -notmatch '^(\d+)\.(\d+)\.(\d+)(?:-(alpha|beta)\.(\d+))?$') { throw "Cannot compare version $text." }
    $rank = switch ($Matches[4]) { 'alpha' { 1 } 'beta' { 2 } default { 3 } }
    $serial = if ($Matches[5]) { [int]$Matches[5] } else { 0 }
    return @([int]$Matches[1], [int]$Matches[2], [int]$Matches[3], $rank, $serial)
}

function Test-Newer([string]$next, [string]$now) {
    $a = Get-VersionKey $next
    $b = Get-VersionKey $now
    for ($i = 0; $i -lt 5; $i++) {
        if ($a[$i] -gt $b[$i]) { return $true }
        if ($a[$i] -lt $b[$i]) { return $false }
    }
    return $false
}
if ($Publish -and $DryRun) { throw 'Use -Publish or -DryRun, not both.' }
if ($Publish -and -not $Notes) { throw 'A published release needs -Notes with what changed, so streamers see it in Update Cuetra.' }
if ($Notes -and -not [IO.File]::Exists($Notes)) { throw "The notes file was not found: $Notes" }

# GitHub renders this markdown. Cuetra's updates window shows the same notes with the marks taken off.
function Format-ReleaseNotes([string]$path) {
    $text = [IO.File]::ReadAllText($path).Replace("`r`n", "`n").Replace("`r", "`n").Trim()
    if ($text.Length -eq 0) { return "What changed in this version." }
    $out = New-Object System.Collections.Generic.List[string]
    $inFence = $false
    foreach ($raw in $text.Split("`n")) {
        $line = $raw.TrimEnd()
        if ($line -match '^\s*```') { $inFence = -not $inFence; continue }
        if ($inFence) { $out.Add($line); continue }
        $line = [regex]::Replace($line, '<br\s*/?>', "`n", 'IgnoreCase')
        $line = [regex]::Replace($line, '</?[a-zA-Z][^>]*>', '')
        foreach ($part in $line.Split("`n")) {
            $one = $part.TrimEnd()
            if ($one.Trim().Length -eq 0) { $out.Add(''); continue }
            if ($one -match '^\s{0,3}(?:-{3,}|\*{3,}|_{3,})\s*$') { continue }
            if ($one -match '^\s*(?:[-*+•]|\d+[.)])\s+(.*)$') { $out.Add('- ' + $Matches[1].Trim()); continue }
            if ($one -match '^\s{0,3}#{1,6}\s+(.*)$') { $out.Add('## ' + $Matches[1].Trim().TrimEnd('#').Trim()); continue }
            $out.Add($one.Trim())
        }
    }
    $joined = ([string]::Join("`n", $out)).Trim()
    while ($joined.Contains("`n`n`n")) { $joined = $joined.Replace("`n`n`n", "`n`n") }
    if ($joined.Length -eq 0) { return "What changed in this version." }
    return $joined
}

function Invoke-Git { param([Parameter(ValueFromRemainingArguments = $true)]$GitArgs)
    & git -C (ConvertTo-NativePath $root) @GitArgs
    if ($LASTEXITCODE -ne 0) { throw "git $($GitArgs -join ' ') failed." }
}

$propsText = [IO.File]::ReadAllText($props)
$current = [regex]::Match($propsText, '<Version>([^<]+)</Version>').Groups[1].Value
# The first publish can be the version already in Directory.Build.props, as long as that tag is not on GitHub yet.
$sameAsCurrent = $Version -eq $current
if (-not $DryRun) {
    if (-not $sameAsCurrent -and -not (Test-Newer $Version $current)) { throw "Version $Version is not newer than the current $current." }
    if ((& git -C (ConvertTo-NativePath $root) status --porcelain).Length -gt 0) { throw 'There are uncommitted changes. Commit or put them aside first, so the release is exactly what is in git.' }
    if (& git -C (ConvertTo-NativePath $root) tag --list "v$Version") { throw "Tag v$Version already exists." }
}

$out = [IO.Path]::Combine($root, 'artifacts', 'release', $Version)
$app = [IO.Path]::Combine($out, 'Cuetra')
$zip = [IO.Path]::Combine($out, $asset)
if ([IO.Directory]::Exists($out)) { [IO.Directory]::Delete($out, $true) }
[IO.Directory]::CreateDirectory($out) | Out-Null

if (-not $DryRun -and -not $sameAsCurrent) {
    Write-Host "Setting the version to $Version (was $current)."
    $propsText = [regex]::Replace($propsText, '<Version>[^<]+</Version>', "<Version>$Version</Version>")
    [IO.File]::WriteAllText($props, $propsText, (New-Object System.Text.UTF8Encoding($false)))
} elseif (-not $DryRun) {
    Write-Host "Publishing the current version $Version. Directory.Build.props already has it."
}

try {
    if (-not $SkipTests) {
        Write-Host 'Building and running every test.'
        & powershell.exe -NoProfile -ExecutionPolicy Bypass -File (ConvertTo-NativePath ([IO.Path]::Combine($PSScriptRoot, 'build.ps1')))
        if ($LASTEXITCODE -ne 0) { throw 'The build or a test failed. Nothing was released.' }
    }

    # Self-contained: streamers do not need to install .NET. The win-x64 folder is apart from the
    # bin\Release folder Run Cuetra.cmd uses, so a Cuetra you have open is not touched.
    Write-Host 'Publishing Cuetra for Windows.'
    dotnet publish (ConvertTo-NativePath ([IO.Path]::Combine($root, 'src', 'Cuetra.Desktop', 'Cuetra.Desktop.csproj'))) -c Release -r win-x64 --self-contained true -p:Version=$Version -o (ConvertTo-NativePath $app) -nologo -v q -clp:ErrorsOnly
    if ($LASTEXITCODE -ne 0) { throw 'Publishing failed. Nothing was released.' }

    foreach ($needed in @('Cuetra.exe', 'Cuetra.CSharpWorker.exe')) {
        if (-not [IO.File]::Exists([IO.Path]::Combine($app, $needed))) { throw "$needed is missing from the published folder." }
    }
    $helperPath = [IO.Path]::Combine($app, $helperOnDisk[0], $helperOnDisk[1])
    if (-not [IO.File]::Exists($helperPath)) { throw "$helperRelative is missing from the published folder." }
    if ([IO.File]::Exists([IO.Path]::Combine($app, 'ApplyUpdate.ps1'))) {
        throw 'ApplyUpdate.ps1 is at the root of the published folder. The release zip must keep the update helper in the update folder, not beside Cuetra.exe.'
    }
    foreach ($never in @('UserData', 'Updates', 'Backups')) {
        if ([IO.Directory]::Exists([IO.Path]::Combine($app, $never))) { throw "The published folder has a $never folder. A release must never carry show data." }
    }

    # Cuetra checks this against the release tag before it installs an update, and its presence
    # tells Cuetra it was installed from a release (a copy built from source never updates itself).
    $manifest = @{ schema = 1; version = $Version; channel = $channel; platform = 'windows-x64'; executable = 'Cuetra.exe' } | ConvertTo-Json -Compress
    [IO.File]::WriteAllText([IO.Path]::Combine($app, 'update-manifest.json'), $manifest, (New-Object System.Text.UTF8Encoding($false)))

    # Entry names with forward slashes, as Cuetra expects; Compress-Archive in Windows PowerShell writes backslashes.
    Write-Host "Packing $asset."
    Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
    $stream = [IO.File]::Open($zip, [IO.FileMode]::CreateNew)
    $archive = New-Object IO.Compression.ZipArchive($stream, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($file in [IO.Directory]::GetFiles($app, '*', [IO.SearchOption]::AllDirectories)) {
            $name = $file.Substring($app.Length + 1).Replace('\', '/')
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $file, $name, [IO.Compression.CompressionLevel]::Optimal)
        }
    }
    finally { $archive.Dispose(); $stream.Dispose() }

    $sha = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
    $size = (Get-Item -LiteralPath $zip).Length
    Write-Host ''
    Write-Host "Made $zip"
    Write-Host ("  {0:N1} MB, SHA-256 {1}" -f ($size / 1MB), $sha)
}
catch {
    if (-not $DryRun -and -not $sameAsCurrent) { [IO.File]::WriteAllText($props, [IO.File]::ReadAllText($props).Replace("<Version>$Version</Version>", "<Version>$current</Version>"), (New-Object System.Text.UTF8Encoding($false))) }
    throw
}

if ($DryRun) { Write-Host 'Dry run: nothing in the repo changed.'; return }

if (-not $sameAsCurrent) {
    Invoke-Git add -- Directory.Build.props
    Invoke-Git commit -m "Version $Version"
    Write-Host "Committed Version $Version."
}
Invoke-Git tag -a "v$Version" -m "Cuetra $Version"
Write-Host "Tagged v$Version."

$branch = (& git -C (ConvertTo-NativePath $root) rev-parse --abbrev-ref HEAD).Trim()
$notesFile = $null
if ($Notes) {
    $notesFile = [IO.Path]::Combine($out, 'notes.md')
    [IO.File]::WriteAllText($notesFile, (Format-ReleaseNotes $Notes), (New-Object System.Text.UTF8Encoding($false)))
}
$printedZip = ConvertTo-PrintedNativePath $zip
$notesArg = if ($notesFile) { "--notes-file `"$(ConvertTo-PrintedNativePath $notesFile)`"" } else { '--notes "What changed in this version."' }
$preArg = if ($prerelease) { ' --prerelease' } else { '' }
$commands = @(
    "git push origin $branch",
    "git push origin v$Version",
    "gh release create v$Version --repo The-RedGear/Cuetra --title `"Cuetra $Version`"$preArg $notesArg -- `"$printedZip`""
)

if (-not $Publish) {
    Write-Host ''
    Write-Host 'Nothing has left your PC. To publish, run:'
    $commands | ForEach-Object { Write-Host "  $_" }
    return
}

if (-not (Get-Command gh -ErrorAction SilentlyContinue)) { throw 'The gh command is not installed (https://cli.github.com). Run the commands above by hand, or upload the zip on the GitHub releases page.' }
Invoke-Git push origin $branch
Invoke-Git push origin "v$Version"
$ghArgs = @('release', 'create', "v$Version", '--repo', 'The-RedGear/Cuetra', '--title', "Cuetra $Version", '--notes-file', (ConvertTo-NativePath $notesFile))
if ($prerelease) { $ghArgs += '--prerelease' }
$ghArgs += '--'
$ghArgs += (ConvertTo-NativePath $zip)
& gh @ghArgs
if ($LASTEXITCODE -ne 0) { throw 'gh could not create the release. The tag is pushed; create the release on GitHub and attach the zip.' }
Write-Host "Published Cuetra $Version. Copies installed from a release will offer it the next time they check."
