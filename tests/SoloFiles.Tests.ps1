#requires -Version 5.1
param([string]$Tools=(Join-Path (Split-Path $PSScriptRoot) 'source'))
$ErrorActionPreference='Stop'
$root=Join-Path ([IO.Path]::GetTempPath()) ('ZePanel-Solo-'+[guid]::NewGuid().ToString('N'))
$client=Join-Path $root 'Steam game'
$server=Join-Path $root 'Dedicated game'
$compiled=Join-Path $client 'csgo_addons'
$project=Join-Path $compiled 'harbor'
$install=Join-Path $root 'practice'
$journal=Join-Path $install 'zepanel-solo.links'
$argsSolo=@{InstallHome=$install; CompiledRoot=$compiled; Project='harbor'; Map='ze_ship'}
$solo=Join-Path $Tools 'Start-Solo.ps1'
function Put([string]$path,[string]$value){
 [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path)) | Out-Null
 [IO.File]::WriteAllText($path,$value)
}
function Check([bool]$ok,[string]$name){
 if(!$ok){throw "FAIL $name"}
 Write-Host "PASS $name"
}
function Package([string]$path){
 Put $path ''
 $writer=[IO.BinaryWriter]::new([IO.File]::OpenWrite($path))
 try{$writer.Write(0x55AA1234);$writer.Write(2);$writer.Write(1);$writer.BaseStream.SetLength(256)}finally{$writer.Dispose()}
}
function Reject([scriptblock]$action,[string]$message){
 try{& $action}catch{if($_.Exception.Message -match $message){return};throw}
 throw "Expected failure: $message"
}
try{
 foreach($game in @($client,$server)){
  Put "$game\bin\win64\cs2.exe" ''
  Put "$game\csgo\gameinfo.gi" 'unchanged'
  Put "$game\csgo\maps\built_in.vpk" 'other'
 }
 Put "$install\server-settings.json" (@{GameRoot=$server}|ConvertTo-Json)
 Put "$server\csgo\cfg\ze-practice\server.cfg" 'sv_lan 0'
 Put "$server\csgo\maps\ze_ship.vpk" 'previous'
 Package "$project\maps\ze_ship.vpk"
 Package "$project\maps\ze_ship_skybox.vpk"
 Package "$project\maps\unrelated.vpk"
 Put "$project\models\ship\door.vmdl_c" 'model'
 Put "$project\materials\ship\wood.vmat_c" 'wood'
 Put "$project\maps\scripts\ship.vjs_c" 'boss'
 Put "$project\cfg\server.cfg" 'not an asset'
 Put "$project\bin\bad.vmdl_c" 'not an asset'
 Put "$client\csgo\materials\ship\wood.vmat_c" 'wood'
 $stub=Join-Path $install 'tools\Start-ZePractice.ps1'
 Put $stub @'
param([switch]$LocalMap,$Map,$SoloAddon,$SoloProject,[switch]$Hidden)
if(!$LocalMap -or $SoloProject -ne 'harbor' -or $Map -ne 'ze_ship'){throw 'bad arguments'}
$testRoot=Split-Path (Split-Path $PSScriptRoot)
foreach($dir in @("$testRoot\Steam game","$testRoot\Dedicated game")){
 foreach($rel in @('maps\ze_ship.vpk','maps\ze_ship_skybox.vpk','models\ship\door.vmdl_c','materials\ship\wood.vmat_c','maps\scripts\ship.vjs_c')){
  if(![IO.File]::Exists("$dir\csgo\$rel")){throw "missing $rel"}
 }
 foreach($rel in @('maps\unrelated.vpk','cfg\server.cfg','bin\bad.vmdl_c')){
  if([IO.File]::Exists("$dir\csgo\$rel")){throw "unwanted $rel"}
 }
}
if($failLaunch){throw 'simulated launch failure'}
exit 0
'@
 $failLaunch=$false
 & $solo @argsSolo
 Check ($LASTEXITCODE -eq 0 -and !(Test-Path $journal)) 'dual deployment: map, skybox, loose assets, unrelated files excluded'
 Check (([IO.File]::ReadAllText("$server\csgo\maps\ze_ship.vpk") -eq 'previous') -and !(Test-Path "$client\csgo\maps\ze_ship.vpk")) 'server backup restored, client map removed'
 Check ((Test-Path "$client\csgo\materials\ship\wood.vmat_c") -and !(Test-Path "$client\csgo\models") -and (Test-Path "$project\models\ship\door.vmdl_c")) 'reuse identical file and preserve compiled source'
 $failLaunch=$true
 Reject { & $solo @argsSolo } 'simulated launch failure'
 Check (!(Test-Path $journal) -and !(Test-Path "$client\csgo\maps\ze_ship.vpk") -and !(Test-Path "$server\csgo\models")) 'rollback on launcher failure'
 Put "$client\csgo\maps\ze_ship.vpk" 'mine'
 Reject { & $solo @argsSolo } 'Different file already exists'
 Check (([IO.File]::ReadAllText("$client\csgo\maps\ze_ship.vpk") -eq 'mine') -and !(Test-Path $journal)) 'different client VPK is never overwritten'
 [IO.File]::Delete("$client\csgo\maps\ze_ship.vpk")
 Put "$install\server-settings.json" (@{GameRoot=$server;AssetMounts=@('csgo_addons/old')}|ConvertTo-Json)
 Put "$server\csgo_addons\old\maps\ze_ship.vpk" 'different mounted VPK'
 Reject { & $solo @argsSolo } 'Different file already exists'
 Check (([IO.File]::ReadAllText("$server\csgo\maps\ze_ship.vpk") -eq 'previous') -and !(Test-Path $journal)) 'legacy server mount cannot replace selected map'
 Put "$install\server-settings.json" (@{GameRoot=$server}|ConvertTo-Json)
 Put "$client\csgo\models\ship\door.vmdl_c" 'my model'
 Reject { & $solo @argsSolo } 'Different file already exists'
 Check (([IO.File]::ReadAllText("$client\csgo\models\ship\door.vmdl_c") -eq 'my model') -and !(Test-Path "$client\csgo\maps\ze_ship.vpk") -and !(Test-Path $journal)) 'asset conflict aborts before deploying either VPK'
 $tag='zepanel_'+[guid]::NewGuid().ToString('N')
 $staged=Join-Path $server "csgo_addons\$tag"
 [IO.Directory]::CreateDirectory("$staged\maps") | Out-Null
 [IO.File]::Copy("$project\maps\ze_ship.vpk","$staged\maps\ze_ship.vpk")
 [ZePanel.SoloFiles]::Prepare($install,$server,$compiled,'harbor','ze_ship',$tag)
 $plan=[IO.File]::ReadAllText($journal)
 [IO.File]::AppendAllText($journal,"C`tmodels\..\bad.vmdl_c`t000000000000000000000000`t-`r`n")
 Reject { & $solo -InstallHome $install -CompiledRoot $compiled -RestoreOnly } 'Invalid solo file record'
 Check ((Test-Path "$client\csgo\maps\ze_ship.vpk") -and (Test-Path "$server\csgo\maps\ze_ship.vpk") -and (Test-Path $journal)) 'malformed journal rejected before any changes'
 [IO.File]::WriteAllText($journal,$plan)
 $locked=[IO.File]::OpenRead("$client\csgo\maps\ze_ship.vpk")
 try {
  Reject { & $solo -InstallHome $install -CompiledRoot $compiled -RestoreOnly } 'pending:'
  Check ((Test-Path $journal) -and (Test-Path $staged) -and ([IO.File]::ReadAllText("$server\csgo\maps\ze_ship.vpk") -eq 'previous')) 'locked client leaves retryable journal and restores server'
 } finally { $locked.Dispose() }
 [IO.File]::Delete("$client\csgo\maps\ze_ship.vpk")
 Put "$client\csgo\maps\ze_ship.vpk" 'new user file'
 & $solo -InstallHome $install -CompiledRoot $compiled -RestoreOnly
 Check (([IO.File]::ReadAllText("$client\csgo\maps\ze_ship.vpk") -eq 'new user file') -and !(Test-Path $staged) -and !(Test-Path $journal)) 'recover interrupted session without deleting replacement'
 Check (([IO.File]::ReadAllText("$server\csgo\maps\ze_ship.vpk") -eq 'previous') -and ([IO.File]::ReadAllText("$client\csgo\gameinfo.gi") -eq 'unchanged') -and ([IO.File]::ReadAllText("$server\csgo\gameinfo.gi") -eq 'unchanged')) 'original map and both gameinfo files preserved'
}finally{
 $resolved=[IO.Path]::GetFullPath($root)
 if([IO.Path]::GetDirectoryName($resolved) -eq [IO.Path]::GetTempPath().TrimEnd('\') -and [IO.Path]::GetFileName($resolved) -match '^ZePanel-Solo-[0-9a-f]{32}$' -and (Test-Path -LiteralPath $resolved)){
  Remove-Item -LiteralPath $resolved -Recurse -Force
 }
}
