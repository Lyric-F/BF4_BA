param([switch]$Test,[switch]$Zip,[string]$EasyTierArchive,[string]$TwinkleAssets)
$ErrorActionPreference='Stop'
Set-Location -LiteralPath $PSScriptRoot
if(-not (Test-Path -LiteralPath '..\BF4-Host-Panel-0.8.6\manifest.json')){
    throw 'Place the original BF4-Host-Panel-0.8.6 folder beside BF4_BA. See README.md for the build layout.'
}
$source=(Resolve-Path '..\BF4-Host-Panel-0.8.6').Path
$manifestPath=Join-Path $source 'manifest.json'
if((Get-FileHash -LiteralPath $manifestPath).Hash -ne '9F7B8DB58C0193A7C9BA097A1CC7951CE9E50A152D25D26D05731E653B09DB0B'){throw 'Wrong panel manifest'}
& "$PSScriptRoot\tools\Restore-Dependencies.ps1" -EasyTierArchive $EasyTierArchive -TwinkleAssets $TwinkleAssets
$output=Join-Path $PSScriptRoot 'release\BF4_BA'
$engine=Join-Path $output 'Engine'
New-Item -ItemType Directory -Force -Path $engine | Out-Null
foreach($entry in (Get-Content -LiteralPath $manifestPath -Raw -Encoding UTF8 | ConvertFrom-Json).files){
  $src=Join-Path $source $entry.file
  $dest=Join-Path $engine $entry.file
  if((Get-FileHash -LiteralPath $src).Hash -ne $entry.sha256){ throw "Checksum failed $src" }
  [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($dest))|Out-Null
  Copy-Item -LiteralPath $src -Destination $dest -Force
}
Copy-Item -LiteralPath $manifestPath,(Join-Path $source 'FILES.sha256') -Destination $engine -Force
foreach($proj in 'Worker\BF4_BA.Service.csproj','App\BF4_BA.csproj'){
  dotnet publish $proj -c Release -r win-x64 --self-contained true -o $output -p:DebugType=None
  if($LASTEXITCODE){throw "Publish failed $proj"}
}
# WinUI emits its compiled XAML and PRI into the build directory on this SDK.
$bin=Join-Path $PSScriptRoot 'App\bin\Release\net10.0-windows10.0.19041.0\win-x64'
Copy-Item -Path "$bin\*.xbf","$bin\BF4_BA.pri" -Destination $output -Force
Copy-Item -LiteralPath 'README.md' -Destination $output -Force
# Ship the README's download button and the two curated test screenshots.
$guide=Join-Path $output 'docs\guide'
[void][IO.Directory]::CreateDirectory($guide)
Copy-Item -LiteralPath 'docs\guide\download.svg','docs\guide\game-launch.png','docs\guide\bot-settings.png' -Destination $guide -Force
Copy-Item -LiteralPath 'LICENSE' -Destination $output -Force
if($Test){& .\Tests\Run.ps1}
if($Zip){
    Add-Type -AssemblyName System.IO.Compression,System.IO.Compression.FileSystem
    $dest=Join-Path $PSScriptRoot 'release\BF4_BA-win-x64.zip'
    $temp=$dest+'.'+[guid]::NewGuid().ToString('N')+'.tmp'
    $archive=[IO.Compression.ZipFile]::Open($temp,[IO.Compression.ZipArchiveMode]::Create)
    try{
        $allowed=@((Get-Content -LiteralPath $manifestPath -Raw -Encoding UTF8 | ConvertFrom-Json).files.file)+@('manifest.json','FILES.sha256')
        foreach($file in (Get-ChildItem $output -File -Recurse)){
            $rel=$file.FullName.Substring($output.Length+1).Replace('\','/')
            if($rel.StartsWith('Engine/')){
                if($rel.Substring(7) -notin $allowed){continue}
            }elseif($rel -match '\.(pdb|log)$'){continue}
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,$file.FullName,'BF4_BA/'+$rel)|Out-Null
        }
    }finally{$archive.Dispose()}
    Move-Item -LiteralPath $temp -Destination $dest -Force
}
Write-Host (Join-Path $output 'BF4_BA.exe')
