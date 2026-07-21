#Requires -RunAsAdministrator
param(
    [string]$PackageDirectory = "$PSScriptRoot\..\publish\framework-dependent",
    [string]$InstallDirectory = 'C:\Program Files\NginxManager',
    [string]$ServiceName = 'NginxManager',
    [string]$BindAddress = '127.0.0.1',
    [int]$HttpPort = 5080,
    [int]$HttpsPort = 5443,
    [string]$CertificatePath = '',
    [string]$CertificateKeyPath = '',
    [string[]]$AllowedNetworks = @('127.0.0.1/32','::1/128')
)
$ErrorActionPreference = 'Stop'
$source = (Resolve-Path $PackageDirectory).Path
$target = [System.IO.Path]::GetFullPath($InstallDirectory)
if (-not (Test-Path (Join-Path $source 'NginxManager.Api.dll'))) { throw 'PackageDirectory does not contain NginxManager.Api.dll.' }
$dotnetCommand = Get-Command dotnet -ErrorAction SilentlyContinue
if (-not $dotnetCommand) { throw 'dotnet was not found. Install ASP.NET Core 8 Runtime first.' }
$hasAspNetCore8 = dotnet --list-runtimes | Where-Object { $_ -match '^Microsoft\.AspNetCore\.App 8\.' }
if (-not $hasAspNetCore8) { throw 'Microsoft.AspNetCore.App 8.x was not found. Install ASP.NET Core 8 Runtime first.' }
if ($BindAddress -notin @('127.0.0.1','::1') -and (-not $CertificatePath -or -not $CertificateKeyPath)) { throw 'LAN binding requires a formal HTTPS certificate and private key.' }

$existingData = Join-Path $target 'data'
$existingConfig = Join-Path $target 'appsettings.Production.json'
New-Item -ItemType Directory -Force -Path $target | Out-Null
Get-ChildItem -LiteralPath $source -Force | Where-Object { $_.Name -notin @('data','appsettings.Production.json') } | Copy-Item -Destination $target -Recurse -Force
New-Item -ItemType Directory -Force -Path $existingData | Out-Null
if (-not (Test-Path $existingConfig)) {
    $settings = @{
        Database = @{ Provider = 'Sqlite' }
        ConnectionStrings = @{ Sqlite = 'Data Source=data/nginx-manager.db' }
        Management = @{ BindAddress=$BindAddress; HttpPort=$HttpPort; HttpsPort=$HttpsPort; CertificatePath=$CertificatePath; CertificateKeyPath=$CertificateKeyPath; AllowedNetworks=$AllowedNetworks }
    }
    $settings | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $existingConfig -Encoding UTF8
}

$dotnetHost = $dotnetCommand.Source
$application = Join-Path $target 'NginxManager.Api.dll'
$service = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
$serviceCommand = "`"$dotnetHost`" `"$application`" --ServiceMode=Windows"
if ($service) { Stop-Service -Name $ServiceName -Force; sc.exe config $ServiceName binPath= $serviceCommand start= auto | Out-Null }
else { sc.exe create $ServiceName binPath= $serviceCommand start= auto DisplayName= "Nginx Manager" | Out-Null }
sc.exe failure $ServiceName reset= 86400 actions= restart/5000/restart/15000/""/0 | Out-Null
Start-Service -Name $ServiceName
Write-Host "Installed $ServiceName in $target"
