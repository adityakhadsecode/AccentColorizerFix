# Builds AccentColorizerFix.exe with the C# compiler that ships with Windows (.NET Framework 4.x).
# No Visual Studio or SDK needed.
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc  = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { throw "csc.exe not found at $csc (.NET Framework 4.x is required)" }
if (Get-Process AccentColorizerFix -ErrorAction SilentlyContinue) {
    throw "AccentColorizerFix is running and its exe is locked. Stop it first: Stop-Process -Name AccentColorizerFix"
}

& $csc /nologo /optimize /target:winexe `
    "/out:$(Join-Path $here 'AccentColorizerFix.exe')" `
    (Join-Path $here 'src\AccentColorizerFix.cs')
if ($LASTEXITCODE -ne 0) { throw "Build failed" }
Write-Host "Built $(Join-Path $here 'AccentColorizerFix.exe')"
