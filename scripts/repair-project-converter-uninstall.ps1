[CmdletBinding(SupportsShouldProcess)]
param(
    [Parameter(Mandatory=$true)][string]$PackageRoot,
    [string]$EplanApiBin
)

# Only for an existing Preview installation that survived normal unregistration.
# No EPLAN DLLs are loaded in PowerShell. The in-process script also checks the
# paths, identity and hashes of the actual registered assemblies before writing.
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'eplan-versions.ps1')
$installation = Resolve-ConverterInstallation '2023' $EplanApiBin
if ($installation.Version -ne '2023.0.3.19351') { throw 'Requires EPLAN 2023.0.3.19351.' }
$root = (Get-Item -LiteralPath $PackageRoot).FullName
if ($root -notmatch '^[A-Za-z]:\\' -or $root.Contains('"')) { throw 'Use the original local installation folder.' }
$manifest = @(Get-Content -LiteralPath (Join-Path $root 'SHA256SUMS.txt'))
foreach ($name in 'Company.EplAddin.ProjectConverter.dll', 'Company.EplanProjectConverter.Core.dll') {
    $file = Get-Item -LiteralPath (Join-Path $root "BIN\$name")
    $inputStream = $file.OpenRead()
    try { $hash = (Get-FileHash -InputStream $inputStream -Algorithm SHA256).Hash }
    finally { $inputStream.Dispose() }
    if ($file.VersionInfo.Comments -ne 'EPLAN 2023' -or $file.VersionInfo.FileVersion -notmatch '^1\.3\.0\.\d+$' -or
        $manifest -notcontains "$hash  BIN\$name") {
        throw "Expected the unchanged EPLAN 2023 Preview package. Check $name."
    }
}
$script = (Get-Item -LiteralPath (Join-Path $PSScriptRoot 'repair-project-converter-uninstall.cs')).FullName
if (!$PSCmdlet.ShouldProcess($root, 'Remove this converter registration from EPLAN 2023')) { return }
if (Get-Process -Name EPLAN -ErrorAction SilentlyContinue) { throw 'Close EPLAN before running recovery.' }

$id = [guid]::NewGuid().ToString('N')
$folder = Join-Path $env:LOCALAPPDATA "Company\EplanProjectConverter\uninstall\$id"
$result = Join-Path $folder 'result.txt'
if (Test-Path -LiteralPath $folder) { throw 'The recovery folder already exists.' }
Write-Host "Log and registration backups: $folder"
Write-Host 'Select your EPLAN license if asked. Leave EPLAN open until the result appears.'
$arguments = '/Variant:"Electric P8" ExecuteScript /ScriptFile:"{0}" /ConverterPackage:"{1}" /ConverterRequest:{2}' -f $script,$root,$id
$process = Start-Process -FilePath $installation.EplanExe -ArgumentList $arguments -PassThru
try {
    $watch = [Diagnostics.Stopwatch]::StartNew()
    do {
        if (Test-Path -LiteralPath $result -PathType Leaf) {
            $last = Get-Content -LiteralPath $result -Encoding UTF8 -Tail 1
            if ($last -eq 'REMOVED') {
                Write-Host 'Removed the converter entries. Close and restart EPLAN, then verify the registration report.'
                return
            }
            if ($last -like 'STOP *') { throw $last }
        }
        if ($process.HasExited -or $watch.Elapsed.TotalMinutes -ge 5) {
            throw "Removal not confirmed. Check EPLAN and $result before retrying."
        }
        Start-Sleep -Milliseconds 500
    } while ($true)
}
finally { $process.Dispose() }
