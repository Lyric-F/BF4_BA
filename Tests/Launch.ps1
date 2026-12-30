param([switch]$Installed,[ValidateSet('plain','version','repeat','other','declined')][string]$Scenario='plain',[string]$BinRoot)
$ErrorActionPreference='Stop'
$base=Split-Path $PSScriptRoot -Parent
$id=[guid]::NewGuid().ToString('N')
$dir=Join-Path $base ".checks\Client-$id"
$log=Join-Path $env:LOCALAPPDATA "BF4_BA\Diagnostics\$id"
$null=New-Item -ItemType Directory -Path $dir,$log
$compiler=Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
& $compiler /nologo /codepage:65001 /target:winexe "/out:$dir\BF4Launcher.exe" (Join-Path $PSScriptRoot 'LauncherFixture.cs')
if($LASTEXITCODE){throw 'Fixture compilation failed'}
Copy-Item -LiteralPath "$dir\BF4Launcher.exe" -Destination "$dir\bf4_no_drm.exe"
$null=New-Item -ItemType File -Path "$dir\dinput8.dll"
[IO.File]::WriteAllText("$dir\config.txt","BlazeIP=127.0.0.3"+[Environment]::NewLine+"AuthCode=Before"+[Environment]::NewLine+"Keep=unchanged")
$job=@{mode='Launch';installRoot=(Join-Path $base '.checks\Uninstalled');source='';serverName='Test';playMode='local';address='127.0.0.1';installationId=$null;directory=$dir;playerId='TestPlayer';extraArguments='-test'}
if($Installed){
    $job.installRoot=Join-Path $base '.checks\Server'
    $settings=Get-Content (Join-Path $job.installRoot 'settings\host-settings.json') -Raw -Encoding UTF8|ConvertFrom-Json
    if($settings.serverName -ne 'BF4 BA Test'){throw 'Unexpected test installation'}
    $job.installationId=$settings.installationId
}
if($Scenario -ne 'plain'){
    [IO.File]::WriteAllText("$dir\scenario.txt",$Scenario)
    [IO.File]::WriteAllText("$dir\version.json",'{"sku":"origin","build":"179857"}')
    $job.acceptVersion=$Scenario -ne 'declined'
}
if(!$BinRoot){$BinRoot=Join-Path $base 'release\BF4_BA'}
$bin=Join-Path $BinRoot 'BF4_BA.Service.exe'
[IO.File]::WriteAllText((Join-Path $log 'request.json'),($job|ConvertTo-Json),[Text.UTF8Encoding]::new($false))
$proc=Start-Process -FilePath $bin -WorkingDirectory (Split-Path $bin -Parent) -WindowStyle Hidden -PassThru -ArgumentList $id
if(-not $proc.WaitForExit(65000)){throw 'Fixture timed out'}
$progress=Get-Content "$log\progress.json" -Raw -Encoding UTF8 | ConvertFrom-Json
if($Scenario -in 'other','declined'){
    if(!$proc.ExitCode -or $progress.state -ne 'error' -or (Test-Path "$dir\accepted.txt") -or (Test-Path "$dir\game-seen.txt")){throw "Unexpected confirmation: $Scenario"}
    if($Scenario -eq 'other' -and $progress.detail -notmatch 'BF4Launcher'){throw $progress.detail}
    if($Scenario -eq 'declined' -and (Test-Path "$dir\clicked.txt")){throw 'Launcher ran without confirmation'}
    Write-Host "OK blocked $Scenario";return
}
if($proc.ExitCode -or $progress.state -ne 'done'){throw ("Launch test failed "+$progress.detail)}
if($Scenario -in 'version','repeat'){
    $expected=if($Scenario -eq 'repeat'){'YY'}else{'Y'}
    if([IO.File]::ReadAllText("$dir\accepted.txt") -ne $expected){throw "Incorrect result: $Scenario"}
    if((Get-Content "$dir\version.json" -Raw|ConvertFrom-Json).build -ne '179857'){throw 'Version file changed'}
}
if(!(Test-Path "$dir\game-seen.txt") -or (Get-Content "$dir\clicked.txt") -ne 'hidden'){throw 'Launcher was visible or game did not start'}
if(!(Get-ChildItem $dir -Filter '*.bak')){throw 'Backup unavailable'}
foreach($key in 'Keep=unchanged','BlazeIP=127.0.0.1','UserId=TestPlayer','AuthCode=TestPlayer','ExtraArguments=-test'){
    if((Get-Content "$dir\config.txt") -notcontains $key){throw "Missing $key"}
}
if(Get-Process -Name BF4Launcher,bf4_no_drm -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$dir\*" }){throw 'Fixture still running'}
Write-Host 'OK background launch, config, backup, launch click, game detection, cleanup'
