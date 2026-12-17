[CmdletBinding(SupportsShouldProcess=$true)]
param([Parameter(Mandatory=$true)][string]$ServerHome)
$ErrorActionPreference='Stop'

function Get-TextDigest([string]$Path) {
    $text=[IO.File]::ReadAllText($Path).Replace("`r`n","`n")
    $sha=[Security.Cryptography.SHA256]::Create()
    try {
        [BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($text))).Replace('-','')
    } finally { $sha.Dispose() }
}

$root=(Get-Item -LiteralPath $ServerHome -ErrorAction Stop).FullName
$settings=Join-Path $root 'server-settings.json'
$target=Join-Path $root 'tools\Start-ZePractice.ps1'
$source=Join-Path $PSScriptRoot 'Start-ZePractice.ps1'
if (!(Test-Path -LiteralPath $target -PathType Leaf) -or !(Test-Path -LiteralPath $settings -PathType Leaf)) {
    throw 'Choose the ZePractice directory containing server-settings.json and tools\Start-ZePractice.ps1.'
}
$old=Get-TextDigest $target
if ($old -eq (Get-TextDigest $source)) { Write-Output 'ZePanel launcher already installed.'; return }
# Original launcher in CyberMot-233/ZePractice at 04b35c5, normalized to LF.
if ($old -ne '3A7D98F370859A645B78266C61636B6A8C9CE4B1D1AA04FFF46235E2CFDA0199') {
    throw 'Unknown or customized launcher. No changes made. Compare the scripts and merge manually.'
}
$config=Get-Content -LiteralPath $settings -Raw -Encoding UTF8 | ConvertFrom-Json
$exe=Join-Path $config.GameRoot 'bin\win64\cs2.exe'
if (Get-Process -Name cs2 -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe }) {
    throw 'Stop the dedicated server first.'
}
if (!$PSCmdlet.ShouldProcess($target,'Back up and install ZePanel-compatible launcher')) { return }
$guard=[IO.File]::Open((Join-Path $root 'zepanel-launch.lock'),'OpenOrCreate','ReadWrite','None')
$temp=$target+'.'+[Guid]::NewGuid().ToString('N')+'.tmp'
$backup=$target+'.'+(Get-Date -Format 'yyyyMMdd-HHmmss-fff')+'.bak'
try {
    if ((Get-TextDigest $target) -ne $old) { throw 'Launcher changed during installation.' }
    [IO.File]::Copy($source,$temp,$false)
    [IO.File]::Replace($temp,$target,$backup)
    Write-Output ('Installed. Original launcher: '+$backup)
} finally {
    $guard.Dispose()
    if ([IO.File]::Exists($temp)) { [IO.File]::Delete($temp) }
}
