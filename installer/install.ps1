# RevitMCP Tools - Revit addin installer
# Called by install.bat (or run directly: powershell -ExecutionPolicy Bypass -File install.ps1)

$ErrorActionPreference = 'Stop'

Write-Host "============================================================"
Write-Host "  RevitMCP Tools | Installer"
Write-Host "============================================================"
Write-Host ""

$addinRoot = Join-Path $env:APPDATA 'Autodesk\Revit\Addins'
$source    = Join-Path $PSScriptRoot 'files'
$installed = 0
$skipped   = 0

# Revit must be closed, otherwise its loaded DLL cannot be overwritten
$revit = Get-Process -Name 'Revit' -ErrorAction SilentlyContinue
if ($revit) {
    Write-Host "  ERROR: Revit is currently running." -ForegroundColor Yellow
    Write-Host ""
    Write-Host "  Please CLOSE Revit completely, then run this installer again."
    Write-Host "============================================================"
    exit 1
}

foreach ($ver in @('2024', '2025')) {
    $verFolder = Join-Path $addinRoot $ver
    if (-not (Test-Path $verFolder)) {
        Write-Host "[$ver]  Revit $ver not found  ->  Skipped"
        $skipped++
        continue
    }

    Write-Host "[$ver]  Found Revit $ver  ->  Installing..."

    $dest = Join-Path $verFolder 'RevitMcpAddin'
    $srcVer = Join-Path $source "$ver\RevitMcpAddin"

    if (-not (Test-Path $srcVer)) {
        Write-Host "[$ver]  ERROR: source files missing ($srcVer)"
        continue
    }

    # Copy DLLs + icons
    New-Item -ItemType Directory -Force -Path $dest | Out-Null
    Copy-Item "$srcVer\*" $dest -Recurse -Force

    # Unblock all files (Windows marks files from downloaded ZIPs as
    # blocked, which makes .NET refuse to load the DLL: HRESULT 0x80131515)
    Get-ChildItem $dest -Recurse -File | Unblock-File

    # Write .addin manifest with this machine's path
    $dll = Join-Path $dest 'RevitMcpAddin.dll'
    $manifest = @"
<?xml version="1.0" encoding="utf-8"?>
<RevitAddIns>
  <AddIn Type="Application">
    <Name>RevitMCP Tools</Name>
    <Assembly>$dll</Assembly>
    <FullClassName>RevitMcpAddin.App</FullClassName>
    <ClientId>a1b2c3d4-e5f6-7890-abcd-ef1234567890</ClientId>
    <VendorId>RevitMCP</VendorId>
    <VendorDescription>RevitMCP Tools</VendorDescription>
  </AddIn>
</RevitAddIns>
"@
    $manifestPath = Join-Path $verFolder 'RevitMcpAddin.addin'
    [System.IO.File]::WriteAllText($manifestPath, $manifest, (New-Object System.Text.UTF8Encoding $false))

    Write-Host "[$ver]  OK  ->  $dest"
    $installed++
    Write-Host ""
}

Write-Host "============================================================"
if ($installed -eq 0) {
    Write-Host "  ERROR: No supported Revit version found."
    Write-Host "  Supported: Revit 2024, 2025"
} else {
    Write-Host "  Revit addin installed!"
    Write-Host "  Installed: $installed version(s) / Skipped: $skipped"
    Write-Host ""
    Write-Host "  Open Revit -> 'Revit MCP' tab will appear in ribbon."
    Write-Host ""
    Write-Host "  Want to connect Claude Desktop too?"
    Write-Host "  Run: setup_claude.bat"
}
Write-Host "============================================================"
