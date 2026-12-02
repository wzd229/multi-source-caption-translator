param([string]$OutputDirectory = '.\artifacts\app', [switch]$SkipPython)
$ErrorActionPreference = 'Stop'
$repository = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$destination = [IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Path $destination -Force | Out-Null
& dotnet publish (Join-Path $repository 'standalone\WzdCaptions.csproj') -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -o $destination
if ($LASTEXITCODE -ne 0) { throw 'Frontend build failed' }
foreach ($directory in @('service', 'browser-extension', 'samples')) {
    Copy-Item -LiteralPath (Join-Path $repository "standalone\$directory") -Destination $destination -Recurse -Force
}
Copy-Item -LiteralPath (Join-Path $repository 'LICENSE') -Destination $destination -Force
Copy-Item -LiteralPath (Join-Path $repository 'NOTICE') -Destination $destination -Force
if (-not $SkipPython) {
    & py -3.11 -m venv (Join-Path $destination 'runtime')
    if ($LASTEXITCODE -ne 0) { throw 'Python environment creation failed' }
    & (Join-Path $destination 'runtime\Scripts\python.exe') -m pip install -r (Join-Path $repository 'standalone\service\requirements.txt')
    if ($LASTEXITCODE -ne 0) { throw 'Python dependencies failed' }
}
Write-Output 'Build complete. This developer venv is machine-local; use release packaging tools for a redistributable runtime.'
