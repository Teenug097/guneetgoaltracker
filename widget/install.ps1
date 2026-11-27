# Installs (or updates) the Values Tracker widget for Windows 11.
# Right-click this file > Run with PowerShell, from the folder you downloaded.
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path

Write-Host '1/3 Checking the Windows App Runtime...'
if (-not (Get-AppxPackage -Name 'Microsoft.WindowsAppRuntime.1.6' -ErrorAction SilentlyContinue)) {
    winget install --id Microsoft.WindowsAppRuntime.1.6 -e --accept-source-agreements --accept-package-agreements
}

Write-Host '2/3 Trusting this build''s signing certificate (Windows will ask for admin)...'
$cer = Join-Path $here 'ValuesTracker.cer'
Start-Process powershell -Verb RunAs -Wait -ArgumentList @('-NoProfile', '-Command', "Import-Certificate -FilePath '$cer' -CertStoreLocation Cert:\LocalMachine\TrustedPeople | Out-Null")

Write-Host '3/3 Installing the widget...'
$msix = Get-ChildItem $here -Filter *.msix | Select-Object -First 1
if (-not $msix) { throw 'No .msix file next to this script.' }
Add-AppxPackage -Path $msix.FullName -ForceUpdateFromAnyVersion -ForceApplicationShutdown

# Restart the Widgets Board so it notices the new widget.
Get-Process -Name 'Widgets', 'WidgetService' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue

Write-Host ''
Write-Host 'Done. Press Win+W, choose + (Add widgets), then pick Values Tracker.' -ForegroundColor Green
Write-Host 'The first time, the widget asks for your GitHub token.'
Read-Host 'Press Enter to close'
