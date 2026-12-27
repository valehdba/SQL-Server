# Run on SQL1 and SQL2 as local Administrator: name, static IP, domain join (reboots).
#   .\04-node-network.ps1 -Name SQL1 -IP 192.168.56.11
#   .\04-node-network.ps1 -Name SQL2 -IP 192.168.56.12
#Requires -RunAsAdministrator
param(
    [Parameter(Mandatory)][ValidateSet('SQL1', 'SQL2')][string]$Name,
    [Parameter(Mandatory)][string]$IP
)
$ErrorActionPreference = 'Stop'

$adapters = Get-NetAdapter | Sort-Object Name
$nat = $adapters | Where-Object { (Get-NetIPAddress -InterfaceIndex $_.ifIndex -AddressFamily IPv4).IPAddress -like '10.0.*' }
$lan = $adapters | Where-Object { $_.ifIndex -ne $nat.ifIndex } | Select-Object -First 1
Rename-NetAdapter -Name $lan.Name -NewName 'LAN'
Rename-NetAdapter -Name $nat.Name -NewName 'NAT'

New-NetIPAddress -InterfaceAlias 'LAN' -IPAddress $IP -PrefixLength 24
Set-DnsClientServerAddress -InterfaceAlias 'LAN' -ServerAddresses 192.168.56.10
Set-DnsClient -InterfaceAlias 'NAT' -RegisterThisConnectionsAddress $false

Add-Computer -DomainName 'corp.lab' -NewName $Name -Credential (Get-Credential 'CORP\Administrator') -Restart
