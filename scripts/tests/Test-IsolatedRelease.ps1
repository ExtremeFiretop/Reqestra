#requires -Version 7.4
$ErrorActionPreference = 'Stop'
$root = Split-Path (Split-Path $PSScriptRoot)
$errors = $null
$tokens = $null
$null = [Management.Automation.Language.Parser]::ParseFile(
    (Join-Path $root 'scripts/Install-ReqestraBroker.ps1'),[ref]$tokens,[ref]$errors)
if ($errors.Count) { throw ($errors -join [Environment]::NewLine) }
Add-Type -Path @(
    (Join-Path $root 'src/Ombi.Updater/UpdateFileTransaction.cs')
    (Join-Path $root 'src/Ombi.Schedule/Jobs/Ombi/WindowsServiceUpdaterLauncher.cs')
    (Join-Path $root 'src/Ombi.Updater/IsolatedRelease.cs')
    (Join-Path $root 'src/Ombi.Updater/IsolatedBroker.cs')
    (Join-Path $PSScriptRoot 'IsolatedReleaseChecks.cs')
)
Write-Output "Passed $([IsolatedReleaseChecks]::Run()) isolated release checks."
