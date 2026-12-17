param([Parameter(Mandatory=$true)][string]$InstallHome,[string]$CompiledRoot,[string]$Project,[string]$Map)
$ErrorActionPreference='Stop'
$guard=[IO.File]::Open((Join-Path $InstallHome 'zepanel-launch.lock'),'OpenOrCreate','ReadWrite','None')
$log=Join-Path $InstallHome 'zepanel-launch.log'
$utf8=[Text.UTF8Encoding]::new($false)
function Log-Line([string]$line){
 if($line -match '(?i)password|rcon_password|sv_setsteamaccount|api.?key|token'){ $line='Private setting omitted.' }
 [IO.File]::AppendAllText($log,((Get-Date -Format 'MM/dd HH:mm:ss')+' '+$line+"`r`n"),$utf8)
}
try{
 [IO.File]::WriteAllText($log,'',$utf8)
 Log-Line 'ZePanel: starting dedicated server'
 if($Project){
  & (Join-Path $PSScriptRoot 'Start-Solo.ps1') -InstallHome $InstallHome -CompiledRoot $CompiledRoot -Project $Project -Map $Map *>&1 | ForEach-Object {Log-Line $_}
 }else{
  & (Join-Path $InstallHome 'tools\Start-ZePractice.ps1') -Hidden *>&1 | ForEach-Object {Log-Line $_}
 }
 $code=$LASTEXITCODE
 if($code -ne 0){Log-Line ('Error: server exit code '+$code)}
 exit $code
}catch{
 Log-Line ('Error: '+$_.Exception.Message)
 exit 1
}finally{$guard.Dispose()}
