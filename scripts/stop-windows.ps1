param([string]$ServiceName='NginxManager')
$ErrorActionPreference='Stop'
Stop-Service -Name $ServiceName
Get-Service -Name $ServiceName

