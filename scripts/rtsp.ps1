param([switch]$Check)
$ErrorActionPreference='Stop'
Set-Location -LiteralPath "$PSScriptRoot/.."
$processes=@()
try {
    $lab=New-Item -ItemType Directory -Path 'build/relay' -Force
    Copy-Item -LiteralPath scripts/rtsp.yml -Destination $lab.FullName -Force
    $broker=Start-Process -FilePath mediamtx.exe -ArgumentList 'rtsp.yml' -WorkingDirectory $lab.FullName -WindowStyle Hidden -PassThru
    $processes+=$broker
    Start-Sleep -Milliseconds 1200
    if($broker.HasExited){throw 'MediaMTX startup'}
    if($Check){
        dotnet out/VisionDesk.dll --live-check
        if($LASTEXITCODE){throw "RTSP test failed"}
    } else {
        foreach($id in 0..3){
            $processes+=Start-Process -FilePath ffmpeg.exe -WindowStyle Hidden -PassThru -ArgumentList @('-re','-stream_loop','-1','-i',"out/media/$id.mp4",'-c:v','copy','-an','-f','rtsp','-rtsp_transport','tcp',"rtsp://127.0.0.1:18554/cam$id")
        }
        dotnet out/VisionDesk.dll
    }
} finally {
    foreach($p in $processes){
        if(!$p.HasExited){ Stop-Process -InputObject $p }
        $p.Dispose()
    }
}
