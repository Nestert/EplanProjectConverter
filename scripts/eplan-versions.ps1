# Used by both the repository and standalone Project Converter packages.
function Resolve-ConverterInstallation {
    param(
        [ValidateSet('2.9', '2023', '2025', '2026')]
        [string]$EplanVersion,
        [string]$EplanApiBin
    )

    if ([string]::IsNullOrWhiteSpace($EplanApiBin)) {
        $root = Join-Path ([Environment]::GetFolderPath('ProgramFiles')) 'EPLAN\Platform'
        $candidates = foreach ($folder in Get-ChildItem -LiteralPath $root -Directory -ErrorAction SilentlyContinue) {
            $bin = Join-Path $folder.FullName 'Bin'
            if (!(Test-Path -LiteralPath (Join-Path $bin 'EPLAN.exe') -PathType Leaf)) { continue }
            try {
                Resolve-ConverterInstallation $EplanVersion $bin
            }
            catch {
                Write-Verbose $_.Exception.Message
            }
        }
        $best = $candidates | Sort-Object { [version]$_.Version } -Descending | Select-Object -First 1
        if (!$best) { throw "Complete EPLAN $EplanVersion installation not found. Specify -EplanApiBin." }
        return $best
    }

    $bin = (Get-Item -LiteralPath $EplanApiBin -ErrorAction Stop).FullName
    $exe = Join-Path $bin 'EPLAN.exe'
    $api = 'AF', 'Base', 'DataModel', 'Gui', 'HEServices', 'MasterData', 'Starter' |
        ForEach-Object { Join-Path $bin "Eplan.EplApi.$($_)u.dll" }
    foreach ($file in @($exe) + $api) {
        $version = (Get-Item -LiteralPath $file -ErrorAction Stop).VersionInfo.ProductVersion
        if ($version -notlike "$EplanVersion.*") {
            throw "EPLAN version mismatch. Expected $EplanVersion.*, found '$version' in $file"
        }
    }
    return [PSCustomObject]@{
        Version = (Get-Item -LiteralPath $exe).VersionInfo.ProductVersion
        BinPath = $bin
        EplanExe = $exe
    }
}
