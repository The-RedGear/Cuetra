<#
.SYNOPSIS
  Installs a Cuetra update that Cuetra has already downloaded and checked. Cuetra starts this
  as it closes; nobody needs to run it by hand.

  1. Waits for Cuetra to close.
  2. Checks every new file against the SHA-256 Cuetra wrote in plan.json.
  3. Backs up every file it will replace, then copies the new files in. UserData and Backups are never touched.
  4. Starts the new Cuetra with the same command line and waits for it to say it started.
  5. If anything fails, puts the old files back and starts the old Cuetra again.
  The result goes to outcome.json, which Cuetra shows in Activity the next time it opens.
#>
param([Parameter(Mandatory = $true)][string]$Plan)
$ErrorActionPreference = 'Stop'

$planPath = [IO.Path]::GetFullPath($Plan)
$jobFolder = [IO.Path]::GetDirectoryName($planPath)
$config = [IO.File]::ReadAllText($planPath) | ConvertFrom-Json
$install = [IO.Path]::GetFullPath($config.install).TrimEnd('\')
$stage = [IO.Path]::GetFullPath($config.stage).TrimEnd('\')
$rollback = [IO.Path]::GetFullPath($config.rollback).TrimEnd('\')
$changed = New-Object System.Collections.Generic.List[object]
$launched = $null
$utf8 = New-Object System.Text.UTF8Encoding($false)

function Write-Outcome([string]$state, [string]$message) {
    $json = @{ state = $state; message = $message; version = $config.version; previousVersion = $config.previousVersion; time = [DateTime]::UtcNow.ToString('o') } | ConvertTo-Json
    $temp = $config.outcome + '.tmp'
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($config.outcome)) | Out-Null
    [IO.File]::WriteAllText($temp, $json, $utf8)
    if ([IO.File]::Exists($config.outcome)) { [IO.File]::Delete($config.outcome) }
    [IO.File]::Move($temp, $config.outcome)
}

function Get-ChildPath([string]$root, [string]$relative) {
    if ($relative -match '(^|/)\.\.?(/|$)' -or $relative.Contains(':') -or $relative.Contains('\') -or $relative.StartsWith('/')) { throw "Unsafe file name in the update: $relative" }
    $full = [IO.Path]::GetFullPath([IO.Path]::Combine($root, $relative.Replace('/', '\')))
    if (-not $full.StartsWith($root + '\', [StringComparison]::OrdinalIgnoreCase)) { throw "A file in the update points outside its folder: $relative" }
    # Checked on the finished path: Windows reads "UserData." and "USERDA~1" as UserData too.
    $top = $full.Substring($root.Length + 1).Split('\')[0].TrimEnd('.', ' ')
    if ($top -in @('UserData', 'Updates', 'Backups') -or $top -match '~\d') { throw "The update tried to write into $top." }
    return $full
}

function Get-Sha256([string]$path) {
    $stream = [IO.File]::OpenRead($path)
    $sha = [Security.Cryptography.SHA256]::Create()
    try { return ([BitConverter]::ToString($sha.ComputeHash($stream))).Replace('-', '').ToLowerInvariant() }
    finally { $stream.Dispose(); $sha.Dispose() }
}

function Join-Arguments($list) {
    # Windows command line quoting: quotes around anything with a space or a quote, backslashes before a quote doubled.
    $parts = foreach ($a in @($list)) {
        if ($null -eq $a) { continue }
        $s = [string]$a
        if ($s.Length -gt 0 -and $s -notmatch '[\s"]') { $s; continue }
        $escaped = [regex]::Replace($s, '(\\*)"', { param($m) $m.Groups[1].Value + $m.Groups[1].Value + '\"' })
        $escaped = [regex]::Replace($escaped, '(\\+)$', { param($m) $m.Groups[1].Value + $m.Groups[1].Value })
        '"' + $escaped + '"'
    }
    return ($parts -join ' ')
}

# Windows, or an antivirus scan, can keep a file busy for a moment after the program that used it closed.
function Set-FileWithRetry([string]$source, [string]$destination) {
    $tries = 0
    while ($true) {
        try {
            if ($source) { [IO.File]::Copy($source, $destination, $true) }
            elseif ([IO.File]::Exists($destination)) { [IO.File]::Delete($destination) }
            return
        }
        catch { $tries++; if ($tries -ge 20) { throw "Could not replace $($destination): $($_.Exception.Message)" }; Start-Sleep -Milliseconds 500 }
    }
}

function Start-Cuetra([bool]$withHealth) {
    $start = New-Object Diagnostics.ProcessStartInfo
    $start.FileName = $exe
    $start.WorkingDirectory = $install
    $start.Arguments = Join-Arguments $config.arguments
    $start.UseShellExecute = $false
    if ($withHealth) { $start.EnvironmentVariables['CUETRA_UPDATE_HEALTH'] = $config.health }
    elseif ($start.EnvironmentVariables.ContainsKey('CUETRA_UPDATE_HEALTH')) { $start.EnvironmentVariables.Remove('CUETRA_UPDATE_HEALTH') }
    return [Diagnostics.Process]::Start($start)
}

try {
    if ($config.executable -ne 'Cuetra.exe') { throw 'The plan names a program that is not Cuetra.' }
    if ($stage -ne [IO.Path]::Combine($jobFolder, 'stage') -or $rollback -ne [IO.Path]::Combine($jobFolder, 'rollback')) { throw 'The update is not where Cuetra put it.' }
    $exe = Get-ChildPath $install $config.executable
    if (-not [IO.File]::Exists($exe)) { throw 'Cuetra.exe was not found in the Cuetra folder.' }

    # 1. Wait for Cuetra to close.
    $deadline = [DateTime]::UtcNow.AddSeconds(100)
    if ($config.processId -gt 0) {
        while (Get-Process -Id $config.processId -ErrorAction SilentlyContinue) {
            if ([DateTime]::UtcNow -gt $deadline) { throw 'Cuetra did not close, so nothing was changed.' }
            Start-Sleep -Milliseconds 250
        }
    }

    # 2 and 3. Check and back up everything before the first file is replaced.
    [IO.Directory]::CreateDirectory($rollback) | Out-Null
    foreach ($file in @($config.files)) {
        $source = Get-ChildPath $stage $file.path
        $destination = Get-ChildPath $install $file.path
        if ((Get-Sha256 $source) -ne $file.sha256) { throw "A downloaded file changed after Cuetra checked it: $($file.path)" }
        $previous = Get-ChildPath $rollback $file.path
        $existed = [IO.File]::Exists($destination)
        if ($existed) {
            [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($previous)) | Out-Null
            [IO.File]::Copy($destination, $previous, $true)
        }
        $changed.Add(@{ source = $source; destination = $destination; previous = $previous; existed = $existed })
    }
    foreach ($file in $changed) {
        [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($file.destination)) | Out-Null
        Set-FileWithRetry $file.source $file.destination
    }

    # 4. Start the new Cuetra and wait for it to write its version.
    if ([IO.File]::Exists($config.health)) { [IO.File]::Delete($config.health) }
    $launched = Start-Cuetra $true
    $deadline = [DateTime]::UtcNow.AddSeconds([int]$config.startSeconds)
    $healthy = $false
    while ([DateTime]::UtcNow -lt $deadline) {
        # Asked before the file is looked at: a Cuetra that said it started and was then closed did start.
        $exited = $launched.HasExited
        if ([IO.File]::Exists($config.health)) {
            $said = ''
            try { $said = ([IO.File]::ReadAllText($config.health)).Trim() } catch { }   # still being written
            if ($said -eq $config.version) { $healthy = $true; break }
            if ($said.Length -gt 0 -and $exited) { throw "The new Cuetra says it is v$said, not v$($config.version)." }
        }
        if ($exited) { throw "The new Cuetra closed while starting (exit code $($launched.ExitCode))." }
        Start-Sleep -Milliseconds 250
    }
    if (-not $healthy) { throw "The new Cuetra did not finish starting within $($config.startSeconds) seconds." }
    Write-Outcome 'success' 'Updated.'
    exit 0
}
catch {
    $failure = $_.Exception.Message
    try { ($_.Exception.ToString() + [Environment]::NewLine + $_.ScriptStackTrace) | Out-File -LiteralPath ([IO.Path]::Combine($jobFolder, 'update-error.log')) -Encoding utf8 } catch { }
    if ($launched -and -not $launched.HasExited) { try { $launched.Kill(); $launched.WaitForExit(5000) | Out-Null } catch { } }
    try {
        foreach ($file in $changed) {
            if ($file.existed) { Set-FileWithRetry $file.previous $file.destination }
            else { Set-FileWithRetry $null $file.destination }
        }
        Write-Outcome 'rolled-back' $failure
        if ($exe -and [IO.File]::Exists($exe)) { [void](Start-Cuetra $false) }
    }
    catch {
        try { Write-Outcome 'recovery-needed' ($failure + ' Putting the old files back also failed: ' + $_.Exception.Message + ' The old files are in ' + $rollback) } catch { }
    }
    exit 1
}
