# Fuse the full-rate HelenUI scan, optical tracks and normalized depth.
# Run only on the private library. Keep derived tracks in a storage lease.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Library,
    [Parameter(Mandatory)][string[]]$Games,
    [Parameter(Mandatory)][string]$Profiles,
    [Parameter(Mandatory)][string]$Reader,
    [Parameter(Mandatory)][string]$Work,
    [string]$TrackRoot,
    [hashtable]$Focal640=@{}
)
$ErrorActionPreference='Stop'
$Work=(Resolve-Path -LiteralPath $Work).Path.TrimEnd('\')
if($Work -notlike 'C:\sweet-temp\?*'){throw 'Pass a leased Sweet Storage directory.'}
$Library=(Resolve-Path -LiteralPath $Library).Path
$Profiles=(Resolve-Path -LiteralPath $Profiles).Path
$Reader=(Resolve-Path -LiteralPath $Reader).Path
$launcher=(Resolve-Path -LiteralPath "$PSScriptRoot\..\..\..\..\Invoke-QuietTask.ps1").Path
if($TrackRoot){$TrackRoot=(Resolve-Path -LiteralPath $TrackRoot).Path}
$stage=Join-Path $Work ('motion-'+[Guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($stage)

# Estimates at width 640. The reader consults the reviewed windows in
# lente.json before using this fallback outside their boundaries.
$default=@{
    'meia-vida'=240
    'doom3'=240
    'portao'=312.77409
    'engrenagens'=390
    'halo-pc'=341
    'cod2'=284
    'halo-reach'=395
    'cod4'=381.3
    'halo3-odst'=325
    'desonrado'=419.3
    'asilo-dos-doido'=346
    'fio-do-espelho'=292.8
    'chuvadebala'=323
    'halo3'=455
    'viva-pinata'=350
    'viva-pinata-tip'=345.3
}
function Invoke-MotionReader([string]$Label,[string[]]$Arguments) {
    $stdout=Join-Path $stage ($Label+'.out')
    $stderr=Join-Path $stage ($Label+'.err')
    & $launcher {
        $ErrorActionPreference='Continue'
        & dotnet $Reader @Arguments 1> $stdout 2> $stderr
        $status=$LASTEXITCODE
        Get-Content -LiteralPath $stderr -Tail 8
        Get-Content -LiteralPath $stdout -Tail 1
        if($status){throw "$Label failed with exit $status. See $stage"}
    }
}
function Get-MotionDigest([string]$Path) {
    (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
}
function Read-MotionJson([string]$Path) {
    Get-Content -LiteralPath $Path -Raw -Encoding UTF8 | ConvertFrom-Json
}
$prior=@($env:TEMP,$env:TMP,$env:TMPDIR,$env:DOTNET_CLI_HOME)
try {
    $env:TEMP=$env:TMP=$env:TMPDIR=$Work
    $env:DOTNET_CLI_HOME=Join-Path $Work 'dotnet'
    foreach($slug in $Games){
        if($slug -cnotmatch '^[a-z][a-z0-9-]{0,55}$'){throw 'Invalid game identifier'}
        $nominal=if($Focal640.ContainsKey($slug)){$Focal640[$slug]}else{$default[$slug]}
        if(!([double]$nominal -ge 120 -and [double]$nominal -le 1600)){throw "Missing or invalid Focal640 for $slug"}
        $focal=([double]$nominal).ToString('R',[Globalization.CultureInfo]::InvariantCulture)
        $hour=Join-Path $Library $slug
        $target=Join-Path $hour 'helenui'
        $saved=Join-Path $stage $slug
        $tracks=if($TrackRoot){Join-Path $TrackRoot "medidas-$slug"}else{Join-Path $stage "medidas-$slug"}
        if(!$TrackRoot){
            Invoke-MotionReader "track-$slug" @('--track-video',"$hour\referencia.mp4",$tracks,'0')
        }
        Invoke-MotionReader "guide-$slug" @('--helen-hour','guide',$Profiles,$hour,$tracks,$focal,$saved)
        $receipt=Read-MotionJson "$saved\guia.json"
        $source=Read-MotionJson "$hour\referencia.json"
        $range=Read-MotionJson "$target\profundidade.json"
        $scan=Read-MotionJson "$target\helenui.json"
        $header=Read-MotionJson "$tracks\header.json"
        $lens=if(Test-Path -LiteralPath "$target\lente.json"){Get-MotionDigest "$target\lente.json"}
        if($receipt.schema -cne 'helenui-guide-v1' -or $receipt.game -cne $slug -or
            $receipt.sourceSha256 -cne $source.sha256 -or $receipt.frames -ne $source.frames -or
            $receipt.nominal640 -ne [double]$nominal -or $receipt.lensSha256 -cne $lens -or
            $receipt.profileSha256 -cne $scan.profileSha256 -or $receipt.tracksSha256 -cne $header.tracksSha256 -or
            $receipt.depthSha256 -cne $range.sha256 -or $receipt.scanSha256 -cne (Get-MotionDigest "$target\helenui.json") -or
            $receipt.flowSha256 -cne (Get-MotionDigest "$hour\movimento.csv") -or
            $receipt.csvSha256 -cne (Get-MotionDigest "$saved\guia.csv")){throw "Unmatched guide for $slug"}
        $files=@('guia.csv','guia.json')
        foreach($file in $files){
            if((Test-Path -LiteralPath "$target\$file") -and
                (Get-MotionDigest "$target\$file") -cne (Get-MotionDigest "$saved\$file")){
                throw "Conflicting guide file $target\$file. Previous files were preserved."
            }
        }
        foreach($file in $files){
            if(!(Test-Path -LiteralPath "$target\$file")){[IO.File]::Copy("$saved\$file","$target\$file",$false)}
            if((Get-MotionDigest "$target\$file") -cne (Get-MotionDigest "$saved\$file")){throw "Failed readback for $file"}
        }
        "HELEN_GUIDE_SAVED $slug strong=$($receipt.strong) frames=$($receipt.frames) logs=$stage"
    }
}
finally {
    $env:TEMP,$env:TMP,$env:TMPDIR,$env:DOTNET_CLI_HOME=$prior
}
