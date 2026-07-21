param([string]$ServiceName='NginxManager')
$ErrorActionPreference='Stop'
Start-Service -Name $ServiceName
Get-Service -Name $ServiceName

