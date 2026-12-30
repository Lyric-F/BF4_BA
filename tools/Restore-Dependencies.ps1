# SPDX-License-Identifier: GPL-3.0-only
# Restore only the external inputs needed by a clean source checkout.
param([string]$EasyTierArchive,[string]$TwinkleAssets)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$third=Join-Path $root 'ThirdParty\EasyTier'
$cache=Join-Path $root '.checks'
[IO.Directory]::CreateDirectory($cache) | Out-Null

function Assert-FileHash([string]$File,[string]$Expected) {
    if((Get-FileHash -LiteralPath $File -Algorithm SHA256).Hash -ne $Expected){
        throw "Unexpected SHA256 for $File. See README.md."
    }
}

# Keep the expected hashes shared with the worker. Never load an upstream
# Packet.dll: the application only uses its own no-capture backend.
$hashes=@{}
foreach($line in Get-Content -LiteralPath (Join-Path $root 'Worker\EasyTier.cs') -Encoding UTF8){
    if($line -match '^\s*\["([^"]+)"\]\s*=\s*"([a-fA-F0-9]{64})"'){
        $hashes[$Matches[1]]=$Matches[2]
    }
}
$upstream=@('easytier-cli.exe','easytier-core.exe','wintun.dll')
$missing=@()
foreach($name in ($upstream+@('Packet.dll'))){
    if(-not $hashes.ContainsKey($name)){throw "Missing worker checksum: $name"}
    $file=Join-Path $third $name
    if(Test-Path -LiteralPath $file){Assert-FileHash $file $hashes[$name]}
    else{$missing+=$name}
}
$archiveHash='DB80FA6721DF18CD2A11DF9A9EE5061FC39D6CE2FFCA005F213EB2B5D9C8BC95'
if(@($upstream | Where-Object {$_ -in $missing}).Count){
    if(-not $EasyTierArchive){
        $asset='easytier-windows-x86_64-v2.7.2.zip'
        $EasyTierArchive=Join-Path $cache $asset
        if(-not (Test-Path -LiteralPath $EasyTierArchive)){
            $part=$EasyTierArchive+'.'+[guid]::NewGuid().ToString('N')+'.tmp'
            & curl.exe --proto '=https' --proto-redir '=https' --fail --location --retry 3 --output $part "https://github.com/EasyTier/EasyTier/releases/download/v2.7.2/$asset"
            if($LASTEXITCODE){throw 'Could not download EasyTier. Supply the official zip with -EasyTierArchive.'}
            Assert-FileHash $part $archiveHash
            Move-Item -LiteralPath $part -Destination $EasyTierArchive
        }
    }
    Assert-FileHash $EasyTierArchive $archiveHash
    Add-Type -AssemblyName System.IO.Compression,System.IO.Compression.FileSystem
    $zip=[IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $EasyTierArchive).Path)
    try{
        foreach($name in $upstream){
            if($name -notin $missing){continue}
            $entry=$zip.GetEntry("easytier-windows-x86_64/$name")
            if(-not $entry){throw "Missing archive entry $name"}
            $file=Join-Path $third $name
            [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,$file,$false)
            Assert-FileHash $file $hashes[$name]
        }
    }finally{$zip.Dispose()}
}
if('Packet.dll' -in $missing){
    $vswhere=Join-Path (${env:ProgramFiles(x86)}) 'Microsoft Visual Studio\Installer\vswhere.exe'
    $compiler=$null
    if(Test-Path -LiteralPath $vswhere){
        $compiler=& $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -find 'VC\Tools\MSVC\**\bin\Hostx64\x64\cl.exe' | Select-Object -First 1
    }
    if(-not $compiler){$compiler=(Get-Command cl.exe -ErrorAction SilentlyContinue).Source}
    if(-not $compiler){throw 'Install the Visual Studio x64 C++ build tools to compile NoCapture.c.'}
    $out=Join-Path $cache 'NoCapture'
    [IO.Directory]::CreateDirectory($out) | Out-Null
    $saved=$env:Path
    try{
        $env:Path=(Split-Path -Parent $compiler)+';'+$saved
        & $compiler /nologo /O2 /GS- /LD "/Fo$out\NoCapture.obj" (Join-Path $third 'NoCapture.c') /link /noentry /nodefaultlib /Brepro "/out:$out\Packet.dll" "/implib:$out\NoCapture.lib"
        if($LASTEXITCODE){throw 'NoCapture backend build failed.'}
    }finally{$env:Path=$saved}
    Assert-FileHash "$out\Packet.dll" $hashes['Packet.dll']
    Copy-Item -LiteralPath "$out\Packet.dll" -Destination $third
}

# Import optional art only from a local, user-provided copy of the offline kit.
if(-not $TwinkleAssets){
    $offline=Join-Path (Split-Path -Parent $root) 'BF4_offline'
    if(Test-Path -LiteralPath $offline){
        $TwinkleAssets=Get-ChildItem -LiteralPath $offline -Directory |
            ForEach-Object {Join-Path $_.FullName 'Battlefield 4\twinkle\assets'} |
            Where-Object {Test-Path -LiteralPath $_ -PathType Container} | Select-Object -First 1
    }
}
if($TwinkleAssets){
    $art=Get-Content -LiteralPath (Join-Path $PSScriptRoot 'artwork.json') -Raw -Encoding UTF8 | ConvertFrom-Json
    foreach($item in $art.PSObject.Properties){
        $dest=Join-Path $root ('App\Assets\'+$item.Name)
        $src=Join-Path $TwinkleAssets $item.Value
        if((Test-Path -LiteralPath $src -PathType Leaf) -and -not (Test-Path -LiteralPath $dest)){
            Copy-Item -LiteralPath $src -Destination $dest
        }
    }
}
if(-not (Test-Path -LiteralPath (Join-Path $root 'App\Assets\cover.jpg'))){
    Write-Warning 'Optional local artwork not found. Set -TwinkleAssets to supply the game images.'
}
