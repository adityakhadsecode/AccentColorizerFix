# Reverts install.ps1: stops AccentColorizerFix, removes its startup entry, puts E11 back.
$here    = Split-Path -Parent $MyInvocation.MyCommand.Path
$startup = [Environment]::GetFolderPath('Startup')
Get-Process AccentColorizerFix -ErrorAction SilentlyContinue | Stop-Process -Force
Remove-Item (Join-Path $startup 'AccentColorizerFix.lnk') -ErrorAction SilentlyContinue
$parked = Join-Path $here 'disabled-startup\AccentColorizer-E11.exe.lnk'
if (Test-Path $parked) { Move-Item $parked $startup -Force; Write-Host "Restored E11 startup shortcut" }
