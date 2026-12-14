# Installs AccentColorizerFix: saves templates, replaces AccentColorizer-E11 at logon, starts it.
# Undo: run uninstall.ps1 in this folder.
$here    = Split-Path -Parent $MyInvocation.MyCommand.Path
$startup = [Environment]::GetFolderPath('Startup')
$e11Lnk  = Join-Path $startup 'AccentColorizer-E11.exe.lnk'
$parked  = Join-Path $here 'disabled-startup'
$exe     = Join-Path $here 'AccentColorizerFix.exe'

# 0. Build if needed, and save clean templates on first install.
if (-not (Test-Path $exe)) { & (Join-Path $here 'build.ps1') }
if (-not (Test-Path (Join-Path $here 'templates'))) {
    Write-Host "Saving icon templates. The icons must be the stock Windows blue ones right now."
    Start-Process $exe -ArgumentList '-snapshot' -WorkingDirectory $here -Wait
}

# 1. Take the old E11 out of startup (kept here, not deleted, so it can be restored).
if (Test-Path $e11Lnk) {
    New-Item -ItemType Directory -Force $parked | Out-Null
    Move-Item $e11Lnk $parked -Force
    Write-Host "Moved E11 startup shortcut to $parked"
}
Get-Process AccentColorizer-E11 -ErrorAction SilentlyContinue | Stop-Process -Force

# 2. Start AccentColorizerFix at every logon.
$sh  = New-Object -ComObject WScript.Shell
$lnk = $sh.CreateShortcut((Join-Path $startup 'AccentColorizerFix.lnk'))
$lnk.TargetPath       = Join-Path $here 'AccentColorizerFix.exe'
$lnk.WorkingDirectory = $here
$lnk.Save()
Write-Host "Added AccentColorizerFix to startup"

# 3. Start it now.
if (-not (Get-Process AccentColorizerFix -ErrorAction SilentlyContinue)) {
    Start-Process (Join-Path $here 'AccentColorizerFix.exe') -WorkingDirectory $here
}
Start-Sleep 3
Get-ChildItem $startup | Select-Object Name
Get-Process AccentColorizerFix -ErrorAction SilentlyContinue | Select-Object Id, Path
