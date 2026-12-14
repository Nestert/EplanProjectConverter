param(
    [ValidateSet('2.9', '2023', '2025', '2026')]
    [string]$EplanVersion = '2023',
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug'
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'project-converter-package.ps1')
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$repoRoot = Split-Path -Parent $PSScriptRoot
$prefix = 'Company.EplanProjectConverter/1.3.0'
$source = Join-Path $repoRoot "artifacts\project-converter\$EplanVersion\$Configuration\addon\$prefix"
Assert-ConverterPackage $source $EplanVersion
$folder = Join-Path $repoRoot 'artifacts\distribution'
New-Item -ItemType Directory -Path $folder -Force | Out-Null
$name = "Company.EplanProjectConverter-1.3.0-preview.12-EPLAN$EplanVersion-$Configuration.zip"
$zip = Join-Path $folder $name
$stream = [IO.File]::Create($zip)
try {
    $archive = New-Object IO.Compression.ZipArchive($stream, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($file in Get-ChildItem -LiteralPath $source -Recurse -File | Sort-Object FullName) {
            $relative = $file.FullName.Substring($source.Length + 1).Replace('\', '/')
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $file.FullName, "$prefix/$relative") | Out-Null
        }
    }
    finally { $archive.Dispose() }
}
finally { $stream.Dispose() }

$hash = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash
"$hash  $name" | Set-Content -LiteralPath "$zip.sha256" -Encoding ASCII
Write-Host "Project Converter ZIP $zip"
Write-Host "SHA256 $hash"
