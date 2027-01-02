<#
.SYNOPSIS
  Builds the solution and runs the tests. Use -Run to start the desktop app afterwards.
#>
param([switch]$Run, [string]$Configuration = 'Debug')

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Push-Location -LiteralPath $root
try {
    dotnet build Cuetra.sln -c $Configuration
    if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }

    # A test stuck for 8 minutes is stopped and named, instead of the run waiting forever.
    # The whole run normally takes about 3 minutes. Look for "The active test run was aborted" above the failure.
    dotnet test tests\Cuetra.Core.Tests -c $Configuration --no-build --blame-hang-timeout 8m --blame-hang-dump-type none
    if ($LASTEXITCODE -ne 0) { throw 'Tests failed. If a test was stuck for 8 minutes, its name is in the lines above.' }

    # Same show data as Run Cuetra.cmd: the UserData folder at the repo root.
    if ($Run) { dotnet run --project src\Cuetra.Desktop -c $Configuration --no-build -- --userdata (Join-Path $root 'UserData') }
}
finally { Pop-Location }
