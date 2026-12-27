# The HelenUI renderer writes one depth image per input frame at a fixed 60 Hz.
# Preserve that frame order and retime only the container timestamps and AVC VUI.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Library,
    [Parameter(Mandatory)][string[]]$Games,
    [Parameter(Mandatory)][string]$Work,
    [Parameter(Mandatory)][string]$HelenUI,
    [Parameter(Mandatory)][string]$Python,
    [Parameter(Mandatory)][string]$Weights
)
$ErrorActionPreference='Stop'
$Work=(Resolve-Path -LiteralPath $Work).Path
$Library=(Resolve-Path -LiteralPath $Library).Path
$renderer=Join-Path $HelenUI 'tools\gears-of-war-pc\render_depth.py'
$env:TMP=$env:TEMP=$env:TMPDIR=$Work
$env:PYTHONDONTWRITEBYTECODE='1'
$env:HF_HUB_OFFLINE='1'
$env:TRANSFORMERS_OFFLINE='1'
$env:HF_HOME="$Work\hf"
$env:CUDA_CACHE_PATH="$Work\cuda"
$env:TORCH_HOME="$Work\torch"
$env:OMP_NUM_THREADS=$env:MKL_NUM_THREADS='2'

function Get-Digest([string]$File) {
    (Get-FileHash -LiteralPath $File -Algorithm SHA256).Hash.ToLowerInvariant()
}
function Test-Clock([string]$File, [long]$Frames, [string]$Rate, [bool]$Depth) {
    $data=& ffprobe -v error -show_entries stream=codec_type,codec_name,avg_frame_rate,r_frame_rate,start_pts,nb_frames,width,height,duration_ts,time_base -of json $File
    if($LASTEXITCODE){throw "ffprobe failed on $File"}
    $streams=($data|ConvertFrom-Json).streams
    # The muted references can carry a chapter index in a separate data stream.
    $media=@($streams|Where-Object { $Depth -or $_.codec_type -ne 'data' -or $_.codec_name -ne 'bin_data' })
    $s=$media[0]
    if($media.Count -ne 1 -or $s.codec_type -ne 'video' -or $s.codec_name -ne 'h264' -or
       $s.avg_frame_rate -ne $Rate -or $s.r_frame_rate -ne $Rate -or [long]$s.start_pts -ne 0 -or
       [long]$s.nb_frames -ne $Frames -or ($Depth -and ($s.width -ne 640 -or $s.height -ne 360))) {
        throw "Unexpected video on $File"
    }
    $n,$d=$Rate.Split('/')
    $p,$q=$s.time_base.Split('/')
    if([long]$s.duration_ts * [long]$p * [long]$n -ne $Frames * [long]$q * [long]$d){
        throw "Incorrect duration on $File"
    }
}
function Convert-Clock([string]$InputFile,[string]$OutputFile,[string]$Rate) {
    $filters=switch($Rate) {
        '30/1' { 'h264_metadata=tick_rate=60/1:fixed_frame_rate_flag=0,setts=pts=2*PTS:dts=2*DTS:duration=2*DURATION' }
        '2997/100' { 'h264_metadata=tick_rate=2997/50:fixed_frame_rate_flag=0,setts=pts=round(PTS*6000/2997):dts=round(DTS*6000/2997):duration=round(DURATION*6000/2997)' }
        default { throw "Unsupported depth clock $Rate" }
    }
    $frequency=$Rate.Split('/')[0]
    & ffmpeg -nostdin -v error -n -i $InputFile -map 0:v:0 -an -c:v copy -bsf:v $filters -video_track_timescale $frequency -movflags +faststart $OutputFile
    if($LASTEXITCODE){throw "Could not retime $InputFile"}
}
$weightsDigest=Get-Digest (Join-Path $Weights 'model.safetensors')
$rendererDigest=Get-Digest $renderer
foreach($slug in $Games) {
    if($slug -cnotmatch '^[a-z][a-z0-9-]{0,55}$'){throw "Bad game identifier"}
    $folder=Join-Path $Library $slug
    $dest=Join-Path $folder 'helenui'
    $source=Join-Path $folder 'referencia.mp4'
    $ref=Get-Content -LiteralPath "$folder\referencia.json" -Raw -Encoding UTF8|ConvertFrom-Json
    $profile=Get-Content -LiteralPath "$dest\helenui.json" -Raw -Encoding UTF8|ConvertFrom-Json
    $rate=[string]$ref.rate
    if(!$rate.Contains('/')){$rate+='/1'}
    if($rate -notin @('30/1','60/1','2997/100') -or $ref.game -ne $slug -or
       $ref.audioStreams -ne 0 -or $ref.seconds -ne 3600 -or $ref.frames -ne $profile.source.frames -or
       $profile.source.sha256 -ne $ref.sha256 -or (Get-Digest $source) -ne $ref.sha256){
        throw "Unverified reference for $slug"
    }
    Test-Clock $source $ref.frames $rate $false
    $movie="$dest\profundidade.mp4"
    $receipt="$dest\profundidade.json"
    if(Test-Path -LiteralPath $receipt) {
        $prior=Get-Content -LiteralPath $receipt -Encoding UTF8 -Raw|ConvertFrom-Json
        Test-Clock $movie $ref.frames $rate $true
        if($prior.sourceSha256 -ne $ref.sha256 -or $prior.rate -ne $rate -or $prior.frames -ne $ref.frames -or
           $prior.weightsSha256 -ne $weightsDigest -or $prior.rendererSha256 -ne $rendererDigest -or
           (Get-Digest $movie) -ne $prior.sha256){throw "Different depth evidence for $slug"}
        "HELEN_DEPTH_VERIFIED $slug $rate"
        continue
    }
    if(Test-Path -LiteralPath $movie){throw "Depth file without receipt for $slug"}
    $stem=Join-Path $Work ("depth-$slug-"+[guid]::NewGuid().ToString('N'))
    $raw="$stem.60.mp4"
    "HELEN_DEPTH_START $slug $rate"
    & $Python -B $renderer $source $Weights $raw $ref.frames 1> "$stem.out" 2> "$stem.err"
    if($LASTEXITCODE){
        Get-Content "$stem.err" -Tail 12
        throw "Depth failed for $slug at $stem"
    }
    Test-Clock $raw $ref.frames '60/1' $true
    $media=$raw
    if($rate -ne '60/1'){
        $media="$stem.aligned.mp4"
        Convert-Clock $raw $media $rate
        Test-Clock $media $ref.frames $rate $true
    }
    $digest=Get-Digest $media
    [IO.File]::Copy($media,$movie,$false)
    if((Get-Digest $movie) -ne $digest){throw "Copy verification failed for $slug"}
    $meta=[ordered]@{
        sourceSha256=$ref.sha256; sha256=$digest; frames=$ref.frames; rate=$rate; width=640; height=360
        seconds=$ref.seconds; size=(Get-Item -LiteralPath $movie).Length; model='Depth Anything V2 Large'
        weightsSha256=$weightsDigest; rendererSha256=$rendererDigest; signal='relative inverse depth'; audioStreams=0
    }
    [IO.File]::WriteAllText("$stem.json",($meta|ConvertTo-Json),[Text.UTF8Encoding]::new($false))
    [IO.File]::Copy("$stem.json",$receipt,$false)
    "HELEN_DEPTH_READY $slug $rate $digest"
}
