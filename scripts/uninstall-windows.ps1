param([string]$ServiceName='NginxManager',[switch]$RemoveApplicationFiles,[string]$InstallDirectory='C:\Program Files\NginxManager')
$ErrorActionPreference='Stop'
$service=Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
if($service){if($service.Status -ne 'Stopped'){Stop-Service -Name $ServiceName -Force};sc.exe delete $ServiceName | Out-Null}
if($RemoveApplicationFiles){
    $target=[System.IO.Path]::GetFullPath($InstallDirectory)
    if($target -eq [System.IO.Path]::GetPathRoot($target)){throw 'Refusing to remove a drive root.'}
    Write-Warning "Application files include database and local settings: $target"
    if((Read-Host 'Type REMOVE to continue') -eq 'REMOVE'){Remove-Item -LiteralPath $target -Recurse -Force}
}

