[CmdletBinding(SupportsShouldProcess)]
param(
    [ValidateSet('2.9', '2023', '2025', '2026')]
    [string]$EplanVersion = '2023',
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug',
    [ValidateSet('register', 'unregister')]
    [string]$Operation = 'register',
    [Alias('EplanBin')]
    [string]$EplanApiBin,
    [string]$InstallFile
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'eplan-versions.ps1')
. (Join-Path $PSScriptRoot 'project-converter-package.ps1')
if (!$InstallFile) {
    $repoRoot = Split-Path -Parent $PSScriptRoot
    $InstallFile = Join-Path $repoRoot "artifacts\project-converter\$EplanVersion\$Configuration\addon\Company.EplanProjectConverter\1.3.0\CFG\install.xml"
}
$file = Get-Item -LiteralPath $InstallFile
$root = $file.Directory.Parent.FullName
if ($file.FullName -ne (Join-Path $root 'CFG\install.xml')) { throw 'Expected the package CFG\install.xml.' }
Assert-ConverterPackage $root $EplanVersion
$installation = Resolve-ConverterInstallation $EplanVersion $EplanApiBin
$action = if ($Operation -eq 'register') { 'XSettingsRegisterAction' } else { 'XSettingsUnregisterAction' }
Invoke-ConverterRegistration $installation $action "/InstallFile:$($file.FullName)" -WhatIf:$WhatIfPreference
