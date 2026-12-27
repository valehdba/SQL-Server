# Run on DC01 as CORP\Administrator: SQL service account, SPNs, witness share.
#Requires -RunAsAdministrator
$ErrorActionPreference = 'Stop'
Import-Module ActiveDirectory

$pw = Read-Host -AsSecureString 'Password for CORP\svc_sql'
New-ADUser -Name 'svc_sql' -SamAccountName 'svc_sql' -AccountPassword $pw -Enabled $true -PasswordNeverExpires $true

foreach ($spnHost in 'SQL1.corp.lab', 'SQL2.corp.lab', 'AG1-LSN.corp.lab') {
    setspn -S "MSSQLSvc/${spnHost}:1433" CORP\svc_sql
}

New-Item -ItemType Directory -Path C:\Witness -Force | Out-Null
New-SmbShare -Name 'SQLWitness' -Path C:\Witness -FullAccess 'CORP\Domain Admins'

# A DC with a second (NAT) adapter must answer DNS only on the lab network.
$dns = Get-DnsServerSetting -All
$dns.ListeningIPAddress = @('192.168.56.10')
Set-DnsServerSetting -InputObject $dns
Restart-Service DNS
