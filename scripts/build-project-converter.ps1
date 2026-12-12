param(
    [ValidateSet('2.9', '2023', '2025', '2026')]
    [string]$EplanVersion = '2023',
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug',
    [string]$EplanApiBin,
    [switch]$SkipTests,
    [switch]$EplanRuntimeSigned
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
. (Join-Path $PSScriptRoot 'eplan-versions.ps1')
$installation = Resolve-ConverterInstallation $EplanVersion $EplanApiBin
$EplanApiBin = $installation.BinPath
Write-Host "EPLAN $($installation.Version) API selected at $EplanApiBin"

$output = Join-Path $repoRoot "artifacts\project-converter\$EplanVersion\$Configuration\build"
New-Item -ItemType Directory -Force -Path $output | Out-Null
$framework = if ($EplanVersion -in '2025', '2026') { 'v4.8.1' } else { 'v4.7.2' }
$packs = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Reference Assemblies\Microsoft\Framework\.NETFramework'
$compilerRoot = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$projects = 'Company.EplanProjectConverter.Core', 'Company.EplAddin.ProjectConverter', 'Company.EplanProjectConverter.Tests'
$testExe = Join-Path $output 'Company.EplanProjectConverter.Tests.exe'

# Keep the explicit project file list authoritative for both compilers.
$inputs = foreach ($name in $projects) {
    $folder = if ($name.EndsWith('.Tests')) { 'tests' } else { 'src' }
    $directory = Join-Path $repoRoot "$folder\$name"
    [xml]$xml = Get-Content -LiteralPath (Join-Path $directory "$name.csproj") -Raw
    $compile = $xml.Project.ItemGroup.Compile | Where-Object { $_ }
    foreach ($source in Get-ChildItem -LiteralPath $directory -File -Filter '*.cs') {
        if ($source.Name -notin $compile.Include) { throw "Missing Compile entry for $($source.FullName)" }
    }

    $sources = foreach ($item in $compile) {
        # The only conditional Compile item is the Ribbon adapter, unavailable in 2.9.
        if ($EplanVersion -eq '2.9' -and $item.Include -eq '..\Shared\CompanyRibbon.cs') { continue }
        Join-Path $directory $item.Include
    }
    $references = foreach ($item in $xml.Project.ItemGroup.Reference) {
        if (!$item) { continue }
        $file = $item.Include + '.dll'
        if ($item.HintPath) { $file = Join-Path $EplanApiBin $file }
        if ($item.Include -in 'PresentationCore', 'WindowsBase') { $file = Join-Path $compilerRoot "WPF\$file" }
        "/reference:$file"
    }
    if ($name -ne $projects[0]) { $references += "/reference:$output\$($projects[0]).dll" }
    $type = $xml.Project.PropertyGroup[0].OutputType.ToLowerInvariant()
    $ext = if ($type -eq 'Exe') { 'exe' } else { 'dll' }
    [PSCustomObject]@{
        Directory = $directory; Sources = $sources; References = $references
        Type = $type; Binary = "$name.$ext"; Symbols = "$name.pdb"
    }
}

if (Test-Path -LiteralPath (Join-Path $packs "$framework\mscorlib.dll")) {
    $msbuild = Get-Command msbuild.exe -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty Source
    if (!$msbuild) { $msbuild = Join-Path $compilerRoot 'MSBuild.exe' }
    $solution = Join-Path $repoRoot 'EplanProjectConverter.sln'
    & $msbuild $solution /nologo /m /t:Rebuild "/p:Configuration=$Configuration" /p:Platform=x64 `
        "/p:EplanVersion=$EplanVersion" "/p:EplanApiBin=$EplanApiBin" "/p:EplanRuntimeSigned=$($EplanRuntimeSigned.IsPresent)"
    if ($LASTEXITCODE) { throw "MSBuild failed with exit code $LASTEXITCODE." }
    foreach ($project in $inputs) {
        $bin = Join-Path $project.Directory "bin\x64\$EplanVersion\$Configuration"
        $outputs = @($project.Binary)
        if ($Configuration -eq 'Debug') { $outputs += $project.Symbols }
        foreach ($file in $outputs) {
            Copy-Item -LiteralPath (Join-Path $bin $file) -Destination $output -Force
        }
    }
}
else {
    Write-Warning "Targeting pack $framework not found. Using the local Framework compiler for source/API verification."
    $compiler = Join-Path $compilerRoot 'csc.exe'
    $symbols = 'TRACE,EPLAN' + $EplanVersion.Replace('.', '')
    if ($EplanRuntimeSigned) { $symbols += ',EPLAN_RUNTIME_SIGNED' }
    if ($Configuration -eq 'Debug') {
        $symbols += ',DEBUG'
        $options = '/debug+', '/optimize-'
    }
    else {
        $options = '/debug-', '/optimize+'
    }
    foreach ($project in $inputs) {
        $target = Join-Path $output $project.Binary
        & $compiler /nologo /codepage:65001 /langversion:5 /platform:x64 "/target:$($project.Type)" $options "/define:$symbols" `
            "/out:$target" $project.References $project.Sources
        if ($LASTEXITCODE) { throw "Compilation failed for $($project.Binary)." }
    }
}

if (!$SkipTests) {
    & $testExe
    if ($LASTEXITCODE) { throw "Tests failed with exit code $LASTEXITCODE." }
}
Write-Host "Project Converter build completed at $output"
