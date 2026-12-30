# Package only known artifacts from a clean -Publish -Media -AI build.
$ErrorActionPreference='Stop'
Set-Location -LiteralPath "$PSScriptRoot/.."
$dist=[IO.Directory]::CreateDirectory((Join-Path $PWD "build/package-$([guid]::NewGuid().ToString('N'))")).FullName
foreach($d in 'scenes','demo','analysis','media','optional','third-party'){
   [void][IO.Directory]::CreateDirectory("$dist/$d")
}
foreach($file in 'VisionDesk.exe','VisionDesk.dll','VisionDesk.deps.json','VisionDesk.runtimeconfig.json','Contracts.dll','archive.exe','Google.Protobuf.dll','Grpc.Core.Api.dll','Grpc.Net.Client.dll','Grpc.Net.Common.dll','Microsoft.Extensions.Logging.Abstractions.dll'){
    Copy-Item -LiteralPath "out/$file" -Destination $dist
}
foreach($name in 'motion.py','scenes.py','requirements.txt'){Copy-Item -LiteralPath "analysis/$name" -Destination "$dist/analysis"}
Copy-Item -LiteralPath 'out/visionmedia.dll' -Destination "$dist/optional"
Copy-Item -LiteralPath 'scripts/enable-media.ps1','docs/START.txt' -Destination $dist
Copy-Item -Path 'third-party/*.txt','third-party/NOTICE.md' -Destination "$dist/third-party"
Copy-Item -LiteralPath 'out/scenes/events.json' -Destination "$dist/scenes"
Copy-Item -LiteralPath 'out/demo/events.json' -Destination "$dist/demo"
foreach($id in 0..3){
    Copy-Item -LiteralPath "out/media/$id.mp4" -Destination "$dist/media"
    foreach($i in 0..99){Copy-Item -LiteralPath "out/scenes/$id-$i.jpg" -Destination "$dist/scenes"}
}
foreach($i in 0..99){Copy-Item -LiteralPath ("out/demo/{0:000}.jpg" -f $i) -Destination "$dist/demo"}
$folder=[IO.Directory]::CreateDirectory((Join-Path $PWD 'artifacts')).FullName
$zip=Join-Path $folder 'VisionDesk-v1.0.0-win-x64.zip'
if(Test-Path -LiteralPath $zip){throw 'Release ZIP already exists. Use a new clone.'}
[IO.Compression.ZipFile]::CreateFromDirectory($dist,$zip)
$hash=(Get-FileHash -LiteralPath $zip).Hash.ToLowerInvariant()
"$hash  $([IO.Path]::GetFileName($zip))"|Set-Content -LiteralPath "$zip.sha256" -Encoding ascii
Write-Output $hash
