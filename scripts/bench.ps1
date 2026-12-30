param([ValidateRange(1,86400)][int]$Seconds=4,[ValidateSet('wpf','copy','direct')][string[]]$Mode=@('wpf','copy','direct'),[int[]]$Channels=@(4,9,16),[switch]$Only720)
$ErrorActionPreference='Stop'
Set-Location -LiteralPath "$PSScriptRoot/.."
if(!(Test-Path out/visionmedia.dll)){throw 'First build with -Media'}
$rows=@()
foreach($h in 720,1080){
    if($h -eq 1080 -and $Only720){continue}
    $w=[int]($h*16/9)
    $source="build/bench-$h.mp4"
    ffmpeg -nostdin -loglevel error -y -f lavfi -i "testsrc2=size=${w}x${h}:rate=30" -t 5 -c:v libx264 -threads 3 -preset veryfast -pix_fmt yuv420p -g 30 $source
    if($LASTEXITCODE){throw 'video generation'}
    foreach($n in $Channels){
        if($h -eq 1080 -and $n -ne 4){continue}
        $rate=if($n -eq 16){10}elseif($h -eq 720 -and $n -eq 4){30}else{15}
        foreach($path in $Mode){
            $line=dotnet out/VisionDesk.dll --bench $source $path $n $h $rate $Seconds
            if($LASTEXITCODE){throw 'benchmark'}
            $rows+=($line | ConvertFrom-Json)
            $line
            $rows | Export-Csv build/bench.csv -Encoding utf8
        }
    }
}
