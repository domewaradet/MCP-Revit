@echo off
powershell -NoProfile -ExecutionPolicy Bypass -Command ^
  "$root = Join-Path $env:APPDATA 'Autodesk\Revit\Addins';" ^
  "$removed = 0;" ^
  "foreach ($v in '2024','2025') {" ^
  "  $d = Join-Path $root \"$v\RevitMcpAddin\";" ^
  "  $m = Join-Path $root \"$v\RevitMcpAddin.addin\";" ^
  "  if (Test-Path $d) { Remove-Item $d -Recurse -Force; Write-Host \"[$v] Removed folder\"; $removed++ };" ^
  "  if (Test-Path $m) { Remove-Item $m -Force; Write-Host \"[$v] Removed manifest\" };" ^
  "};" ^
  "if ($removed -eq 0) { Write-Host 'Nothing to uninstall.' } else { Write-Host \"Uninstall complete: $removed version(s).\" }"
echo.
pause
