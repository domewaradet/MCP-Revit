# RevitMCP Tools - Claude Desktop setup
# Called by setup_claude.bat (or run directly with: powershell -ExecutionPolicy Bypass -File setup_claude.ps1)

$ErrorActionPreference = 'Stop'

Write-Host "============================================================"
Write-Host "  RevitMCP Tools | Claude Desktop Setup"
Write-Host "============================================================"
Write-Host ""

$installDir   = Join-Path $env:APPDATA 'RevitMcpTools'
$serverSrc    = Join-Path $PSScriptRoot 'server.py'
$serverDest   = Join-Path $installDir 'server.py'
$claudeDir    = Join-Path $env:APPDATA 'Claude'
$claudeConfig = Join-Path $claudeDir 'claude_desktop_config.json'

# -- 1. Check uv --------------------------------------------------------------
Write-Host "[1/4]  Checking uv..."
$uv = Get-Command uv -ErrorAction SilentlyContinue
if (-not $uv) {
    Write-Host "       uv not found. Installing..."
    try {
        Invoke-RestMethod https://astral.sh/uv/install.ps1 | Invoke-Expression
        $env:Path = "$env:USERPROFILE\.local\bin;$env:Path"
        $uv = Get-Command uv -ErrorAction SilentlyContinue
    } catch {}
    if (-not $uv) {
        Write-Host ""
        Write-Host "  ERROR: Could not install uv automatically."
        Write-Host "  Install manually: https://docs.astral.sh/uv/getting-started/installation/"
        exit 1
    }
    Write-Host "       uv installed OK"
} else {
    Write-Host "       uv found OK"
}
Write-Host ""

# -- 2. Copy server.py --------------------------------------------------------
Write-Host "[2/4]  Installing MCP server..."
if (-not (Test-Path $serverSrc)) {
    Write-Host "  ERROR: server.py not found next to this script."
    exit 1
}
New-Item -ItemType Directory -Force -Path $installDir | Out-Null
Copy-Item $serverSrc $serverDest -Force
Write-Host "       Installed to: $serverDest"
Write-Host ""

# -- 3. Check Claude Desktop --------------------------------------------------
Write-Host "[3/4]  Checking Claude Desktop..."
if (-not (Test-Path $claudeDir)) {
    Write-Host ""
    Write-Host "  ERROR: Claude Desktop is not installed."
    Write-Host "  Download: https://claude.ai/download"
    exit 1
}
Write-Host "       Claude Desktop found OK"
Write-Host ""

# -- 4. Update config ----------------------------------------------------------
Write-Host "[4/4]  Updating Claude Desktop config..."

if (Test-Path $claudeConfig) {
    # Backup first
    Copy-Item $claudeConfig "$claudeConfig.bak" -Force
    $cfg = Get-Content $claudeConfig -Raw | ConvertFrom-Json
} else {
    $cfg = [PSCustomObject]@{}
}

if (-not $cfg.PSObject.Properties['mcpServers']) {
    $cfg | Add-Member -NotePropertyName 'mcpServers' -NotePropertyValue ([PSCustomObject]@{})
}

$entry = [PSCustomObject]@{
    command = 'uv'
    args    = @('run', '--with', 'mcp[cli]', '--with', 'httpx', '--with', 'ezdxf', $serverDest)
}

if ($cfg.mcpServers.PSObject.Properties['revit-bridge']) {
    $cfg.mcpServers.'revit-bridge' = $entry
} else {
    $cfg.mcpServers | Add-Member -NotePropertyName 'revit-bridge' -NotePropertyValue $entry
}

# Write UTF-8 WITHOUT BOM (Claude cannot parse a BOM'ed JSON file)
$json = $cfg | ConvertTo-Json -Depth 10
[System.IO.File]::WriteAllText($claudeConfig, $json, (New-Object System.Text.UTF8Encoding $false))
Write-Host "       Config updated: $claudeConfig"
Write-Host "       (backup saved as claude_desktop_config.json.bak)"
Write-Host ""

Write-Host "============================================================"
Write-Host "  Claude setup complete!"
Write-Host ""
Write-Host "  Next steps:"
Write-Host "  1. Open Revit (must be running for Claude to connect)"
Write-Host "  2. FULLY restart Claude Desktop:"
Write-Host "     - Right-click Claude icon in system tray > Quit"
Write-Host "     - (closing the window is NOT enough)"
Write-Host "  3. In Claude, type: ping revit"
Write-Host "============================================================"
