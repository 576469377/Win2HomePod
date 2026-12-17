[CmdletBinding()]
param([Parameter(Mandatory=$true)][string]$Directory)
$ErrorActionPreference = 'Stop'

$kit = Join-Path $PSScriptRoot '..\packages\microsoft.windows.sdk.cpp\c\bin\10.0.26100.0\x64\signtool.exe'
if (!(Test-Path -LiteralPath $kit)) {
    $installed = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin'
    $kit = Get-ChildItem -Path "$installed\*\x64\signtool.exe" | Sort-Object FullName -Descending |
           Select-Object -First 1 -ExpandProperty FullName
}
if (!$kit) { throw 'SignTool not found. Run Driver\build-driver.ps1 first.' }

$inf = Join-Path $Directory 'Win2HomePod.inf'
$cat = Join-Path $Directory 'Win2HomePod.cat'
$sys = Join-Path $Directory 'Win2HomePod.sys'
$expected = (Get-FileHash -Algorithm SHA256 -LiteralPath "$PSScriptRoot\Win2HomePod.inf").Hash
if ((Get-FileHash -Algorithm SHA256 -LiteralPath $inf).Hash -ne $expected) {
    throw 'The INF does not match this source version.'
}
foreach ($file in @($inf,$sys)) {
    & $kit verify /kp /c $cat $file
    if ($LASTEXITCODE) { throw "Kernel signature or catalog membership check failed for $file." }
}
Write-Host 'PASS  Signature and catalog membership verified.'
