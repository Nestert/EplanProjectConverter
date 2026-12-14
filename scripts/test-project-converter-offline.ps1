# Run in a separate x64 Windows PowerShell process. No EPLAN process or registration required.
param(
    [Parameter(Mandatory=$true)][string]$Archive,
    [ValidateSet('Debug','Release')][string]$Configuration='Debug',
    [string]$EplanApiBin
)
$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
. (Join-Path $PSScriptRoot 'eplan-versions.ps1')
$bin = (Resolve-ConverterInstallation '2023' $EplanApiBin).BinPath
$source = (Resolve-Path -LiteralPath $Archive).Path
$env:PATH = "$bin;$env:PATH"
Add-Type -AssemblyName System.Windows.Forms
foreach ($name in 'Base','AF','Gui','DataModel','HEServices','MasterData','Starter') {
    [void][Reflection.Assembly]::LoadFrom((Join-Path $bin "Eplan.EplApi.$($name)u.dll"))
}
$output = Join-Path $repoRoot "artifacts\project-converter\2023\$Configuration\build"
$assembly = [Reflection.Assembly]::LoadFrom((Join-Path $output 'Company.EplAddin.ProjectConverter.dll'))
$type = $assembly.GetType('Company.EplAddin.ProjectConverter.ConverterForm',$true)
$testFolder = Join-Path $output ('form-' + [Guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($testFolder)
$form = $null
$flags = [Reflection.BindingFlags]'NonPublic,Instance'
function Get-ConverterTestField([string]$key) { $type.GetField($key,$flags).GetValue($form) }
function Get-ConverterTestProperty([string]$key) { $type.GetProperty($key,$flags).GetValue($form,$null) }
function Assert-ConverterOffline {
    if (((Get-ConverterTestField '_versions') -join ',') -ne '2023' -or
        (Get-ConverterTestField '_target').Text -ne '2023' -or
        !(Get-ConverterTestProperty 'Offline') -or (Get-ConverterTestProperty 'Remote') -or
        !(Get-ConverterTestField '_start').Enabled) {
        throw ("Unexpected offline state. " + (Get-ConverterTestField '_output').Text)
    }
}
try {
    $form = [Activator]::CreateInstance($type,@([IntPtr]::Zero,[string]$testFolder))
    if (((Get-ConverterTestField '_versions') -join ',') -ne '2023') { throw 'Early platform discovery' }
    (Get-ConverterTestField '_destination').Text = $testFolder
    $type.GetMethod('ReadArchive',$flags).Invoke($form,@($source))
    $watch = [Diagnostics.Stopwatch]::StartNew()
    while (!(Get-ConverterTestField '_archive').Enabled -and $watch.Elapsed.TotalSeconds -lt 30) {
        [Windows.Forms.Application]::DoEvents()
        Start-Sleep -Milliseconds 60
    }
    if (!(Get-ConverterTestField '_archive').Enabled) { throw 'Archive metadata timeout' }
    Write-Output (Get-ConverterTestField '_details').Text
    Assert-ConverterOffline
    $work = Get-ConverterTestField '_workInDestination'
    if ($work.Checked) { throw 'Workspace must be opt-in' }
    $work.Checked = $true
    (Get-ConverterTestField '_destination').Text = (Join-Path $testFolder 'alternate')
    if ($work.Checked) { throw 'Changed destination retained consent' }
    $work.Checked = $true
    (Get-ConverterTestField '_offline').Checked = $false
    if ($work.Checked) { throw 'Direct exchange inherited temporary folder' }
    if ('2026' -in (Get-ConverterTestField '_versions')) {
        if (Get-ConverterTestProperty 'Remote') { throw 'Helper selected despite local 2026' }
        (Get-ConverterTestField '_useHelper').Checked = $true
    }
    if (!(Get-ConverterTestProperty 'Remote') -or (Get-ConverterTestField '_start').Enabled) {
        throw 'Explicit helper requires a shared folder'
    }
    (Get-ConverterTestField '_offline').Checked = $true
    Assert-ConverterOffline
    $work.Checked = $true
    $type.GetMethod('ResetSource',$flags).Invoke($form,@())
    if ($work.Checked) { throw 'New archive retained workspace selection' }
    if ((Get-ConverterTestField '_start').Enabled) { throw 'Reset failed' }
    Write-Output 'PASS Offline form, explicit helper, reset'
}
finally {
    if ($form) { $form.Dispose() }
    if ([IO.Directory]::GetFileSystemEntries($testFolder).Length -eq 0) {
        [IO.Directory]::Delete($testFolder,$false)
    }
}
