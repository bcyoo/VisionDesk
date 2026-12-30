# Run next to VisionDesk.exe in a freshly extracted release, with the program closed.
param([string]$Archive)
$ErrorActionPreference='Stop'
if(!(Test-Path -LiteralPath "$PSScriptRoot/optional/visionmedia.dll")){ throw 'Run the script in an extracted release' }
$name='ffmpeg-n8.1.4-54-gc9f829d653-win64-lgpl-shared-8.1'
$work=[IO.Directory]::CreateTempSubdirectory('VisionDesk-').FullName
if(!$Archive){
    $Archive=Join-Path $work 'sdk.zip'
    Invoke-WebRequest -Uri "https://github.com/FFmpeg-Builds/FFmpeg-Builds/releases/download/autobuild-2026-12-29-12-42/$name.zip" -OutFile $Archive
}
if((Get-FileHash -LiteralPath $Archive).Hash -ne 'E7D9A01DE4099930FE6F4B9675F75D3EF8050B0E88AD44070AFC7DC2F1EABC71'){throw 'FFmpeg checksum mismatch'}
$archiveFile=[IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $Archive).Path)
try{
    foreach($file in 'avcodec-62.dll','avformat-62.dll','avutil-60.dll','swscale-9.dll','swresample-6.dll','ffmpeg.exe','ffprobe.exe'){
        $entry=$archiveFile.GetEntry("$name/bin/$file")
        [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,(Join-Path $PSScriptRoot $file),$true)
    }
    [IO.Compression.ZipFileExtensions]::ExtractToFile($archiveFile.GetEntry("$name/LICENSE.txt"),(Join-Path $PSScriptRoot 'FFmpeg-LICENSE.txt'),$true)
}finally{$archiveFile.Dispose()}
Copy-Item -LiteralPath "$PSScriptRoot/optional/visionmedia.dll" -Destination $PSScriptRoot -Force
if($Archive -eq (Join-Path $work 'sdk.zip')){Remove-Item -LiteralPath $Archive}
[IO.Directory]::Delete($work)
Write-Output 'FFmpeg enabled. Reopen VisionDesk and select JPEG to switch to MP4.'
