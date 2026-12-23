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

    dotnet test tests\Cuetra.Core.Tests -c $Configuration --no-build
    if ($LASTEXITCODE -ne 0) { throw 'Tests failed.' }

    if ($Run) { dotnet run --project src\Cuetra.Desktop -c $Configuration --no-build }
}
finally { Pop-Location }
