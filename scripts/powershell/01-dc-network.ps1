# Run on DC01 as local Administrator. Sets name and static IP, then reboots.
# NIC1 = host-only (LAN), NIC2 = NAT (internet).
#Requires -RunAsAdministrator
$ErrorActionPreference = 'Stop'

$adapters = Get-NetAdapter | Sort-Object Name
$nat = $adapters | Where-Object { (Get-NetIPAddress -InterfaceIndex $_.ifIndex -AddressFamily IPv4).IPAddress -like '10.0.*' }
$lan = $adapters | Where-Object { $_.ifIndex -ne $nat.ifIndex } | Select-Object -First 1
Rename-NetAdapter -Name $lan.Name -NewName 'LAN'
Rename-NetAdapter -Name $nat.Name -NewName 'NAT'

New-NetIPAddress -InterfaceAlias 'LAN' -IPAddress 192.168.56.10 -PrefixLength 24
Set-DnsClientServerAddress -InterfaceAlias 'LAN' -ServerAddresses 127.0.0.1
# The NAT address must never end up in the domain DNS.
Set-DnsClient -InterfaceAlias 'NAT' -RegisterThisConnectionsAddress $false
Rename-Computer -NewName 'DC01' -Restart
