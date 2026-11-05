<#
.SYNOPSIS
  Deletes the old generated Cuetra scaffold so only the rebuilt code is left.

.DESCRIPTION
  The first version of this repo was produced by tools/generate_mvp*.py and was mostly stubs.
  It was replaced by the projects in src/ listed in Cuetra.sln at the repo root. This script removes
  the old projects, generated docs, build output and scripts. It only touches the exact paths
  listed below. Anything you committed before is still in git history.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File tools\remove-old-scaffold.ps1 -WhatIf
  powershell -ExecutionPolicy Bypass -File tools\remove-old-scaffold.ps1
#>
[CmdletBinding(SupportsShouldProcess = $true)]
param([switch]$Yes)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

if (-not (Test-Path (Join-Path $root 'Cuetra.sln')) -or -not (Test-Path (Join-Path $root 'src\Cuetra.Core'))) {
    throw "Run this from the rebuilt Cuetra repo (Cuetra.sln and src\Cuetra.Core must exist). Nothing was deleted."
}

$old = @(
    # Old build output and the published exe at the repo root
    'App', 'Cuetra.exe',
    # Folders the old scaffold made inside UserData. Your real show data in UserData is kept.
    'UserData\_README.txt', 'UserData\.app', 'UserData\Credits', 'UserData\Decks', 'UserData\Exports', 'UserData\Imports',
    'UserData\Media', 'UserData\Mods', 'UserData\Overlays', 'UserData\People', 'UserData\Quotes', 'UserData\Rewards',
    'UserData\Scripts', 'UserData\Settings', 'UserData\Voice',
    # Generated stubs: browser extension, Stream Deck plugin, Cursor rules folder
    'extension', 'plugins', '.cursor',
    # Old projects
    'src\Cuetra.sln',
    'src\Cuetra.Agent', 'src\Cuetra.Audience', 'src\Cuetra.Contracts', 'src\Cuetra.Host', 'src\Cuetra.HostApi',
    'src\Cuetra.Mods.Kick', 'src\Cuetra.Mods.Obs', 'src\Cuetra.Mods.Sound', 'src\Cuetra.Mods.StreamApps',
    'src\Cuetra.Mods.TikTok', 'src\Cuetra.Mods.Twitch', 'src\Cuetra.Mods.YouTube',
    'src\Cuetra.Shell', 'src\Cuetra.Surfaces.Chat', 'src\Cuetra.Surfaces.Events', 'src\workers',
    'tests\Cuetra.Tests', 'tests\Visual',
    # Generated docs (one paragraph each, described features that did not exist)
    'docs\audience', 'docs\capability-matrix', 'docs\contracts', 'docs\design', 'docs\runtime', 'docs\sdk',
    'docs\DESIGN.md', 'docs\agent-protocol.md', 'docs\audience-api.md', 'docs\host-api.md', 'docs\icon-appearance.md',
    'docs\integrations-burn-down.md', 'docs\pad-protocol.md', 'docs\phase-status.md', 'docs\python-bridge.md',
    'docs\runtime-budget.md', 'docs\sb-capability-matrix.md', 'docs\tiktok.md', 'docs\userdata-layout.md',
    'docs\ux-baseline.md', 'docs\visual-baselines.md', 'docs\web-decks.md',
    # The code generators and their helper scripts
    'tools\generate_mvp.py', 'tools\generate_mvp_part2.py', 'tools\generate_mvp_part3.py', 'tools\run_generate.py',
    'tools\python-worker',
    'tools\add-tiktok.ps1', 'tools\add-ui-packages.ps1', 'tools\bootstrap-solution.ps1', 'tools\build-shell.ps1',
    'tools\diagnose-exe.ps1', 'tools\ensure-wpf.ps1', 'tools\finalize.ps1', 'tools\publish-root-exe.ps1',
    'tools\relaunch.ps1', 'tools\smoke-launch.ps1', 'tools\test.ps1',
    # First version of the rebuilt desktop views, replaced by Views\Pages.xaml
    'src\Cuetra.Desktop\Views\HomeView.xaml', 'src\Cuetra.Desktop\Views\HomeView.xaml.cs',
    'src\Cuetra.Desktop\Views\ChatView.xaml', 'src\Cuetra.Desktop\Views\ChatView.xaml.cs',
    'src\Cuetra.Desktop\Views\RecipesView.xaml', 'src\Cuetra.Desktop\Views\RecipesView.xaml.cs',
    'src\Cuetra.Desktop\Views\ActivityView.xaml', 'src\Cuetra.Desktop\Views\ActivityView.xaml.cs',
    'src\Cuetra.Presentation\ViewModels.cs'
)

$targets = $old | ForEach-Object { Join-Path $root $_ } | Where-Object { Test-Path -LiteralPath $_ }
if ($targets.Count -eq 0) { Write-Host 'Nothing to remove. The old scaffold is already gone.'; return }

Write-Host "These will be deleted from $root :"
$targets | ForEach-Object { Write-Host "  $($_.Substring($root.Length + 1))" }

if (-not $Yes -and -not $WhatIfPreference) {
    $answer = Read-Host 'Delete them? Type yes to continue'
    if ($answer -ne 'yes') { Write-Host 'Cancelled. Nothing was deleted.'; return }
}

foreach ($t in $targets) {
    if ($PSCmdlet.ShouldProcess($t, 'Remove')) {
        Remove-Item -LiteralPath $t -Recurse -Force
    }
}
Write-Host 'Done. Run tools\build.ps1 to build and test.'
