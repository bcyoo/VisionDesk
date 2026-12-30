param([switch]$Check, [switch]$Snapshot, [switch]$Run, [switch]$Publish, [switch]$Media, [switch]$AI)
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
function Invoke-Checked {
    param([string]$Tool, [string[]]$Parameters)
    & $Tool @Parameters
    if ($LASTEXITCODE -ne 0) { throw "$Tool exited with $LASTEXITCODE" }
}
if ($env:VISION_PYTHON) { $python = $env:VISION_PYTHON }
else {
    $python = Join-Path $PSScriptRoot '.venv/Scripts/python.exe'
    if (-not (Test-Path -LiteralPath $python)) { Invoke-Checked python @('-m','venv','.venv') }
    Invoke-Checked $python @('-m','pip','install','--only-binary=:all:','-r','analysis/requirements.txt')
}
Invoke-Checked $python @('analysis/scenes.py','build/scenes')
if ($Check) { Invoke-Checked $python @('analysis/motion.py','--test') }
$env:VISION_PYTHON = (Resolve-Path -LiteralPath $python).Path
$env:GOARCH='amd64'
$env:CGO_ENABLED='0'
Push-Location -LiteralPath 'server'
try {
    if ($Check) { Invoke-Checked go @('test','-buildvcs=false','./...') }
    Invoke-Checked go @('build','-trimpath','-buildvcs=false','-o','../build/archive.exe','.')
} finally { Pop-Location }
$out = Join-Path $PSScriptRoot 'out'
$project = 'src/VisionDesk.csproj'
if ($Publish) {
    Invoke-Checked dotnet @('publish',$project,'-r','win-x64','--self-contained','false','-c','Release','-o',$out)
} else {
    Invoke-Checked dotnet @('build',$project,'-c','Release','-o',$out)
}
Copy-Item -LiteralPath 'build/archive.exe' -Destination $out -Force
Copy-Item -LiteralPath 'build/scenes' -Destination $out -Recurse -Force
New-Item -Path "$out/analysis" -ItemType Directory -Force | Out-Null
Copy-Item -LiteralPath 'analysis/motion.py','analysis/scenes.py' -Destination "$out/analysis" -Force
if ($Media) { & ./scripts/media.ps1 -Destination $out }
if ($AI) {
    Invoke-Checked $python @('analysis/train.py','build/roads.onnx')
    Invoke-Checked $python @('analysis/roads.py','build/roads.onnx',"$out/demo")
}
$entry = Join-Path $out 'VisionDesk.dll'
if ($Check) { Invoke-Checked dotnet @($entry,'--check') }
if ($Snapshot) { Invoke-Checked dotnet @($entry,'--snapshot','docs/preview.png') }
if ($Snapshot -and $AI) { Invoke-Checked dotnet @($entry,'--traffic','docs/traffic.png') }
if ($Run) { Invoke-Checked dotnet @($entry) }
