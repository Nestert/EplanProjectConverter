param(
    [ValidateSet('2.9', '2023', '2025', '2026')]
    [string]$EplanVersion = '2023',
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug'
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'project-converter-package.ps1')
$repoRoot = Split-Path -Parent $PSScriptRoot
$base = Join-Path $repoRoot "artifacts\project-converter\$EplanVersion\$Configuration"
$build = Join-Path $base 'build'
$template = Join-Path $repoRoot 'packaging\Company.EplanProjectConverter\1.3.0'
$destination = Join-Path $base 'addon\Company.EplanProjectConverter\1.3.0'
Assert-ConverterBinaries $build $EplanVersion

$files = 'CFG\install.xml', 'INSTALL.cmd', 'UNINSTALL.cmd', 'INSTALL-RU.txt'
$tools = 'eplan-versions.ps1', 'project-converter-package.ps1', 'register-project-converter-debug.ps1'
if ($EplanVersion -in '2023', '2026') { $tools += 'inspect-project-converter-registration.cs' }
if ($EplanVersion -eq '2023') {
    $files += 'REPAIR-UNINSTALL.cmd'
    $tools += 'repair-project-converter-uninstall.cs', 'repair-project-converter-uninstall.ps1'
}
$binaries = 'Company.EplAddin.ProjectConverter.dll', 'Company.EplanProjectConverter.Core.dll'
if ($Configuration -eq 'Debug') {
    $binaries += 'Company.EplAddin.ProjectConverter.pdb', 'Company.EplanProjectConverter.Core.pdb'
}
$expected = $files + @($tools | ForEach-Object { "TOOLS\$_" }) + @($binaries | ForEach-Object { "BIN\$_" })
foreach ($subdir in 'BIN', 'CFG', 'TOOLS') {
    New-Item -ItemType Directory -Path (Join-Path $destination $subdir) -Force | Out-Null
}
foreach ($file in Get-ChildItem -LiteralPath $destination -Recurse -File) {
    if ($file.Name -ne 'SHA256SUMS.txt' -and $file.FullName.Substring($destination.Length + 1) -notin $expected) {
        throw "Unexpected file in staging directory: $($file.FullName)"
    }
}

foreach ($file in $binaries) {
    Copy-Item -LiteralPath (Join-Path $build $file) -Destination (Join-Path $destination 'BIN') -Force
}
foreach ($tool in $tools) {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $tool) -Destination (Join-Path $destination 'TOOLS') -Force
}
$location = if ($EplanVersion -eq '2.9') { 'меню Utilities' } else { 'группе «Плагины → Инструменты проекта»' }
foreach ($file in $files) {
    $text = [IO.File]::ReadAllText((Join-Path $template $file))
    $text = $text.Replace('@EPLAN_VERSION@', $EplanVersion).Replace('@CONFIGURATION@', $Configuration).Replace('@COMMAND_LOCATION@', $location)
    [IO.File]::WriteAllText((Join-Path $destination $file), ($text -replace '\r?\n', "`r`n"))
}
$checksums = Get-ConverterChecksums $destination
$checksums | Set-Content -LiteralPath (Join-Path $destination 'SHA256SUMS.txt') -Encoding ASCII
Assert-ConverterPackage $destination $EplanVersion
Write-Host "Project Converter add-on staged at $destination"
