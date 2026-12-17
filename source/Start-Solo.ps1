param(
 [Parameter(Mandatory=$true)][string]$InstallHome,
 [Parameter(Mandatory=$true)][string]$CompiledRoot,
 [Parameter(Mandatory=$true)][string]$Project,
 [Parameter(Mandatory=$true)][string]$Map
)
$ErrorActionPreference='Stop'
$pattern='\A[a-zA-Z0-9_][a-zA-Z0-9_-]{0,127}\z'
if($Map -notmatch $pattern -or $Project -notmatch $pattern){throw 'Invalid project or map name.'}
$settings=Get-Content -Raw -Encoding UTF8 -LiteralPath (Join-Path $InstallHome 'server-settings.json') | ConvertFrom-Json
$game=[IO.Path]::GetFullPath($settings.GameRoot)
$source=[IO.Path]::GetFullPath((Join-Path $CompiledRoot $Project))
$server=Join-Path $game 'bin\win64\cs2.exe'
$addonRoot=Join-Path $game 'csgo_addons'
$mapRoot=Join-Path $game 'csgo\maps'
$configRoot=Join-Path $game 'csgo\cfg\ze-practice'
$tag='zepanel_'+[guid]::NewGuid().ToString('N')
$stage=Join-Path $addonRoot $tag
$cfg=Join-Path $configRoot ($tag+'.cfg')
$launcher=Join-Path $InstallHome 'tools\Start-ZePractice.ps1'
function Test-Running { return [bool](Get-Process -Name cs2 -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $server }) }
if(Test-Running){throw 'Dedicated server is already running.'}
if(!(Test-Path -LiteralPath (Join-Path $source ('maps\'+$Map+'.vpk')) -PathType Leaf)){throw 'Map not compiled. Missing maps/<name>.vpk.'}
if(!(Select-String -LiteralPath $launcher -Pattern 'SoloAddon' -Quiet)){throw 'Update Start-ZePractice.ps1 before starting a solo map.'}
if($source.StartsWith($game.TrimEnd('\')+'\',[StringComparison]::OrdinalIgnoreCase)){throw 'Select the client game/csgo_addons folder, not the server folder.'}
if((Get-Item -LiteralPath $source).Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Linked project directories are not supported.'}
$guard=[IO.File]::Open((Join-Path $InstallHome 'zepanel-solo.lock'), 'OpenOrCreate', 'ReadWrite', 'None')
$changes=[Collections.Generic.List[object]]::new()
$ret=1
try {
 if(Test-Running){throw 'Dedicated server is already running.'}
 if(Test-Path -LiteralPath $stage){throw 'Session folder already exists.'}
 [IO.Directory]::CreateDirectory($stage) | Out-Null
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
 if((Get-FileHash -LiteralPath $main).Hash -ne (Get-FileHash -LiteralPath (Join-Path $source ('maps\'+$Map+'.vpk'))).Hash){throw 'Map changed during staging. Retry after compilation.'}
 Write-Host ('Verified map VPK. Runtime files: '+$copied)
 if(Test-Running){throw 'Dedicated server is already running.'}
 foreach($file in Get-ChildItem -LiteralPath (Join-Path $stage 'maps') -File -Filter '*.vpk'){
  if($file.BaseName -ne $Map -and $file.BaseName -notmatch ('^'+[regex]::Escape($Map)+'_sky(box.*)?$')){continue}
  $dest=Join-Path $mapRoot $file.Name
  $old=Join-Path $mapRoot ($file.Name+'.'+$tag+'.bak')
  if([IO.Directory]::GetFiles($mapRoot,($file.Name+'.zepanel_*.bak')).Length){throw 'A previous solo session left a backup. Restore the original map before retrying.'}
  if(Test-Path -LiteralPath $dest){[IO.File]::Move($dest,$old)}
  $entry=[pscustomobject]@{Path=$dest;Backup=$old;Created=$false}
  $changes.Add($entry)
  New-Item -ItemType HardLink -Path $dest -Value $file.FullName -ErrorAction Stop | Out-Null
  $entry.Created=$true
 }
 $text=[IO.File]::ReadAllText((Join-Path $configRoot 'server.cfg'))
 $text=[regex]::Replace($text,'(?im)^[ \t]*(sv_lan|bot_quota|sv_visiblemaxplayers)[ \t]+[^\r\n]*','')
 [IO.File]::WriteAllText($cfg,$text+"`r`nsv_lan 1`r`nbot_quota 0`r`nsv_visiblemaxplayers 1`r`n",[Text.UTF8Encoding]::new($false))
 & $launcher -LocalMap -Map $Map -SoloAddon $tag -SoloProject $Project -Hidden
 $ret=$LASTEXITCODE
}finally{
 try{
  # Keep files available if the launcher itself exits before the server does.
  while(Test-Running){Start-Sleep -Milliseconds 800}
  foreach($entry in $changes){
   if($entry.Created){[IO.File]::Delete($entry.Path)}
   if([IO.File]::Exists($entry.Backup)){[IO.File]::Move($entry.Backup,$entry.Path)}
  }
  if([IO.File]::Exists($cfg)){[IO.File]::Delete($cfg)}
  $resolved=[IO.Path]::GetFullPath($stage)
  if([IO.Path]::GetDirectoryName($resolved) -eq [IO.Path]::GetFullPath($addonRoot) -and [IO.Path]::GetFileName($resolved) -match '^zepanel_[0-9a-f]{32}$' -and [IO.Directory]::Exists($resolved)){
   Remove-Item -LiteralPath $resolved -Recurse -Force
  }
  Write-Host 'Solo session finished. Original server maps restored.'
 }finally{$guard.Dispose()}
}
exit $ret
