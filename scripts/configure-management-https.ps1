#Requires -RunAsAdministrator
param(
    [string]$DnsName = 'nginx.mybips.com',
    [string]$IpAddress = '192.168.18.232',
    [int]$HttpsPort = 5443,
    [int]$ValidDays = 825,
    [string]$InstallDirectory = 'C:\Program Files\NginxManager',
    [string]$PackageDirectory = "$PSScriptRoot\..\publish\framework-dependent",
    [string]$NginxCertificatePath = '',
    [string]$NginxPrivateKeyPath = '',
    [string[]]$AllowedNetworks = @(),
    [switch]$Force
)

$ErrorActionPreference = 'Stop'

$parsedAddress = $null
if (-not [System.Net.IPAddress]::TryParse($IpAddress, [ref]$parsedAddress)) { throw "Invalid IP address: $IpAddress" }
if ($DnsName -notmatch '^(?=.{1,253}$)([A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?\.)+[A-Za-z]{2,63}$') { throw "Invalid DNS name: $DnsName" }
if ($ValidDays -lt 1 -or $ValidDays -gt 3650) { throw 'ValidDays must be between 1 and 3650.' }

$opensslCandidates = @(
    (Get-Command openssl -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source -First 1),
    (Join-Path $env:ProgramFiles 'Git\usr\bin\openssl.exe'),
    (Join-Path $env:ProgramFiles 'OpenSSL-Win64\bin\openssl.exe')
)
$openssl = $opensslCandidates | Where-Object { $_ -and (Test-Path -LiteralPath $_ -PathType Leaf) } | Select-Object -First 1
if (-not $openssl) { throw 'OpenSSL was not found. Install OpenSSL or Git for Windows and add openssl.exe to PATH.' }

$certificateDirectory = Join-Path ([System.IO.Path]::GetFullPath($InstallDirectory)) 'cert'
$certificatePath = Join-Path $certificateDirectory 'management.crt'
$privateKeyPath = Join-Path $certificateDirectory 'management.key'
$pfxPath = Join-Path $certificateDirectory 'management.pfx'
New-Item -ItemType Directory -Force -Path $certificateDirectory | Out-Null

if ([string]::IsNullOrWhiteSpace($NginxCertificatePath) -xor [string]::IsNullOrWhiteSpace($NginxPrivateKeyPath)) {
    throw 'NginxCertificatePath and NginxPrivateKeyPath must be provided together.'
}
if (-not [string]::IsNullOrWhiteSpace($NginxCertificatePath)) {
    $sourceCertificate = (Resolve-Path -LiteralPath $NginxCertificatePath).Path
    $sourcePrivateKey = (Resolve-Path -LiteralPath $NginxPrivateKeyPath).Path
    if ($sourceCertificate -ne $certificatePath) { Copy-Item -LiteralPath $sourceCertificate -Destination $certificatePath -Force }
    if ($sourcePrivateKey -ne $privateKeyPath) { Copy-Item -LiteralPath $sourcePrivateKey -Destination $privateKeyPath -Force }
}

$certificateExists = Test-Path -LiteralPath $certificatePath -PathType Leaf
$privateKeyExists = Test-Path -LiteralPath $privateKeyPath -PathType Leaf
if ($certificateExists -xor $privateKeyExists) {
    if (-not $Force) { throw "The certificate pair in $certificateDirectory is incomplete. Use -Force to replace it." }
}
$generateCertificate = [string]::IsNullOrWhiteSpace($NginxCertificatePath) -and ($Force -or -not ($certificateExists -and $privateKeyExists))

$configPath = Join-Path $env:TEMP ("nginx-manager-openssl-{0}.cnf" -f [Guid]::NewGuid().ToString('N'))
$config = @"
[req]
prompt = no
distinguished_name = subject
x509_extensions = server_extensions

[subject]
CN = $DnsName
O = Nginx Manager

[server_extensions]
basicConstraints = critical,CA:FALSE
keyUsage = critical,digitalSignature,keyEncipherment
extendedKeyUsage = serverAuth
subjectAltName = @alternative_names

[alternative_names]
DNS.1 = $DnsName
IP.1 = $IpAddress
"@

if ($generateCertificate) {
    try {
        Set-Content -LiteralPath $configPath -Value $config -Encoding Ascii
        & $openssl req -x509 -newkey rsa:2048 -sha256 -nodes -days $ValidDays -config $configPath -keyout $privateKeyPath -out $certificatePath
        if ($LASTEXITCODE -ne 0) { throw "OpenSSL failed with exit code $LASTEXITCODE." }
    } finally {
        Remove-Item -LiteralPath $configPath -Force -ErrorAction SilentlyContinue
    }
} else {
    Write-Host "Reusing existing certificate: $certificatePath"
}

& icacls.exe $privateKeyPath /inheritance:r /grant:r '*S-1-5-18:(R)' '*S-1-5-32-544:(R)' | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'Failed to restrict private key permissions.' }

$certificatePublicKey = (& $openssl x509 -in $certificatePath -pubkey -noout) -join "`n"
if ($LASTEXITCODE -ne 0) { throw 'Failed to read the certificate public key.' }
$privatePublicKey = (& $openssl pkey -in $privateKeyPath -pubout) -join "`n"
if ($LASTEXITCODE -ne 0) { throw 'Failed to read the private key public key.' }
if ($certificatePublicKey.Trim() -ne $privatePublicKey.Trim()) { throw 'The certificate and private key do not match. Use -Force to generate a new pair.' }

$pfxPassword = [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(24))
& $openssl pkcs12 -export -out $pfxPath -inkey $privateKeyPath -in $certificatePath -passout "pass:$pfxPassword"
if ($LASTEXITCODE -ne 0) { throw 'Failed to convert the Nginx PEM certificate and private key to PKCS#12.' }
$pfxCertificate = [Security.Cryptography.X509Certificates.X509Certificate2]::new($pfxPath, $pfxPassword)
try {
    if (-not $pfxCertificate.HasPrivateKey) { throw 'The generated PFX does not contain a private key.' }
} finally {
    $pfxCertificate.Dispose()
}
& icacls.exe $pfxPath /inheritance:r /grant:r '*S-1-5-18:(R)' '*S-1-5-32-544:(R)' | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'Failed to restrict PFX permissions.' }

& $openssl x509 -in $certificatePath -noout -subject -dates -ext subjectAltName
if ($LASTEXITCODE -ne 0) { throw 'Generated certificate validation failed.' }

if ($AllowedNetworks.Count -eq 0) {
    $octets = $IpAddress.Split('.')
    if ($octets.Count -eq 4) { $AllowedNetworks = @((($octets[0..2] -join '.') + '.0/24'), '127.0.0.1/32', '::1/128') }
    else { $AllowedNetworks = @('127.0.0.1/32', '::1/128') }
}

& (Join-Path $PSScriptRoot 'deploy-windows.ps1') `
    -PackageDirectory $PackageDirectory `
    -InstallDirectory $InstallDirectory `
    -BindAddress $IpAddress `
    -HttpsPort $HttpsPort `
    -CertificatePath $pfxPath `
    -CertificatePassword $pfxPassword `
    -AllowedNetworks $AllowedNetworks
if ($LASTEXITCODE -ne 0) { throw "Deployment failed with exit code $LASTEXITCODE." }

Write-Host "Management HTTPS configured: https://${DnsName}:$HttpsPort"
Write-Host "Trust this certificate on each client: $certificatePath"
