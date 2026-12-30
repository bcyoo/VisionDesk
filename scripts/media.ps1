param([Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference='Stop'
$root=$env:VISION_FFMPEG
if(!$root){
    $name='ffmpeg-n8.1.4-54-gc9f829d653-win64-lgpl-shared-8.1'
    $root=Join-Path $PWD "build/sdk/$name"
    if(!(Test-Path -LiteralPath "$root/include/libavformat/avformat.h")){
        $url="https://github.com/FFmpeg-Builds/FFmpeg-Builds/releases/download/autobuild-2026-12-29-12-42/$name.zip"
        Invoke-WebRequest -Uri $url -OutFile build/ffmpeg.zip
        if((Get-FileHash build/ffmpeg.zip).Hash -ne 'e7d9a01de4099930fe6f4b9675f75d3ef8050b0e88ad44070afc7dc2f1eabc71'){throw 'FFmpeg checksum mismatch'}
        Expand-Archive -LiteralPath build/ffmpeg.zip -DestinationPath build/sdk -Force
    }
}
Invoke-Checked cmake @('-S','native','-B','build/media','-A','x64',"-DFFMPEG_ROOT=$root")
Invoke-Checked cmake @('--build','build/media','--config','Release')
Copy-Item -LiteralPath build/media/Release/visionmedia.dll -Destination $Destination -Force
Copy-Item -Path "$root/bin/*.dll" -Destination $Destination -Force
Copy-Item -LiteralPath "$root/LICENSE.txt" -Destination "$Destination/FFmpeg-LICENSE.txt" -Force
$dir=Join-Path $Destination 'media'
[void](New-Item -ItemType Directory -Force -Path $dir)
foreach($id in 0..3){
    $fps=@(10,15,25,30)[$id]
    Invoke-Checked ffmpeg @('-nostdin','-loglevel','error','-y','-framerate','10','-i',"build/scenes/$id-%d.jpg",'-vf',"fps=$fps,scale=in_range=full:out_range=tv,format=yuv420p,setparams=range=tv",'-c:v','libx264','-pix_fmt','yuv420p','-g',"$fps",'-threads','2',"$dir/$id.mp4")
}
