param(
    [string]$Output = "$PSScriptRoot\..\publish\framework-dependent"
)
$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path "$PSScriptRoot\..").Path
$webRoot = Join-Path $repoRoot 'src\NginxManager.Web'
$apiProject = Join-Path $repoRoot 'src\NginxManager.Api\NginxManager.Api.csproj'
$target = [System.IO.Path]::GetFullPath($Output)
if (Test-Path -LiteralPath $target -PathType Leaf) { throw "Publish output path is a file: $target" }
New-Item -ItemType Directory -Force -Path $target | Out-Null

Push-Location $webRoot
try {
    npm.cmd ci
    if ($LASTEXITCODE -ne 0) { throw "npm ci failed with exit code $LASTEXITCODE." }
    npm.cmd run build
    if ($LASTEXITCODE -ne 0) { throw "Frontend build failed with exit code $LASTEXITCODE." }
} finally { Pop-Location }

dotnet publish $apiProject -c Release --self-contained false -p:UseAppHost=false -o $target
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE." }
if (-not (Test-Path (Join-Path $target 'NginxManager.Api.dll'))) { throw 'Published output does not contain NginxManager.Api.dll.' }
Copy-Item (Join-Path $repoRoot 'README.md') $target -Force
Write-Host "Build complete: $target"
