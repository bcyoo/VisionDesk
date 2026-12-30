param([string]$Folder='out', [Parameter(Mandatory)][string]$File, [Parameter(Mandatory)][DateTimeOffset]$Start, [ValidateRange(1,16)][int]$Camera=1)
$ErrorActionPreference='Stop'
if([IO.Path]::GetExtension($File) -ne '.mp4'){throw 'expected MP4'}
$path=(Resolve-Path -LiteralPath $File).Path
$value=& ffprobe -v error -show_entries format=duration -of default=noprint_wrappers=1:nokey=1 $path
if($LASTEXITCODE){throw "ffprobe failed"}
$ms=[long][Math]::Ceiling(1000*[double]::Parse($value,[Globalization.CultureInfo]::InvariantCulture))
$stamp=$Start.ToUnixTimeMilliseconds()
if($ms -lt 1 -or $stamp -lt 0){throw 'invalid recording interval'}
$dir=[IO.Directory]::CreateDirectory((Join-Path $Folder 'media')).FullName
$name="$Camera-$stamp-$((Get-FileHash -LiteralPath $path).Hash.Substring(0,12)).mp4"
Copy-Item -LiteralPath $path -Destination (Join-Path $dir $name) -Force
$tmp=[IO.Path]::GetTempFileName()
try{
    @{items=@(@{camera=($Camera-1);startMs="$stamp";endMs="$($stamp+$ms)";filename=$name})}|ConvertTo-Json -Depth 4|Set-Content -LiteralPath $tmp -Encoding utf8
    dotnet (Join-Path $Folder 'VisionDesk.dll') --index $tmp
    if($LASTEXITCODE){throw 'index failed'}
}finally{Remove-Item -LiteralPath $tmp}
