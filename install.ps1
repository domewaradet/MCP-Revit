#Requires -Version 5.1
<#
.SYNOPSIS
    RevitMCP Installer - interactive version selector
    Supports Revit 2023, 2024, 2025, 2026. No Python required.
#>

$ErrorActionPreference = "Stop"
$InstallDir = "$env:LOCALAPPDATA\RevitMCP"
$ScriptDir  = Split-Path -Parent $MyInvocation.MyCommand.Path

# DLL mapping
$dllMap = @{
    "2026" = "net8.0-windows"
    "2025" = "net8.0-windows"
    "2024" = "net48"
    "2023" = "net48"
}

# Console helpers
function Write-Banner {
    Clear-Host
    Write-Host ""
    Write-Host "  +=======================================+" -ForegroundColor Cyan
    Write-Host "  |         RevitMCP  Installer           |" -ForegroundColor Cyan
    Write-Host "  |   Connect Claude AI to Autodesk Revit |" -ForegroundColor Cyan
    Write-Host "  +=======================================+" -ForegroundColor Cyan
    Write-Host ""
}

function Write-Step($n, $total, $text) {
    Write-Host ""
    Write-Host "  [$n/$total] $text" -ForegroundColor Cyan
}

# Interactive checkbox menu
# Returns list of selected item values.
function Show-CheckboxMenu {
    param(
        [string]   $Title,
        [object[]] $Items
    )

    $selected = 0
    $draw     = $true

    while ($true) {

        if ($draw) {
            Write-Host ""
            Write-Host "  $Title" -ForegroundColor White
            Write-Host ""
            Write-Host "  [Space] Toggle   [A] All   [N] None   [Enter] Confirm" -ForegroundColor DarkGray
            Write-Host ""

            for ($i = 0; $i -lt $Items.Count; $i++) {
                $item   = $Items[$i]
                $cursor = if ($i -eq $selected) { ">" } else { " " }
                $box    = if ($item.Checked)     { "[X]" } else { "[ ]" }

                if (-not $item.Enabled) {
                    Write-Host "  $cursor $box $($item.Label)" -ForegroundColor DarkGray
                } elseif ($i -eq $selected) {
                    Write-Host "  $cursor $box $($item.Label)" -ForegroundColor Yellow
                } else {
                    Write-Host "  $cursor $box $($item.Label)" -ForegroundColor White
                }
            }
            Write-Host ""
            $draw = $false
        }

        $key = [Console]::ReadKey($true)

        switch ($key.Key) {
            "UpArrow" {
                do { $selected = ($selected - 1 + $Items.Count) % $Items.Count }
                while (-not $Items[$selected].Enabled)
                $draw = $true
            }
            "DownArrow" {
                do { $selected = ($selected + 1) % $Items.Count }
                while (-not $Items[$selected].Enabled)
                $draw = $true
            }
            "Spacebar" {
                if ($Items[$selected].Enabled) {
                    $Items[$selected].Checked = -not $Items[$selected].Checked
                    $draw = $true
                }
            }
            "A" {
                $Items | Where-Object { $_.Enabled } | ForEach-Object { $_.Checked = $true }
                $draw = $true
            }
            "N" {
                $Items | Where-Object { $_.Enabled } | ForEach-Object { $_.Checked = $false }
                $draw = $true
            }
            "Enter" {
                Write-Host ""
                return ($Items | Where-Object { $_.Checked } | ForEach-Object { $_.Value })
            }
        }

        if ($draw) {
            $lines = 5 + $Items.Count + 1
            [Console]::SetCursorPosition(0, [Console]::CursorTop - $lines)
        }
    }
}

# =============================================================================
# MAIN
# =============================================================================
try {

Write-Banner

# Detect Revit installations
$menuItems = @()
foreach ($ver in @("2026","2025","2024","2023")) {
    $exists = Test-Path "C:\Program Files\Autodesk\Revit $ver\Revit.exe"
    $dll    = Join-Path $ScriptDir "addin\$($dllMap[$ver])\RevitMcpAddin.dll"
    $hasDll = Test-Path $dll

    if ($exists -and $hasDll) {
        $label = "Revit $ver"
    } elseif ($exists -and (-not $hasDll)) {
        $label = "Revit $ver  (DLL not in package - skip)"
    } else {
        $label = "Revit $ver  (not installed)"
    }

    $menuItems += [PSCustomObject]@{
        Label   = $label
        Value   = $ver
        Checked = ($exists -and $hasDll)
        Enabled = ($exists -and $hasDll)
    }
}

# Show version selector
$chosen = Show-CheckboxMenu -Title "Select Revit versions to install:" -Items $menuItems

if ($chosen.Count -eq 0) {
    Write-Host "  No versions selected. Exiting." -ForegroundColor Yellow
    Read-Host "  Press Enter"
    exit 0
}

Write-Banner
Write-Host "  Installing for: Revit $($chosen -join ', ')" -ForegroundColor Green

# Check Claude Desktop
$claudeConfig = "$env:APPDATA\Claude\claude_desktop_config.json"
if (-not (Test-Path (Split-Path $claudeConfig))) {
    Write-Host ""
    Write-Host "  [WARNING] Claude Desktop not found." -ForegroundColor Yellow
    Write-Host "  Download from https://claude.ai/download"
}

# Step 1: Install Revit addin
Write-Step 1 3 "Installing Revit addin..."

foreach ($ver in $chosen) {
    $framework = $dllMap[$ver]
    $addinDir  = "$env:APPDATA\Autodesk\Revit\Addins\$ver"
    $srcDll    = Join-Path $ScriptDir "addin\$framework\RevitMcpAddin.dll"

    New-Item -ItemType Directory -Force -Path $addinDir | Out-Null
    New-Item -ItemType Directory -Force -Path "$addinDir\Icons" | Out-Null

    Copy-Item $srcDll "$addinDir\RevitMcpAddin.dll" -Force
    Copy-Item (Join-Path $ScriptDir "addin\$framework\Icons\*.png") "$addinDir\Icons\" -Force

    $guid = [System.Guid]::NewGuid().ToString()
    $addinXml = @"
<?xml version="1.0" encoding="utf-8"?>
<RevitAddIns>
  <AddIn Type="Application">
    <Name>RevitMcpAddin</Name>
    <Assembly>$addinDir\RevitMcpAddin.dll</Assembly>
    <FullClassName>RevitMcpAddin.App</FullClassName>
    <ClientId>$guid</ClientId>
    <VendorId>RevitMCP</VendorId>
    <VendorDescription>RevitMCP Bridge</VendorDescription>
  </AddIn>
</RevitAddIns>
"@
    Set-Content "$addinDir\RevitMcpAddin.addin" $addinXml -Encoding UTF8
    Write-Host "    Revit $ver ($framework) installed" -ForegroundColor Green
}

# Step 2: Install MCP server
Write-Step 2 3 "Installing MCP server (revit-bridge.exe)..."

New-Item -ItemType Directory -Force -Path $InstallDir | Out-Null
Copy-Item (Join-Path $ScriptDir "server\revit-bridge.exe") $InstallDir -Force
Write-Host "    Installed to $InstallDir" -ForegroundColor Green

# Step 3: Claude Desktop config
Write-Step 3 3 "Configuring Claude Desktop..."

$exePath = "$InstallDir\revit-bridge.exe"

if (Test-Path $claudeConfig) {
    $json = Get-Content $claudeConfig -Raw -Encoding UTF8 | ConvertFrom-Json
    if (-not $json.PSObject.Properties['mcpServers']) {
        $json | Add-Member -NotePropertyName mcpServers -NotePropertyValue ([PSCustomObject]@{})
    }
    $json.mcpServers | Add-Member -NotePropertyName "revit-bridge" `
        -NotePropertyValue ([PSCustomObject]@{ command = $exePath; args = @() }) -Force
    $json | ConvertTo-Json -Depth 10 | Set-Content $claudeConfig -Encoding UTF8
    Write-Host "    Config updated" -ForegroundColor Green
} else {
    New-Item -ItemType Directory -Force -Path (Split-Path $claudeConfig) | Out-Null
    @{ mcpServers = @{ "revit-bridge" = @{ command = $exePath; args = @() } } } |
        ConvertTo-Json -Depth 5 | Set-Content $claudeConfig -Encoding UTF8
    Write-Host "    Config created" -ForegroundColor Green
}

# Done
Write-Host ""
Write-Host "  +=======================================+" -ForegroundColor Green
Write-Host "  |       Installation complete!          |" -ForegroundColor Green
Write-Host "  +=======================================+" -ForegroundColor Green
Write-Host ""
Write-Host "  Next steps:" -ForegroundColor White
Write-Host "  1. Open Revit -> 'Revit MCP' tab in ribbon"
Write-Host "  2. Restart Claude Desktop"
Write-Host "  3. In Claude chat: 'ping revit'"
Write-Host ""
Read-Host "  Press Enter to finish"

} catch {
    Write-Host ""
    Write-Host "  +=======================================+" -ForegroundColor Red
    Write-Host "  |         Installation Error            |" -ForegroundColor Red
    Write-Host "  +=======================================+" -ForegroundColor Red
    Write-Host ""
    Write-Host "  ERROR: $_" -ForegroundColor Red
    Write-Host ""
    Write-Host "  Tips:" -ForegroundColor Yellow
    Write-Host "  - Make sure you extracted the ZIP before running"
    Write-Host "  - Do NOT run from inside the ZIP file"
    Write-Host ""
    Read-Host "  Press Enter to close"
    exit 1
}
