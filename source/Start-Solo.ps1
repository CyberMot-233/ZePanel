param(
 [Parameter(Mandatory=$true)][string]$InstallHome,
 [Parameter(Mandatory=$true)][string]$CompiledRoot,
 [string]$Project,
 [string]$Map,
 [switch]$RestoreOnly
)
$ErrorActionPreference='Stop'
$pattern='\A[a-zA-Z0-9_][a-zA-Z0-9_-]{0,127}\z'
if(!$RestoreOnly -and ($Map -notmatch $pattern -or $Project -notmatch $pattern)){throw 'Invalid project or map name.'}
$settings=Get-Content -Raw -Encoding UTF8 -LiteralPath (Join-Path $InstallHome 'server-settings.json') | ConvertFrom-Json
$game=[IO.Path]::GetFullPath($settings.GameRoot)
$server=Join-Path $game 'bin\win64\cs2.exe'
$addonRoot=Join-Path $game 'csgo_addons'
$configRoot=Join-Path $game 'csgo\cfg\ze-practice'
$tag='zepanel_'+[guid]::NewGuid().ToString('N')
$stage=Join-Path $addonRoot $tag
$cfg=Join-Path $configRoot ($tag+'.cfg')
$launcher=Join-Path $InstallHome 'tools\Start-ZePractice.ps1'
function Test-Running { return [bool](Get-Process -Name cs2 -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $server }) }
function Remove-SoloStage([string]$session) {
 if($session -notmatch '\Azepanel_[0-9a-f]{32}\z'){throw 'Invalid session folder.'}
 $resolved=[IO.Path]::GetFullPath((Join-Path $addonRoot $session))
 if([IO.Path]::GetDirectoryName($resolved) -ne [IO.Path]::GetFullPath($addonRoot)){throw 'Invalid staging location.'}
 $config=Join-Path $configRoot ($session+'.cfg')
 if([IO.File]::Exists($config)){[IO.File]::Delete($config)}
 if([IO.Directory]::Exists($resolved)){
  foreach($path in @($addonRoot,$resolved)){
   if([IO.File]::GetAttributes($path) -band [IO.FileAttributes]::ReparsePoint){throw 'Refusing linked staging directory.'}
  }
  Remove-Item -LiteralPath $resolved -Recurse -Force
 }
}
if(Test-Running){throw 'Dedicated server is already running.'}
if(!('ZePanel.SoloFiles' -as [type])){Add-Type -Path (Join-Path $PSScriptRoot 'SoloFiles.cs')}
$guard=[IO.File]::Open((Join-Path $InstallHome 'zepanel-solo.lock'), 'OpenOrCreate', 'ReadWrite', 'None')
$owned=$false
$ret=1
try {
 if(Test-Running){throw 'Dedicated server is already running.'}
 $old=[ZePanel.SoloFiles]::Restore($InstallHome,$game,$CompiledRoot,'')
 if($old){Remove-SoloStage $old; Write-Host 'Recovered previous client and server links.'}
 if($RestoreOnly){Write-Host 'Solo recovery complete.'; return}
 $null=[ZePanel.SoloFiles]::Client($CompiledRoot,$game)
 $source=[IO.Path]::GetFullPath((Join-Path $CompiledRoot $Project))
 if(!(Test-Path -LiteralPath (Join-Path $source ('maps\'+$Map+'.vpk')) -PathType Leaf)){throw 'Map not compiled. Missing maps/<name>.vpk.'}
 if(!(Select-String -LiteralPath $launcher -Pattern 'SoloAddon' -Quiet)){throw 'Update Start-ZePractice.ps1 before starting a solo map.'}
 if($source.StartsWith($game.TrimEnd('\')+'\',[StringComparison]::OrdinalIgnoreCase)){throw 'Select the client game/csgo_addons folder, not the server folder.'}
 if((Get-Item -LiteralPath $source).Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Linked project directories are not supported.'}
 if([IO.Directory]::Exists($addonRoot) -and ([IO.File]::GetAttributes($addonRoot) -band [IO.FileAttributes]::ReparsePoint)){throw 'Linked server addon folder.'}
 if(Test-Path -LiteralPath $stage){throw 'Session folder already exists.'}
 [IO.Directory]::CreateDirectory($stage) | Out-Null
 $owned=$true
 Write-Host ('Staging '+$Project+' / '+$Map+' (solo, 127.0.0.1)')
 $pending=[Collections.Generic.Stack[string]]::new()
 $pending.Push($source)
 $copied=0
 while($pending.Count){
  $dir=$pending.Pop()
  foreach($item in [IO.DirectoryInfo]::new($dir).EnumerateFileSystemInfos()){
   if($item.Attributes -band [IO.FileAttributes]::ReparsePoint){continue}
   if($item -is [IO.DirectoryInfo]){
    if($item.Name -notmatch '^(?:_bakeresourcecache|_iconcache|_sct_backups|_vrad3|tools_|backup|\.git)'){$pending.Push($item.FullName)}
    continue
   }
   $relative=$item.FullName.Substring($source.Length+1)
   if($item.Name -notmatch '(_c|\.vpk)$' -and $relative -ne 'addoninfo.txt'){continue}
   if($relative -match '^maps\\[^\\]+\.vpk$' -and $item.BaseName -ne $Map -and $item.BaseName -notmatch 'skybox|_sky$'){continue}
   $target=Join-Path $stage $relative
   [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target))|Out-Null
   $inputFile=[IO.File]::Open($item.FullName,'Open','Read','Read')
   try {
    $outputFile=[IO.File]::Open($target,'CreateNew','Write','None')
    try {$inputFile.CopyTo($outputFile)} finally {$outputFile.Dispose()}
   } finally {$inputFile.Dispose()}
   $copied++
  }
 }
 $main=Join-Path $stage ('maps\'+$Map+'.vpk')
 $stream=[IO.File]::OpenRead($main)
 try{
  $reader=[IO.BinaryReader]::new($stream)
  $magic=$reader.ReadUInt32(); $version=$reader.ReadUInt32(); $tree=$reader.ReadUInt32()
  $header=if($version -eq 2){28}else{12}
  if($magic -ne 1437209140 -or $version -notin @(1,2) -or $tree -eq 0 -or $tree -gt $stream.Length-$header){throw 'Invalid or incomplete VPK. Recompile this map.'}
 }finally{$stream.Dispose()}
 # Older compatible launchers also try to deploy VPKs from configured server mounts.
 # Refuse an ambiguous name before either installation is changed.
 foreach($mount in $settings.AssetMounts){
  if($mount -notmatch '^csgo_addons/[a-zA-Z0-9_-]+$'){continue}
  foreach($suffix in @('.vpk','_skybox.vpk')){
   $rel='maps\'+$Map+$suffix
   $mounted=Join-Path (Join-Path $game $mount) $rel
   $staged=Join-Path $stage $rel
   if([IO.File]::Exists($mounted) -and (![IO.File]::Exists($staged) -or
      (Get-FileHash -LiteralPath $mounted).Hash -ne (Get-FileHash -LiteralPath $staged).Hash)){
    throw ('Different file already exists; not overwritten: '+$mounted)
   }
  }
 }
 Write-Host ('Checking client and server resources: '+$copied)
 if(Test-Running){throw 'Dedicated server is already running.'}
 Write-Host ([ZePanel.SoloFiles]::Prepare($InstallHome,$game,$CompiledRoot,$Project,$Map,$tag))
 $text=[IO.File]::ReadAllText((Join-Path $configRoot 'server.cfg'))
 $text=[regex]::Replace($text,'(?im)^[ \t]*(sv_lan|bot_quota|sv_visiblemaxplayers)[ \t]+[^\r\n]*','')
 [IO.File]::WriteAllText($cfg,$text+"`r`nsv_lan 1`r`nbot_quota 0`r`nsv_visiblemaxplayers 1`r`n",[Text.UTF8Encoding]::new($false))
 & $launcher -LocalMap -Map $Map -SoloAddon $tag -SoloProject $Project -Hidden
 $ret=$LASTEXITCODE
}finally{
 try{
  # Keep files available if the launcher itself exits before the server does.
  if($owned){
   while(Test-Running){Start-Sleep -Milliseconds 800}
   $null=[ZePanel.SoloFiles]::Restore($InstallHome,$game,$CompiledRoot,$tag)
   Remove-SoloStage $tag
   Write-Host 'Solo session finished. Client and server links restored.'
  }
 }finally{$guard.Dispose()}
}
exit $ret
