param([ValidateSet('Manage','Verify','StopPanel','RestartPanel','Stop','Start')][string]$Mode='Manage')
$ErrorActionPreference='Stop'
$base=Split-Path $PSScriptRoot -Parent
$root=Join-Path $base '.checks\Server'
$source=(Resolve-Path (Join-Path $base '..\BF4_offline\Server')).Path
$id=[guid]::NewGuid().ToString('N')
$log=Join-Path $env:LOCALAPPDATA "BF4_BA\Diagnostics\$id"
$null=New-Item -ItemType Directory -Path $log
$marker=Join-Path $root 'managed-install.json'
$installation=$null
if(Test-Path -LiteralPath $marker){
  $installation=(Get-Content -LiteralPath $marker -Raw | ConvertFrom-Json).installationId
  $settings=Get-Content -LiteralPath (Join-Path $root 'settings\host-settings.json') -Raw -Encoding UTF8 | ConvertFrom-Json
  if($settings.serverName -ne 'BF4 BA Test' -or $settings.advertiseAddress -ne '127.0.0.1'){throw 'Unexpected test installation'}
}
$job=@{mode=$Mode;installRoot=$root;source=$source;serverName='BF4 BA Test';playMode='local';address='127.0.0.1';installationId=$installation;directory='';playerId='';extraArguments=''}
[IO.File]::WriteAllText((Join-Path $log 'request.json'),($job|ConvertTo-Json),[Text.UTF8Encoding]::new($false))
Write-Host "$Mode $log"
$bin=Join-Path $base 'release\BF4_BA\BF4_BA.Service.exe'
$proc=Start-Process -FilePath $bin -WorkingDirectory (Split-Path $bin -Parent) -WindowStyle Hidden -PassThru -ArgumentList $id
if(-not $proc.WaitForExit(270000)){throw 'Timeout'}
$progress=Get-Content -LiteralPath (Join-Path $log 'progress.json') -Raw -Encoding UTF8 | ConvertFrom-Json
Write-Host ($progress | ConvertTo-Json)
if($proc.ExitCode -or $progress.state -ne 'done'){
  Get-ChildItem $log -File | Where-Object { $_.Name -like '*.log' -or $_.Name -eq 'error.txt' } | ForEach-Object {Write-Host (Get-Content -LiteralPath $_.FullName -Raw -Encoding UTF8)}
  throw 'Worker failed'
}
