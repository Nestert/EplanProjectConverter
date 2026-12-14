# Shared checks for staging, ZIP creation and registration. Do not load add-in
# assemblies into PowerShell. Read the family stamp from AssemblyDescription.
function Assert-ConverterBinaries {
    param([string]$Bin, [string]$EplanVersion)

    foreach ($name in 'Company.EplAddin.ProjectConverter.dll', 'Company.EplanProjectConverter.Core.dll') {
        $file = Get-Item -LiteralPath (Join-Path $Bin $name) -ErrorAction Stop
        if ($file.VersionInfo.Comments -ne "EPLAN $EplanVersion" -or $file.VersionInfo.FileVersion -ne '1.3.0.13') {
            throw "Project Converter binary version mismatch in $file"
        }
    }
}

function Get-ConverterChecksums {
    param([string]$Root)

    $manifest = Join-Path $Root 'SHA256SUMS.txt'
    Get-ChildItem -LiteralPath $Root -File -Recurse | Sort-Object FullName | ForEach-Object {
        if ($_.FullName -ne $manifest) {
            # Windows PowerShell 5.1 skips Get-FileHash path resolution under -WhatIf.
            $stream = $_.OpenRead()
            try { $hash = (Get-FileHash -InputStream $stream -Algorithm SHA256).Hash }
            finally { $stream.Dispose() }
            "$hash  $($_.FullName.Substring($Root.Length + 1))"
        }
    }
}

function Assert-ConverterPackage {
    param([string]$Root, [string]$EplanVersion)

    [xml]$xml = Get-Content -LiteralPath (Join-Path $Root 'CFG\install.xml') -Raw
    if ($xml.SelectSingleNode("//Setting[@name='Versions']/Val").InnerText -ne "$EplanVersion.*" -or
        $xml.SelectSingleNode("//Setting[@name='Version']/Val").InnerText -ne '1.3.0' -or
        $xml.SelectSingleNode("//Setting[@name='CompanyEplanProjectConverter']/Val").InnerText -ne 'Company.EplAddin.ProjectConverter') {
        throw "Project Converter package version mismatch. Expected EPLAN $EplanVersion.*"
    }

    Assert-ConverterBinaries (Join-Path $Root 'BIN') $EplanVersion
    $expected = @(Get-Content -LiteralPath (Join-Path $Root 'SHA256SUMS.txt'))
    $actual = @(Get-ConverterChecksums $Root)
    if (Compare-Object $expected $actual) { throw "Project Converter checksum mismatch in $Root" }
    if (@(Get-ChildItem -LiteralPath $Root -File -Recurse -Filter '*.dll').Count -ne 2) {
        throw 'The package must contain only the converter add-in and Core DLLs.'
    }
}

function Invoke-ConverterRegistration {
    [CmdletBinding(SupportsShouldProcess)]
    param($Installation, [string]$Action, [string]$Argument)

    if ($PSCmdlet.ShouldProcess($Installation.EplanExe, "$Action $Argument")) {
        if (Get-Process -Name EPLAN -ErrorAction SilentlyContinue) {
            throw 'Close all EPLAN windows before changing registration.'
        }
        $LASTEXITCODE = $null
        & $Installation.EplanExe '/Variant:Electric P8' $Action $Argument
        if ($LASTEXITCODE) { throw "EPLAN returned exit code $LASTEXITCODE." }
        Write-Host 'Registration request sent. Complete any license prompts, close EPLAN and restart it normally.'
    }
}
