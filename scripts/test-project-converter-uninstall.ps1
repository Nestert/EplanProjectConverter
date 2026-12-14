param([string]$EplanApiBin)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'eplan-versions.ps1')
$bin = (Resolve-ConverterInstallation '2023' $EplanApiBin).BinPath
$code = Join-Path $PSScriptRoot 'repair-project-converter-uninstall.cs'
$checker = Join-Path $PSScriptRoot '..\tests\registration\UninstallTests.cs'
$dir = Join-Path ([IO.Path]::GetTempPath()) ('converter-check-' + [guid]::NewGuid().ToString('N'))
$test = Join-Path $dir 'UninstallTests.exe'
[void][IO.Directory]::CreateDirectory($dir)
try {
    & "$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /langversion:5 /platform:x64 "/out:$test" `
        "/r:$bin\Eplan.EplApi.Baseu.dll" "/r:$bin\Eplan.EplApi.AFu.dll" $code $checker
    if ($LASTEXITCODE) { throw 'Unable to build registration tests.' }
    & $test
    if ($LASTEXITCODE) { throw 'Registration tests failed.' }
}
finally {
    if (Test-Path -LiteralPath $test) { Remove-Item -LiteralPath $test }
    [IO.Directory]::Delete($dir, $false)
}
