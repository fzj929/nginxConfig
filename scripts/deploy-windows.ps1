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
$managementArguments = @('BindAddress','HttpPort','HttpsPort','CertificatePath','CertificateKeyPath','AllowedNetworks')
$updateManagement = $managementArguments | Where-Object { $PSBoundParameters.ContainsKey($_) } | Select-Object -First 1

function New-ManagementSettings {
    return [ordered]@{
        BindAddress = $BindAddress
        HttpPort = $HttpPort
        HttpsPort = $HttpsPort
        CertificatePath = $CertificatePath
        CertificateKeyPath = $CertificateKeyPath
        AllowedNetworks = $AllowedNetworks
    }
}

function Test-ConfiguredFile([string]$PathValue) {
    if ([string]::IsNullOrWhiteSpace($PathValue)) { return $false }
    $candidate = if ([System.IO.Path]::IsPathRooted($PathValue)) { $PathValue } else { Join-Path $target $PathValue }
    return Test-Path -LiteralPath $candidate -PathType Leaf
}

function Set-ManagementSettings($Settings, $Management) {
    if ($null -eq $Settings.PSObject.Properties['Management']) {
        $Settings | Add-Member -MemberType NoteProperty -Name Management -Value ([pscustomobject]$Management)
        return
    }
    foreach ($entry in $Management.GetEnumerator()) {
        if ($null -eq $Settings.Management.PSObject.Properties[$entry.Key]) {
            $Settings.Management | Add-Member -MemberType NoteProperty -Name $entry.Key -Value $entry.Value
        } else {
            $Settings.Management.($entry.Key) = $entry.Value
        }
    }
}

if (-not (Test-Path (Join-Path $source 'NginxManager.Api.dll'))) { throw 'PackageDirectory does not contain NginxManager.Api.dll.' }
$dotnetCommand = Get-Command dotnet -ErrorAction SilentlyContinue
if (-not $dotnetCommand) { throw 'dotnet was not found. Install ASP.NET Core 8 Runtime first.' }
$hasAspNetCore8 = dotnet --list-runtimes | Where-Object { $_ -match '^Microsoft\.AspNetCore\.App 8\.' }
if (-not $hasAspNetCore8) { throw 'Microsoft.AspNetCore.App 8.x was not found. Install ASP.NET Core 8 Runtime first.' }
if ($BindAddress -notin @('127.0.0.1','::1') -and (-not (Test-ConfiguredFile $CertificatePath) -or -not (Test-ConfiguredFile $CertificateKeyPath))) { throw 'LAN binding requires existing HTTPS certificate and private key files.' }

$existingData = Join-Path $target 'data'
$existingConfig = Join-Path $target 'appsettings.Production.json'
$managementConfigurationWritten = $false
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
    $managementConfigurationWritten = [bool]$updateManagement
} else {
    $settings = Get-Content -LiteralPath $existingConfig -Raw | ConvertFrom-Json
    $existingManagement = $settings.Management
    $invalidLanConfiguration = $null -ne $existingManagement -and
        $existingManagement.BindAddress -notin @('127.0.0.1','::1') -and
        (-not (Test-ConfiguredFile $existingManagement.CertificatePath) -or -not (Test-ConfiguredFile $existingManagement.CertificateKeyPath))
    if ($updateManagement -or $invalidLanConfiguration) {
        if ($invalidLanConfiguration -and -not $updateManagement) {
            Write-Warning 'Existing LAN configuration has no valid certificate. Falling back to loopback HTTP.'
        }
        Set-ManagementSettings $settings (New-ManagementSettings)
        $settings | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath $existingConfig -Encoding UTF8
        $managementConfigurationWritten = $true
    }
}

if ($managementConfigurationWritten) {
    $runtimeHttpsConfig = Join-Path $existingData 'management-https.json'
    $runtimeSettings = @{ Management = @{ CertificatePath=$CertificatePath; CertificateKeyPath=$CertificateKeyPath } }
    $runtimeSettings | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $runtimeHttpsConfig -Encoding UTF8
}

$dotnetHost = $dotnetCommand.Source
$application = Join-Path $target 'NginxManager.Api.dll'
$service = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
$serviceCommand = "`"$dotnetHost`" `"$application`" --ServiceMode=Windows"
if ($service) {
    if ($service.Status -ne 'Stopped') { Stop-Service -Name $ServiceName -Force }
    $escapedServiceName = $ServiceName.Replace("'", "''")
    $serviceInstance = Get-CimInstance -ClassName Win32_Service -Filter "Name='$escapedServiceName'"
    if (-not $serviceInstance) { throw "Windows service was found by Get-Service but not by CIM: $ServiceName" }
    $changeResult = Invoke-CimMethod -InputObject $serviceInstance -MethodName Change -Arguments @{ PathName = $serviceCommand }
    if ($changeResult.ReturnValue -ne 0) { throw "Failed to update Windows service path. Win32 error: $($changeResult.ReturnValue)" }
    Set-Service -Name $ServiceName -StartupType Automatic
} else {
    $service = New-Service -Name $ServiceName -BinaryPathName $serviceCommand -DisplayName 'Nginx Manager' -StartupType Automatic
}
$failureOutput = & sc.exe failure $ServiceName 'reset=' '86400' 'actions=' 'restart/5000/restart/15000/none/0' 2>&1
if ($LASTEXITCODE -ne 0) { throw "Failed to configure service recovery: $($failureOutput -join ' ')" }
Start-Service -Name $ServiceName
$service = Get-Service -Name $ServiceName
$service.WaitForStatus('Running', [TimeSpan]::FromSeconds(20))
Write-Host "Installed $ServiceName in $target"
