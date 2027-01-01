$ErrorActionPreference='Stop'
$base=Split-Path $PSScriptRoot -Parent
$root=Join-Path $base '.checks\Server'
$report=Join-Path $base '.checks\ui-test.txt'
if(Test-Path -LiteralPath "$root\runtime\panel-process.json"){throw 'Stop the test panel before running this suite.'}
if(Get-Process -Name bf4,bf4_no_drm,BF4Launcher,bf4_Server_Final,BF4BlazeServer -ErrorAction SilentlyContinue){
    throw 'Close any active game/launcher/server before testing.'
}
& "$base\release\BF4_BA\Engine\node\node.exe" "$PSScriptRoot\Protocol.mjs"
if($LASTEXITCODE){throw 'Protocol preflight test failed'}
dotnet run --project "$PSScriptRoot\Rooms\Rooms.csproj" -c Release
if($LASTEXITCODE){throw 'EasyTier loopback tests failed'}
& "$PSScriptRoot\Launch.ps1"
foreach($scenario in 'version','repeat','other','declined'){
    & "$PSScriptRoot\Launch.ps1" -Scenario $scenario
}
try{
    & "$PSScriptRoot\Worker.ps1" Manage
    & "$PSScriptRoot\Launch.ps1" -Installed
    $bin=Join-Path $base 'release\BF4_BA\BF4_BA.exe'
    [IO.File]::WriteAllText($report,'Starting')
    $proc=Start-Process -FilePath $bin -ArgumentList '--smoke' -PassThru -WindowStyle Hidden
    if(-not $proc.WaitForExit(100000)){throw 'Window checks timed out'}
    $log=Get-Content -LiteralPath $report -Encoding UTF8
    $log | Write-Host
    if($proc.ExitCode -or $log[-1] -ne 'OK complete' -or $log -notcontains 'OK paste room invitation' -or $log -notcontains 'OK embedded protocol check' -or $log -notcontains 'OK native launch link' -or $log -notcontains 'OK isolated editor saves "passed"'){throw 'Window checks failed'}
}finally{
    if(Test-Path -LiteralPath "$root\runtime\panel-process.json"){& "$PSScriptRoot\Worker.ps1" StopPanel}
}
