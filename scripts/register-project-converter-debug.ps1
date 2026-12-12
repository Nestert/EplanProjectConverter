[CmdletBinding(SupportsShouldProcess)]
param(
    [ValidateSet('2.9', '2023', '2025', '2026')]
    [string]$EplanVersion = '2023',
    [ValidateSet('register', 'unregister')]
    [string]$Operation = 'register',
    [Alias('EplanBin')]
    [string]$EplanApiBin,
    [switch]$Package
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'eplan-versions.ps1')
. (Join-Path $PSScriptRoot 'project-converter-package.ps1')
$root = Split-Path -Parent $PSScriptRoot
if ($Package -or (Split-Path -Leaf $PSScriptRoot) -eq 'TOOLS') {
    Assert-ConverterPackage $root $EplanVersion
    $bin = Join-Path $root 'BIN'
}
else {
    $bin = Join-Path $root "artifacts\project-converter\$EplanVersion\Debug\build"
}

$installation = Resolve-ConverterInstallation $EplanVersion $EplanApiBin
$argument = '/unregister:Company.EplAddin.ProjectConverter'
if ($Operation -eq 'register') {
    Assert-ConverterBinaries $bin $EplanVersion
    $argument = "/register:$bin\Company.EplAddin.ProjectConverter.dll"
}
Invoke-ConverterRegistration $installation 'EplApiModuleAction' $argument -WhatIf:$WhatIfPreference
